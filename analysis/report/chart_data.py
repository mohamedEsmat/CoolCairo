"""The numbers behind the report's charts, for the app to draw them itself (app v1.6).

The app used to show fig3 (model fit), fig4 (hyperspectral), fig5 (measures) and fig6 (growth)
as pictures. It now draws them from this file, so they stay sharp, match the app's style and can
be hovered. Maps (fig1, fig2 and the growth map) stay pictures.

Only statistics are written: a 2D count grid of measured vs predicted block temperature (no
coordinates, no pixels), R² tables, percentages and yearly totals. No EnMAP pixels (licence).

Run from analysis/ with the city's environment, as for city_figures.py:
  COOLCAIRO_CONFIG=config/aoi_<key>.yaml COOLCAIRO_DATA_DIR=data/<key>
  COOLCAIRO_EXPORT_DIR=../export/<key> python report/chart_data.py
Cairo: the default environment. Writes <export>/charts.json. Add --no-hyperspectral to skip
the slow band-set comparison.
"""

from __future__ import annotations

import json
import os
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))

from compute import cv_predictions, growth_results, heat_r2_table  # noqa: E402

from coolcairo.config import EXPORT_DIR, REPO_ROOT, load_config  # noqa: E402
from coolcairo.interventions import exposure_reduction_summary, heat_reference_c, targeted_plan  # noqa: E402
from coolcairo.model import fit, training_rows  # noqa: E402
from coolcairo.pipeline import build_blocks, display_subset, load_enmap  # noqa: E402

BINS = 40


def density(y: np.ndarray, pred: np.ndarray, r2: float, mae: float) -> dict:
    """Measured (x) vs predicted (y) as a BINS × BINS count grid, row-major from the bottom."""
    lo = float(np.floor(min(y.min(), pred.min())))
    hi = float(np.ceil(max(y.max(), pred.max())))
    counts, _, _ = np.histogram2d(pred, y, bins=BINS, range=[[lo, hi], [lo, hi]])
    return {"r2": round(float(r2), 4), "mae": round(float(mae), 3), "n": int(len(y)),
            "lo": lo, "hi": hi, "bins": BINS, "counts": counts.astype(int).ravel().tolist()}


def main() -> None:
    from sklearn.metrics import mean_absolute_error, r2_score

    cfg = load_config()
    district = json.loads((EXPORT_DIR / "district.json").read_text(encoding="utf-8"))
    blocks, _, buildings = build_blocks(cfg)
    train = training_rows(blocks, cfg["min_building_coverage"])
    result = fit(train, cfg["cv_tile_size"], cfg["cv_folds"])
    display, _ = display_subset(cfg, blocks, buildings)
    ref = heat_reference_c(cfg, train)
    measured = display.dropna(subset=["lst_c"])
    has_growth = cfg.raw.get("open_buildings", True)
    # Cairo's default config has no scene list (its scene is the project default): district.json decides.
    has_enmap = cfg.raw.get("enmap", True)
    out: dict = {"schemaVersion": 1, "district": cfg["display_aoi"]["name"]}

    y = train.lst_c.to_numpy()
    pred = cv_predictions(train, cfg["cv_tile_size"], cfg["cv_folds"])
    out["fit"] = density(y, pred, result.r2_spatial_cv, result.mae_spatial_cv)

    e = exposure_reduction_summary(cfg, result, measured, ref)
    t = targeted_plan(cfg, result, display, ref)
    out["interventions"] = {
        "measures": [{"name": "Cool roofs", "detail": "all roofs coated", "pct": float(e.cool_roofs_pct)},
                     {"name": "Street trees", "detail": "≤25% of dark ground", "pct": float(e.street_trees_pct)},
                     {"name": "Cool pavements", "detail": "all dark ground", "pct": float(e.cool_pavements_pct)},
                     {"name": "Pocket parks", "detail": "≤50% of bare sand", "pct": float(e.pocket_parks_pct)}],
        "targeted": {"name": "Targeted plan", "detail": "roofs + parks on the riskiest third",
                     "pct": float(t["exposure_change_pct"])},
    }

    if has_enmap and (district.get("enmap") or {}).get("available"):
        from coolcairo.enmap_materials import city_endmembers, heat_model_cv

        refl = load_enmap(cfg)
        endmembers, _, _ = city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
        ye, pe = heat_model_cv(cfg, refl, endmembers, train, all_blocks=blocks)
        out["fitEnmap"] = density(ye, pe, r2_score(ye, pe), mean_absolute_error(ye, pe))
        if "--no-hyperspectral" not in sys.argv:
            table = heat_r2_table(cfg, train, refl)
            out["hyperspectral"] = {
                "tilesM": [int(c) for c in table.columns],
                "rows": [{"name": name, "r2": [round(float(v), 4) for v in row]} for name, row in table.iterrows()],
            }

    if has_growth:
        from coolcairo.growth import BUILT_BEFORE, NEWLY_BUILT, OPEN

        gr = growth_results(cfg, blocks, display)
        area = gr["area_model"]
        names = {BUILT_BEFORE: "Built before " + str(gr["first"]), NEWLY_BUILT: f"Built {gr['first']}–{str(gr['last'])[2:]}",
                 OPEN: "Still open"}
        out["growth"] = {
            "years": [int(v) for v in area.index], "areaKm2": [round(float(v), 4) for v in area.values],
            "referenceC": round(float(ref), 3),
            "classes": [{"key": str(k), "name": names.get(k, str(k)), "meanC": round(float(r.mean_lst_c), 3),
                         "blocks": int(r.blocks)} for k, r in gr["heat"].dropna().iterrows()],
        }

    # Surface vs air over a summer day (make_surface_air.py): Cairo only, one station.
    surface_air = REPO_ROOT / "results" / "surface_air.json"
    if surface_air.exists() and "COOLCAIRO_EXPORT_DIR" not in os.environ:
        out["surfaceAir"] = json.loads(surface_air.read_text(encoding="utf-8"))

    path = EXPORT_DIR / "charts.json"
    path.write_text(json.dumps(out, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print("wrote", path, f"{path.stat().st_size / 1024:.0f} KB", "with", ", ".join(k for k in out if k not in ("schemaVersion", "district")))


if __name__ == "__main__":
    main()
