"""Publish the EnMAP material-fraction map as a Cloud-Optimised GeoTIFF with a provenance sidecar,
and the heat model's named input table.

Usage (from /analysis):  uv run python make_fraction_map.py

Writes docs/spectral_library/unmixing/:
  fractions_30m.tif    one band per material (percent of the 30 m pixel, 0-100; 255 = no data)
                       and the unmixing residual (RMSE x 1000 in reflectance units)
  fractions_30m.json   provenance: scene, library files and checksums, method, encoding, grid,
                       QA gate, code versions, attribution
and docs/heat_model_inputs.csv: every heat model v3 input, its source, unit, whether a plan
changes it, and why it is in the model.
"""

from __future__ import annotations

import json

import numpy as np
import xarray as xr

from coolcairo import enmap
from coolcairo import heat_model_v3 as v3
from coolcairo import library as lib
from coolcairo import provenance as prov
from coolcairo.config import DATA_DIR, REPO_ROOT, load_config
from coolcairo.enmap_materials import BUILDING_FEATURES, DEPTHS, V3_DECREASING, confirmed_library
from coolcairo.pipeline import load_enmap

LIB_DIR = REPO_ROOT / "docs" / "spectral_library"
OUT = LIB_DIR / "unmixing"
NODATA = 255


def main() -> None:
    cfg = load_config()
    refl = load_enmap(cfg)
    endm, n_confirmed = confirmed_library(refl, LIB_DIR)
    frac, rmse = lib.fcls(refl, endm)
    land = int(np.isfinite(refl.values).all(axis=0).sum())
    valid = np.isfinite(frac.values).all(axis=0)
    share = prov.qa_gate(int(valid.sum()), land)

    names = [str(n) for n in frac.endmember.values]
    pct = np.where(valid, np.clip(np.round(frac.values * 100), 0, 100), NODATA).astype("uint8")
    res = np.where(valid, np.clip(np.round(np.asarray(rmse) * 1000), 0, 254), NODATA).astype("uint8")
    bands = [*names, "Unmixing residual"]
    da = xr.DataArray(np.concatenate([pct, res[None]]), dims=("band", "y", "x"),
                      coords={"band": np.arange(1, len(bands) + 1), "y": refl.y, "x": refl.x})
    da = da.rio.write_crs(cfg.crs).rio.write_nodata(NODATA)
    da.attrs["long_name"] = tuple(bands)
    tif = OUT / "fractions_30m.tif"
    da.rio.to_raster(tif, driver="COG", compress="DEFLATE")

    scene = refl.attrs.get("scene") or enmap.scene_ids()[0]
    report = json.loads((DATA_DIR / "enmap_30m.json").read_text(encoding="utf-8"))
    side = prov.sidecar(
        product="EnMAP material fractions, 30 m (CoolCairo)",
        inputs={"enmap_scene": scene, "enmap_acquired": report.get("acquired"),
                "enmap_preprocessing": {k: report[k] for k in ("bands", "pixels", "noise")
                                        if k in report},
                "library_pixels_confirmed": n_confirmed,
                "library_files": {f: prov.sha256_file(LIB_DIR / f)
                                  for f in ("candidates.csv", "candidates.xlsx")}},
        method={"unmixing": "fully constrained least squares (NNLS + weighted sum-to-one row)",
                "sum_to_one_weight": lib.SUM_TO_ONE_WEIGHT,
                "endmembers": names, "shade": "flat spectrum at 0.01 reflectance"},
        encoding={"bands": bands, "fractions": "percent of pixel, 0-100",
                  "residual": "RMSE x 1000 (reflectance units)", "nodata": NODATA,
                  "format": "Cloud-Optimised GeoTIFF, DEFLATE"},
        grid={"crs": str(cfg.crs), "resolution_m": abs(float(refl.x[1] - refl.x[0])),
              "shape_yx": [refl.sizes["y"], refl.sizes["x"]],
              "bounds": [float(refl.x.min()) - 15, float(refl.y.min()) - 15,
                         float(refl.x.max()) + 15, float(refl.y.max()) + 15]},
        quality={"land_pixels": land, "pixels_with_fractions": int(valid.sum()),
                 "share": round(share, 4), "gate_minimum": prov.MIN_VALID_SHARE,
                 "median_residual_x1000": float(np.median(res[valid])),
                 "blind_check": "150 random points (Dec 2026): main material right at 31 %, "
                                "main or second at 47 %; sand and vegetation F1 0.71 / 0.72, "
                                "roofs and asphalt 0.30-0.33 (README, Validation)"},
        versions=enmap._versions(),
        attribution=enmap.attribution(scene))
    (OUT / "fractions_30m.json").write_text(json.dumps(side, indent=1), encoding="utf-8")

    cols = [f"enmap: {n}" for n in names if n != lib.SAND] + BUILDING_FEATURES + DEPTHS
    cols = cols + [v3.SHADOW]  # App v1.10 (row 75a); 0 where a city has no 4 m heights.
    table = prov.feature_table(cols + v3.ring_columns(cols) + v3.CONTEXT, V3_DECREASING)
    table.to_csv(REPO_ROOT / "docs" / "heat_model_inputs.csv", index=False)
    print(f"{tif.name}: {tif.stat().st_size / 1e6:.2f} MB, {share:.2%} of land pixels; "
          f"{len(table)} model inputs listed")


if __name__ == "__main__":
    main()
