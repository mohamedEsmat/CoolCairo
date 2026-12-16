"""The EnMAP model's own analysis maps (app v1.4): model fit (fig3) and what each measure would
do (fig5), drawn like the report's Sentinel-2 versions. The app shows them while its materials
button is on EnMAP. No EnMAP pixels are drawn (licence): only statistics derived from them.

Run from analysis/ with the city's environment, after run_pipeline.py (it reads district.json):
  COOLCAIRO_CONFIG=config/aoi_<key>.yaml COOLCAIRO_DATA_DIR=data/<key>
  COOLCAIRO_EXPORT_DIR=../export/<key> python report/enmap_figures.py
Cairo: the default environment. Writes <export>/figures/fig3_model_fit_enmap.png and
fig5_interventions_enmap.png.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))

import figures  # noqa: E402

from coolcairo.config import EXPORT_DIR, REPO_ROOT, load_config  # noqa: E402
from coolcairo.enmap_materials import city_endmembers, heat_model_cv  # noqa: E402
from coolcairo.model import training_rows  # noqa: E402
from coolcairo.pipeline import build_blocks, load_enmap  # noqa: E402


def main() -> None:
    cfg = load_config()
    district = json.loads((EXPORT_DIR / "district.json").read_text(encoding="utf-8"))
    enmap = district.get("enmap") or {}
    if not enmap.get("available"):
        print("no EnMAP model for this city: nothing to draw")
        return
    blocks, _, _ = build_blocks(cfg)
    train = training_rows(blocks, cfg["min_building_coverage"])
    refl = load_enmap(cfg)
    endmembers, _, _ = city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
    y, pred = heat_model_cv(cfg, refl, endmembers, train, all_blocks=blocks)
    from sklearn.metrics import mean_absolute_error, r2_score

    r2, mae = r2_score(y, pred), mean_absolute_error(y, pred)
    if abs(r2 - enmap["r2Enmap"]) > 0.005:
        raise SystemExit(f"R² {r2:.4f} does not match district.json's {enmap['r2Enmap']:.4f}")
    out = EXPORT_DIR / "figures"
    name = cfg["display_aoi"]["name"]
    for p in (figures.model_fit_enmap(y, pred, r2, mae, out),
              figures.interventions_enmap(enmap, name, out)):
        print("wrote", p)


if __name__ == "__main__":
    main()
