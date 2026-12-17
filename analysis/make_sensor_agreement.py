"""Sensor agreement (app v1.12): do EnMAP, Sentinel-2 and Landsat see the same block?

Three independent estimates of two shares per 90 m block, vegetation and bare sand:
  * Sentinel-2 (10 m, summer 2023-25 median): the app's Sentinel-2 materials (classify.py rules);
  * EnMAP (30 m, one April 2025 scene): fully constrained unmixing with the checked library;
  * Landsat 8/9 (30 m, summer 2023-25 median surface reflectance, USGS C2 L2): the same rules as
    Sentinel-2 (NDVI for vegetation, the Bare Soil Index cut for sand, brightness for dark).
Per block the disagreement is the largest spread between the three (max - min) over the two
shares; <= 0.10 is "agree", <= 0.25 "partly", above "disagree". Where all three agree, the
materials (and so the cooling effects that depend on them) rest on more than one sensor.

The top-fraction confidence tried earlier helped vegetation and sand only; this is why it uses
those two shares, the ones all three sensors can measure.

Additive (coolcairo.addons): `sensorAgreement` and the block arrays landsatVeg, landsatSand,
agreeSpread, agreeClass are added. Run from analysis/:
    uv run python make_sensor_agreement.py
"""

from __future__ import annotations

import sys

import numpy as np
import odc.stac
from odc.geo.geobox import GeoBox

from coolcairo import addons, stac
from coolcairo.config import load_config

SR_SCALE, SR_OFFSET = 0.0000275, -0.2
AGREE, PARTLY = 0.10, 0.25


def landsat_shares(cfg, district: dict) -> tuple[np.ndarray, np.ndarray, int]:
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    x0, y0 = district["originX"], district["originY"]
    geobox = GeoBox.from_bbox((x0, y0, x0 + cols * size, y0 + rows * size), crs=district["crs"], resolution=30.0)
    items = stac.search(cfg, stac.LANDSAT_COLLECTION, cfg["display_aoi"]["bbox_wgs84"], stac.LANDSAT_QUERY)
    bands = ["blue", "green", "red", "nir08", "swir16"]
    ds = odc.stac.load(items, bands=[*bands, "qa_pixel"], geobox=geobox, groupby="solar_day",
                       resampling={"qa_pixel": "nearest", "*": "bilinear"}, chunks={"time": 1})
    clear = (ds.qa_pixel & stac.LANDSAT_QA_REJECT_MASK) == 0
    med = {b: (ds[b].where((ds[b] > 0) & clear) * SR_SCALE + SR_OFFSET).clip(0, 1).median("time").compute().values
           for b in bands}
    rules = cfg["s2_classification"]
    ndvi = (med["nir08"] - med["red"]) / (med["nir08"] + med["red"])
    a, b = med["swir16"] + med["red"], med["nir08"] + med["blue"]
    bsi = (a - b) / (a + b)
    bright = (med["blue"] + med["green"] + med["red"]) / 3
    veg = ndvi > rules["ndvi_vegetation"]
    sand = ~veg & (bright > rules["brightness_dark_max"]) & (bsi > rules["bsi_soil_min"])
    f = int(round(size / 30.0))

    def share(m):
        return m.astype(float).reshape(rows, f, cols, f).mean(axis=(1, 3))[::-1].ravel()

    return share(veg), share(sand), len(ds.time)


def main() -> int:
    cfg = load_config()
    district, text = addons.load()
    b = district["blocks"]
    valid = np.array(b["valid"]) == 1
    if "enmapVegetation" not in b:
        print("No EnMAP fractions in this district.")
        return 1
    l_veg, l_sand, scenes = landsat_shares(cfg, district)
    veg = np.stack([np.array(b["vegFrac"]), np.array(b["enmapVegetation"]), l_veg])
    sand = np.stack([np.array(b["soilFrac"]), np.array(b["enmapSand"]), l_sand])
    spread = np.maximum(veg.max(0) - veg.min(0), sand.max(0) - sand.min(0))
    cls = np.where(spread <= AGREE, 2, np.where(spread <= PARTLY, 1, 0))
    spread[~valid] = np.nan
    cls[~valid] = -1
    shares = {k: float((cls[valid] == v).mean()) for k, v in (("agree", 2), ("partly", 1), ("disagree", 0))}
    pair = {}
    for (i, a), (j, c) in [((0, "s2"), (1, "enmap")), ((0, "s2"), (2, "landsat")), ((1, "enmap"), (2, "landsat"))]:
        pair[f"{a}_{c}_veg"] = round(float(np.corrcoef(veg[i][valid], veg[j][valid])[0, 1]), 3)
        pair[f"{a}_{c}_sand"] = round(float(np.corrcoef(sand[i][valid], sand[j][valid])[0, 1]), 3)
    print(f"Landsat: {scenes} scenes; district veg S2/EnMAP/Landsat "
          f"{veg[0][valid].mean():.3f}/{veg[1][valid].mean():.3f}/{veg[2][valid].mean():.3f}, sand "
          f"{sand[0][valid].mean():.3f}/{sand[1][valid].mean():.3f}/{sand[2][valid].mean():.3f}")
    print("classes:", {k: f"{v:.1%}" for k, v in shares.items()}, "correlations:", pair)
    addons.write(district, text,
                 top={"sensorAgreement": {
                     "available": 1, "agreeMax": AGREE, "partlyMax": PARTLY, "landsatScenes": scenes,
                     **{k + "Share": round(v, 4) for k, v in shares.items()}, "correlations": list(pair.values()),
                     "correlationNames": list(pair.keys()),
                     "method": ("Vegetation and bare-sand share of each block from Sentinel-2 (classification rules), "
                                "EnMAP (unmixing) and Landsat 8/9 surface reflectance (the same rules as Sentinel-2); "
                                "the block's disagreement is the largest spread between the three. Agree <= 0.10, "
                                "partly <= 0.25.")}},
                 blocks={"landsatVeg": addons.rounded(l_veg, 3), "landsatSand": addons.rounded(l_sand, 3),
                         "agreeSpread": addons.rounded(spread, 3), "agreeClass": [int(c) for c in cls]})
    return 0


if __name__ == "__main__":
    sys.exit(main())
