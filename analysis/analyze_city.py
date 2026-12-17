"""Analyse a place searched in the app: config -> pipeline -> a district the app can open.

Started by the app's ANALYZE button (IntroController, CityAnalysis.cs) on a PC that has this
repository and its environment; it can also be run by hand:

    .venv/Scripts/python.exe analyze_city.py --key jeddah --name "Jeddah" --lat 21.543 --lon 39.172
        --iso3 SAU --out "<app data>/Cities/jeddah"

What it does:
  1. Writes <out>/aoi.yaml from aoi.yaml, the same way as the four cities beyond Cairo
     (config/make_city_configs.py): a ~2.2 km display district centred on the point, a ~13 km
     model area around it, the UTM zone, the country's WorldPop file. Every threshold and
     literature value stays Cairo's. No EnMAP (needs a DLR login), no Open Buildings tiles,
     no footprint fill: OSM footprints, heights from OSM tags, GHSL, else the default.
  2. Runs run_pipeline.py with that config, caching downloads in data/user/<key> and
     exporting to <out>/export. Its output goes to <out>/pipeline.log.
  3. Copies district.json to <out> and writes <out>/city.json; the app lists the place as
     analysed from then on.
Progress goes to <out>/status.json (state running / done / failed, step, stage, detail), which
the app reads while the analysis runs in the background.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import shutil
import subprocess
import sys
import threading
import time
from datetime import date
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE / "config"))
from make_city_configs import city_config  # noqa: E402  (importing writes nothing)

DISPLAY_HALF_KM = 1.1   # ~2.2 km district, like Nasr City and the other cities
MODEL_HALF_KM = 6.5     # ~13 km model area around it

# (stage shown in the app, the pipeline output line that ends it)
STAGES = [
    ("Writing the city config", None),
    ("Downloading Landsat, Sentinel-2, buildings and residents; building 90 m blocks", "blocks,"),
    ("Fitting the heat model (spatial cross-validation)", "Data confidence"),
    ("Heat exposure and export", "-> export/district.json"),
]


def bbox(lat: float, lon: float, half_km: float) -> list[float]:
    """[min_lon, min_lat, max_lon, max_lat] of a square of 2 x half_km around the point."""
    dlat = half_km / 111.32
    dlon = half_km / (111.32 * math.cos(math.radians(lat)))
    return [round(lon - dlon, 4), round(lat - dlat, 4), round(lon + dlon, 4), round(lat + dlat, 4)]


def utm_epsg(lat: float, lon: float) -> int:
    zone = int((lon + 180) // 6) % 60 + 1
    return (32600 if lat >= 0 else 32700) + zone


class Status:
    def __init__(self, out: Path):
        self.path = out / "status.json"
        self.started = time.time()
        self.lock = threading.Lock()
        self.last = ("running", 0, "")

    def write(self, state: str, step: int, detail: str = "") -> None:
        with self.lock:
            self.last = (state, step, detail)
            self._write(state, step, detail)

    def heartbeat(self) -> None:
        """Rewrite the last status every few seconds, so the elapsed time moves during long
        downloads that print nothing."""
        while True:
            time.sleep(5)
            with self.lock:
                if self.last[0] != "running":
                    return
                self._write(*self.last)

    def _write(self, state: str, step: int, detail: str) -> None:
        stage = STAGES[min(step, len(STAGES) - 1)][0] if state == "running" else ""
        body = {"state": state, "step": step, "steps": len(STAGES), "stage": stage, "detail": detail[:300],
                "elapsedSeconds": round(time.time() - self.started), "pid": os.getpid()}
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(body), encoding="utf-8")
        tmp.replace(self.path)   # the app never reads a half-written file


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--key", required=True)
    ap.add_argument("--name", required=True)
    ap.add_argument("--lat", type=float, required=True)
    ap.add_argument("--lon", type=float, required=True)
    ap.add_argument("--iso3", required=True, help="country code for the WorldPop file, e.g. SAU")
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--cache-dir", type=Path, default=None,
                    help="download cache for this place (default data/user/<key> next to this script; "
                         "the bundled app passes a folder under its own data)")
    a = ap.parse_args()
    out = a.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    status = Status(out)
    status.write("running", 0)
    threading.Thread(target=status.heartbeat, daemon=True).start()

    display, model = bbox(a.lat, a.lon, DISPLAY_HALF_KM), bbox(a.lat, a.lon, MODEL_HALF_KM)
    text = city_config(a.name, a.name, utm_epsg(a.lat, a.lon), a.iso3.upper(), display, model, None,
                       made_by="analyze_city.py (searched in the app)")
    today = date.today().isoformat()
    text = text.replace("(checked 24 Oct 2026)", f"(set up {today})")
    text = text.replace("# No Google Open Buildings 2.5D Temporal tiles here (HDX country lists, 24 Oct 2026):\n",
                        "# Open Buildings 2.5D tiles not looked up for this place:\n")
    # The most accurate heat model without EnMAP: v3 on Sentinel-2 (heat_model_s2).
    text += "\n# Heat model v3 on Sentinel-2 inputs (heat_model_s2.py, app v1.11).\nheat_model_s2: v3\n"
    config = out / "aoi.yaml"
    config.write_text(text, encoding="utf-8")
    # The app writes request.json before starting this; a run by hand writes it here, so the app
    # finds and follows it too (CityAnalysis.LoadPending).
    request = out / "request.json"
    if not request.exists():
        request.write_text(json.dumps({
            "key": a.key, "name": a.name, "lat": a.lat, "lon": a.lon, "iso3": a.iso3.upper(),
            "landsatScenes": -1, "sentinel2Scenes": -1, "buildings": -1,
            "command": " ".join(sys.argv)}, indent=1), encoding="utf-8")

    # Downloads are cached per place; a different area (another point under the same key, or a
    # changed district box) would not fit the cached grids, so they go.
    data_dir = a.cache_dir.resolve() if a.cache_dir else HERE / "data" / "user" / a.key
    stamp = data_dir / "area.sha1"
    area = json.dumps([display, model, utm_epsg(a.lat, a.lon), a.iso3.upper()])
    digest = hashlib.sha1(area.encode("utf-8")).hexdigest()
    if data_dir.exists() and (not stamp.exists() or stamp.read_text().strip() != digest):
        shutil.rmtree(data_dir)
    data_dir.mkdir(parents=True, exist_ok=True)
    stamp.write_text(digest)

    env = dict(os.environ,
               COOLCAIRO_CONFIG=str(config),
               COOLCAIRO_DATA_DIR=str(data_dir),
               COOLCAIRO_EXPORT_DIR=str(out / "export"),
               PYTHONUNBUFFERED="1", PYTHONIOENCODING="utf-8", MPLBACKEND="Agg")
    step = 1
    status.write("running", step)
    last = ""
    with open(out / "pipeline.log", "w", encoding="utf-8") as log:
        proc = subprocess.Popen([sys.executable, str(HERE / "run_pipeline.py")], cwd=HERE, env=env,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                                encoding="utf-8", errors="replace")
        for line in proc.stdout:
            log.write(line)
            log.flush()
            # The pipeline's own lines; library warnings (indented or "...Warning:") stay in the log.
            if line.strip() and not line[0].isspace() and "Warning" not in line:
                last = line.strip()
            marker = STAGES[step][1] if step < len(STAGES) else None
            if marker and marker in line:
                step += 1
            status.write("running", min(step, len(STAGES) - 1), last)
        code = proc.wait()

    district = out / "export" / "district.json"
    if code != 0 or not district.exists():
        status.write("failed", step, f"pipeline stopped (exit {code}): {last}  ·  log: {out / 'pipeline.log'}")
        return 1
    shutil.copyfile(district, out / "district.json")
    (out / "city.json").write_text(json.dumps({
        "key": a.key, "name": a.name, "district": a.name, "lat": a.lat, "lon": a.lon,
        "iso3": a.iso3.upper(), "analysed": today}, indent=1), encoding="utf-8")
    status.write("done", len(STAGES), f"display district written: {district}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
