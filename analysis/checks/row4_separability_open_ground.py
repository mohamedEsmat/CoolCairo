"""Re-check the PoC's building-vs-desert separability with cleaner "open ground" labels.

The PoC labels open ground as > 300 m from any OSM building. OSM misses many buildings in east
Cairo (found in row 4/20), so this reruns the same comparison (same features, classifier,
spatial folds) with open ground that is also > 300 m from any Open Buildings building, and
re-derives the Sentinel-2 bare-soil threshold the same way.

Run from CoolCairo/analysis with its .venv:
    .venv/Scripts/python checks/row4_separability_open_ground.py
"""

import numpy as np
import pandas as pd
from scipy.ndimage import distance_transform_edt

from coolcairo import enmap, separability
from coolcairo import library as lib
from coolcairo.buildings import footprint_mask
from coolcairo.classify import bare_soil_index, soil_threshold
from coolcairo.config import geobox_for, load_config
from coolcairo.pipeline import (
    FINE_RESOLUTION,
    load_enmap,
    load_open_buildings_heights,
    load_osm_buildings,
    load_sentinel2,
)

cfg = load_config()
osm = load_osm_buildings(cfg)
heights = load_open_buildings_heights(cfg)
s2 = load_sentinel2(cfg)
fine = geobox_for(cfg, "model_aoi", FINE_RESOLUTION)
roof10 = footprint_mask(osm, fine).values
refl = load_enmap(cfg)

# --- Separability (as report/compute.py) ---------------------------------------------------
s2_30 = s2.coarsen(x=3, y=3, boundary="trim").mean().assign_coords(x=refl.x, y=refl.y)
ndvi30 = ((s2_30.B08 - s2_30.B04) / (s2_30.B08 + s2_30.B04)).values
old = separability.labels_30m(roof10, ndvi30, cfg["s2_classification"]["ndvi_vegetation"])
ob_far = lib.building_distance_30m(heights, refl) > 300
new = old.copy()
new[(new == separability.OPEN) & ~ob_far] = -1

bands = list(enmap.S2_PASSBANDS_NM)
sets = {
    "Sentinel-2, BSI index only (rule in use)": bare_soil_index(s2_30).expand_dims(feature=["BSI"]),
    "Sentinel-2, 6 bands": s2_30[bands].to_array("feature"),
    "EnMAP reduced to Sentinel-2 bands": enmap.simulate_sentinel2(refl).to_array("feature"),
    "EnMAP full spectrum": refl.rename(wavelength="feature"),
}
out = []
for name, labels in (("OSM only (PoC)", old), ("OSM + Open Buildings", new)):
    t = separability.compare(sets, labels, refl.x.values, refl.y.values,
                             cfg["cv_tile_size"], cfg["cv_folds"])
    base, fused, _ = separability.fused_accuracy(s2_30[bands].to_array("feature"), refl, labels,
                                                 refl.x.values, refl.y.values,
                                                 cfg["cv_tile_size"], cfg["cv_folds"])
    t = pd.concat([t, pd.DataFrame([{"features": "Sentinel-2 + EnMAP (50 PCs)",
                                     "balanced_accuracy": fused}])])
    t["labels"] = name
    t["n_built"], t["n_open"] = t.attrs.get("n_built"), t.attrs.get("n_open")
    print(f"{name}: built {int((labels == 1).sum())}, open {int((labels == 0).sum())}")
    out.append(t)
table = pd.concat(out).pivot_table(index="features", columns="labels",
                                   values="balanced_accuracy", sort=False)
print(table.round(3).to_string())

# --- Soil threshold (as report/compute.py, 10 m) ---------------------------------------------
open_osm = distance_transform_edt(roof10 == 0) * FINE_RESOLUTION > 300
dist_ob = distance_transform_edt(~(heights.values > 2.0)) * abs(float(heights.x[1] - heights.x[0]))
ob10 = lib.to_pixels(dist_ob, heights, refl)  # 30 m; expand to 10 m by repetition
ob10 = np.repeat(np.repeat(ob10, 3, axis=0), 3, axis=1)[: roof10.shape[0], : roof10.shape[1]]
pad = np.zeros(roof10.shape, bool)
pad[: ob10.shape[0], : ob10.shape[1]] = ob10 > 300
for name, og in (("OSM only (PoC)", open_osm), ("OSM + Open Buildings", open_osm & pad)):
    thr, acc = soil_threshold(s2, roof10.astype(bool), og, cfg["s2_classification"]["ndvi_vegetation"])
    print(f"soil threshold, {name}: BSI > {thr:.3f}, balanced accuracy {acc:.3f}, "
          f"open cells {int(og.sum())}")
