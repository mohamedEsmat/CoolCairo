"""Row 9: does the Landsat QA_PIXEL cloud mask wrongly remove bright desert sand?

Run from CoolCairo/analysis with its .venv python. Downloads QA_PIXEL + ST_B10 for the summer
scenes (model area, 30 m), then compares, per surface type (built / open sand / vegetation /
bright open), how often the mask keeps a pixel and how the median LST changes with the mask.
"""
import numpy as np
import odc.stac

from coolcairo import separability, stac
from coolcairo.buildings import footprint_mask
from coolcairo.config import geobox_for, load_config
from coolcairo.pipeline import FINE_RESOLUTION, load_osm_buildings, load_sentinel2

cfg = load_config()
geobox = geobox_for(cfg, "model_aoi")
bbox = cfg["model_aoi"]["bbox_wgs84"]
items = stac.search(cfg, stac.LANDSAT_COLLECTION, bbox, stac.LANDSAT_QUERY)
ds = odc.stac.load(items, bands=["lwir11", "qa_pixel"], geobox=geobox, groupby="solar_day",
                   resampling={"qa_pixel": "nearest", "*": "bilinear"},
                   chunks={"time": 1, "x": 2048, "y": 2048}).compute()
n = ds.sizes["time"]
qa = ds.qa_pixel.values.astype(np.int64)
valid = (ds.lwir11.values > 0) & ((qa & 1) == 0)                  # has data
clear = valid & ((qa & stac.LANDSAT_QA_REJECT_MASK) == 0)          # what the pipeline keeps
print(f"{n} scenes, grid {ds.sizes['y']}x{ds.sizes['x']}")

# Surface types on the same 30 m grid
s2 = load_sentinel2(cfg)
s2_30 = s2.coarsen(x=3, y=3, boundary="trim").mean()
s2_30 = s2_30.isel(y=slice(0, ds.sizes["y"]), x=slice(0, ds.sizes["x"]))
ndvi = ((s2_30.B08 - s2_30.B04) / (s2_30.B08 + s2_30.B04)).values
bright = ((s2_30.B02 + s2_30.B03 + s2_30.B04) / 3).values
roof10 = footprint_mask(load_osm_buildings(cfg), geobox_for(cfg, "model_aoi", FINE_RESOLUTION)).values
lab = separability.labels_30m(roof10, ndvi, cfg["s2_classification"]["ndvi_vegetation"])
lab = lab[: ds.sizes["y"], : ds.sizes["x"]]
open_ = lab == separability.OPEN
groups = {
    "built (pure roof)": lab == separability.BUILT,
    "open sand / bare": open_,
    "  brightest 10% of open": open_ & (bright >= np.nanpercentile(bright[open_], 90)),
    "vegetation (NDVI>0.3)": ndvi > 0.3,
    "all pixels": np.ones_like(open_),
}

kelvin = ds.lwir11.values * stac.LANDSAT_ST_SCALE + stac.LANDSAT_ST_OFFSET - 273.15
lst_mask = np.nanmedian(np.where(clear, kelvin, np.nan), axis=0)
lst_nomask = np.nanmedian(np.where(valid, kelvin, np.nan), axis=0)

kept = clear.sum(0) / np.maximum(valid.sum(0), 1)
cloudbit = (valid & ((qa >> 3) & 1 == 1)).sum(0) / np.maximum(valid.sum(0), 1)
dilated = (valid & ((qa >> 1) & 1 == 1)).sum(0) / np.maximum(valid.sum(0), 1)
print(f"\n{'surface':26s} {'pixels':>8s} {'kept %':>7s} {'cloud bit %':>11s} {'dilated %':>9s} "
      f"{'<80% kept':>9s} {'LST masked':>10s} {'no mask':>8s} {'diff':>6s}")
for name, m in groups.items():
    m = m & np.isfinite(lst_mask)
    d = lst_mask[m] - lst_nomask[m]
    print(f"{name:26s} {m.sum():8,d} {100*kept[m].mean():7.1f} {100*cloudbit[m].mean():11.2f} "
          f"{100*dilated[m].mean():9.2f} {100*(kept[m] < 0.8).mean():8.2f}% {np.nanmean(lst_mask[m]):10.2f} "
          f"{np.nanmean(lst_nomask[m]):8.2f} {np.nanmean(d):+6.2f}")

# Scenes where the mask flags much more open sand than roofs = mask fooled by sand
print("\nScenes where >2% of open-sand pixels are flagged (cloud or dilated cloud):")
for t in range(n):
    fs = 1 - clear[t][open_ & valid[t]].mean() if (open_ & valid[t]).any() else np.nan
    fb = 1 - clear[t][(lab == separability.BUILT) & valid[t]].mean()
    if fs > 0.02:
        print(f"  {str(ds.time.values[t])[:10]}: open sand {100*fs:5.1f}% flagged, roofs {100*fb:5.1f}%")
