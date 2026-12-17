"""Surface vs air temperature over a mean summer day (master list 5.5).

Usage (from /analysis):  uv run python make_surface_air.py
Needs results/air_temperature_check.csv (air_check.py). Writes results/surface_air.json and adds the
"surfaceAir" block to export/charts.json and the app's Cairo copy, which the app draws as the
"Surface vs air temperature" chart. See coolcairo.surface_air for the sources and limits.
"""

from __future__ import annotations

import json

from coolcairo.config import EXPORT_DIR, REPO_ROOT, load_config
from coolcairo.surface_air import surface_air

APP_CHARTS = REPO_ROOT / "unity" / "Assets" / "CoolCairo" / "Resources" / "Districts" / "cairo" / "charts.json"


def main() -> None:
    cfg = load_config()
    data = surface_air(cfg)
    (REPO_ROOT / "results" / "surface_air.json").write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    for path in (EXPORT_DIR / "charts.json", APP_CHARTS):
        if not path.exists():
            continue
        charts = json.loads(path.read_text(encoding="utf-8"))
        charts["surfaceAir"] = data
        path.write_text(json.dumps(charts, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
        print("updated", path)
    print(json.dumps({k: v for k, v in data.items() if not isinstance(v, list)}, indent=2))


if __name__ == "__main__":
    main()
