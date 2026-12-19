"""A Sentinel-2 photo of exactly the app's district grid, for the before/after swipe in the
analysis window (app v1.6): photo on one side, the app's analysis layer on the other.

The crop is asked for in the district's own UTM grid (coord_crs and dst_crs), so its edges are
the grid's edges and each 90 m block falls on the same pixels as in the app. Sentinel-2 is 10 m,
so a 2 km district is about 216 real pixels; the image is 1024 px for smooth scaling.
Copernicus Sentinel data, free to show with the credit "Contains modified Copernicus Sentinel data".

Run from analysis/:  python report/district_photo.py [city keys]
Writes unity/Assets/CoolCairo/Resources/Districts/<key>/district_photo.png.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))

from app_images import CITIES, DATA_BBOX, OUT, fetch  # noqa: E402

# The standard true-colour image is white on bright open desert: these cities get their own stretch
# of the red, green and blue bands.
BRIGHT = {
    "newcairo": "assets=B04&assets=B03&assets=B02&rescale=1000,7000"
    "&color_formula=gamma+RGB+1.4"
}


def main(only: list[str]) -> None:
    for key, src in CITIES.items():
        if only and key not in only:
            continue
        d = json.loads(src.read_text(encoding="utf-8"))
        f = d.get("flyIn") or {}
        if not f.get("item"):
            print(key, "no Sentinel-2 scene named in flyIn: skipped")
            continue
        s = float(d["blockSize"])
        x0, y0 = float(d["originX"]), float(d["originY"])
        x1, y1 = x0 + d["cols"] * s, y0 + d["rows"] * s
        epsg = d["crs"].split(":")[-1]
        url = (f"{DATA_BBOX}{x0},{y0},{x1},{y1}/1024x1024.png?collection={f['collection']}&item={f['item']}"
               f"&{BRIGHT.get(key, f['query'])}&coord_crs=epsg:{epsg}&dst_crs=epsg:{epsg}")
        folder = OUT / key
        folder.mkdir(parents=True, exist_ok=True)
        ok = fetch(url, folder / "district_photo.png")
        print(key, f["item"][:24], f["date"], "ok" if ok else "FAILED", flush=True)


if __name__ == "__main__":
    main(sys.argv[1:])
