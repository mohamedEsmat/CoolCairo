"""Hottest days per block (app v1.5): per-scene Landsat surface temperature on the display grid.

The app's heat map is the median of every clear summer scene (2023-2025). This script keeps the
scenes apart for the 24 x 24 display blocks only, so the app can also show
  * the 95th percentile per block ("hottest days": what a block reaches on its hottest ~5% of days),
  * the spread per block (25th-75th percentile, min, max) as a box plot,
  * the district's median on each scene date.

Same scenes, masks and scaling as `stac.landsat_lst` (USGS C2 L2 ST_B10, QA bits 0-4 rejected).
No account or key: Planetary Computer signs URLs anonymously.

Additive: the new arrays are added to export/district.json (and the copy in unity/); no existing
key or value changes (checked before writing). Run from analysis/:
    uv run python make_hot_days.py
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np
import odc.stac
import xarray as xr
from odc.geo.geobox import GeoBox

from coolcairo import stac
from coolcairo.config import DATA_DIR, EXPORT_DIR, load_config

ROOT = Path(__file__).resolve().parent
UNITY_COPY = ROOT.parent / "unity" / "Assets" / "CoolCairo" / "Data" / "district.json"
CACHE = DATA_DIR / "lst_display_scenes_90m.npz"
MIN_CLEAR = 0.5   # a scene counts for a block when at least half its 30 m pixels are clear


def scenes_by_block(cfg, district: dict) -> xr.DataArray:
    """(time, row, col) block-mean LST in deg C, row 0 = south, NaN where the scene is cloudy."""
    if CACHE.exists():
        z = np.load(CACHE)
        return xr.DataArray(z["lst"], dims=("time", "row", "col"),
                            coords={"time": z["time"].astype("datetime64[ns]")}, name="lst_c")
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    x0, y0 = district["originX"], district["originY"]
    px = cfg.pixel_size
    geobox = GeoBox.from_bbox((x0, y0, x0 + cols * size, y0 + rows * size), crs=cfg.crs, resolution=px)
    items = stac.search(cfg, stac.LANDSAT_COLLECTION, cfg["display_aoi"]["bbox_wgs84"], stac.LANDSAT_QUERY)
    print(f"{len(items)} Landsat items", flush=True)
    ds = odc.stac.load(items, bands=["lwir11", "qa_pixel"], geobox=geobox, groupby="solar_day",
                       resampling={"qa_pixel": "nearest", "*": "bilinear"}, chunks={"time": 1})
    clear = (ds.qa_pixel & stac.LANDSAT_QA_REJECT_MASK) == 0
    kelvin = ds.lwir11.where((ds.lwir11 > 0) & clear) * stac.LANDSAT_ST_SCALE + stac.LANDSAT_ST_OFFSET
    celsius = (kelvin - 273.15).compute()
    f = int(round(size / px))
    # 30 m pixels -> 90 m blocks (mean of the clear pixels), y runs north -> south in the raster.
    arr = celsius.values  # (time, y, x)
    t, ny, nx = arr.shape
    blocks = arr.reshape(t, ny // f, f, nx // f, f)
    n_clear = np.isfinite(blocks).sum(axis=(2, 4))
    with np.errstate(invalid="ignore"):
        mean = np.nanmean(blocks, axis=(2, 4))
    mean[n_clear < MIN_CLEAR * f * f] = np.nan
    mean = mean[:, ::-1, :]   # row 0 = south, as district.json
    out = xr.DataArray(mean, dims=("time", "row", "col"),
                       coords={"time": celsius.time.values}, name="lst_c")
    CACHE.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(CACHE, lst=mean, time=celsius.time.values.astype("datetime64[ns]"))
    return out


def main() -> int:
    cfg = load_config()
    path = EXPORT_DIR / "district.json"
    text = path.read_text(encoding="utf-8")
    district = json.loads(text)
    if json.dumps(district, separators=(",", ":")) != text:
        print("district.json does not round-trip byte for byte; refusing to rewrite it.")
        return 1
    scenes = scenes_by_block(cfg, district)
    rows, cols = district["rows"], district["cols"]
    flat = scenes.values.reshape(len(scenes.time), rows * cols)
    valid = np.array(district["blocks"]["valid"]) == 1
    # Keep only scenes that see most of the district (a sliver of a scene is not a "day").
    seen = np.isfinite(flat[:, valid]).mean(axis=1)
    keep = seen >= 0.8
    flat = flat[keep]
    dates = [str(np.datetime_as_string(t, unit="D")) for t in scenes.time.values[keep]]
    print(f"{keep.sum()} of {len(keep)} scenes see >= 80% of the district's valid blocks")

    def pct(q: float) -> list[float]:
        with np.errstate(invalid="ignore"):
            v = np.nanpercentile(flat, q, axis=0)
        return [round(float(x), 4) if np.isfinite(x) and ok else -999.0 for x, ok in zip(v, valid)]

    p95, p75, p50, p25 = pct(95), pct(75), pct(50), pct(25)
    lo, hi = pct(0), pct(100)
    count = [int(np.isfinite(flat[:, b]).sum()) if valid[b] else 0 for b in range(rows * cols)]
    with np.errstate(invalid="ignore"):
        district_median = [round(float(np.nanmedian(s[valid])), 3) for s in flat]

    # Sanity: the median of scenes should sit close to the app's heat map (median composite).
    lst = np.array(district["blocks"]["lstC"])
    diff = np.array(p50)[valid] - lst[valid]
    print(f"median-of-scenes minus heat map: median {np.median(diff):+.2f} C, "
          f"90% within {np.percentile(np.abs(diff), 90):.2f} C")
    print(f"p95 minus median: median {np.median(np.array(p95)[valid] - np.array(p50)[valid]):+.2f} C")

    blocks = district["blocks"]
    for key in ("lstP95C", "lstP75C", "lstP25C", "lstMinC", "lstMaxC", "lstScenes"):
        if key in blocks:
            del blocks[key]   # re-running replaces only this script's own keys
    blocks.update(lstP95C=p95, lstP75C=p75, lstP25C=p25, lstMinC=lo, lstMaxC=hi, lstScenes=count)
    district["hotDays"] = {
        "available": 1,
        "scenes": int(keep.sum()),
        "dates": dates,
        "districtMedianC": district_median,
        "percentile": 95,
        "method": ("Each clear Landsat 8/9 summer scene (Jun-Aug 2023-2025, ~10:30 local, USGS C2 L2 "
                   "surface temperature) averaged per 90 m block; per block the 95th percentile of "
                   "its scenes is its 'hottest days' value. Surface, not air, temperature."),
    }
    out = json.dumps(district, separators=(",", ":"))
    # Every old key and value must be unchanged.
    before = json.loads(text)
    after = json.loads(out)
    for k, v in before.items():
        if k == "blocks":
            assert all(after["blocks"][bk] == bv for bk, bv in v.items()), "a block array changed"
        else:
            assert after[k] == v, f"{k} changed"
    path.write_text(out, encoding="utf-8")
    UNITY_COPY.write_text(out, encoding="utf-8")
    print(f"wrote {path} and {UNITY_COPY}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
