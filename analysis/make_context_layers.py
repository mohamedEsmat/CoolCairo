"""Context layers (app v1.12): land cover, tree canopy and two context cards for the display district.

* ESA WorldCover 2021 (10 m, v200; Zanaga et al. 2022, CC BY 4.0) from Planetary Computer: the
  share of each 90 m block in tree cover, grass / shrub / crop, built-up, bare and water.
* Meta / WRI global canopy height (1 m, 2024; Tolan et al. 2024, CC BY 4.0) from the public
  dataforgood-fb-data bucket (cloud-optimised GeoTIFF, only our window is read): the share of
  each block under tree canopy at least 3 m tall, and that canopy's mean height. This tells
  street trees (small canopy patches) apart from parks, which 10 m land cover blurs.
* GHSL card: built-up surface 1975-2020 (GHS-BUILT-S R2023A) for the district and east Cairo,
  and the degree of urbanisation (GHS-SMOD 2020) at the district.
* Surface urban heat island card, by the method of the Yale Global Surface UHI Explorer
  (Chakraborty & Lee 2019): urban minus rural median summer daytime surface temperature, here
  from our own Landsat median over the model area (urban = GHSL built-up share >= 30 % of a 30 m
  pixel; rural = under 2 %). Computed by us; it is not Yale's published figure.

No account or key. Additive (coolcairo.addons): `landCover`, `canopy`, `ghslContext`, `uhiCard`
and the block arrays wc*/canopy* are added. Run from analysis/:
    uv run python make_context_layers.py
"""

from __future__ import annotations

import sys

import numpy as np
import odc.stac
import pystac_client
import planetary_computer
import rasterio
import rioxarray
import xarray as xr
from odc.geo.geobox import GeoBox
from pyproj import Transformer
from rasterio.enums import Resampling

from coolcairo import addons, ghsl
from coolcairo.config import DATA_DIR, load_config

CHM_URL = "https://dataforgood-fb-data.s3.amazonaws.com/forests/v1/alsgedi_global_v6_float/chm/{}.tif"
CANOPY_MIN_M = 3.0
WC = {"tree": [10], "green": [20, 30, 40, 90, 95, 100], "built": [50], "bare": [60, 70], "water": [80]}


def quadkey(lat: float, lon: float, z: int) -> str:
    n = 2 ** z
    x = int((lon + 180) / 360 * n)
    y = int((1 - np.log(np.tan(np.radians(lat)) + 1 / np.cos(np.radians(lat))) / np.pi) / 2 * n)
    return "".join(str(((x >> (i - 1)) & 1) + 2 * ((y >> (i - 1)) & 1)) for i in range(z, 0, -1))


def block_grid(district: dict, res: float) -> GeoBox:
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    x0, y0 = district["originX"], district["originY"]
    return GeoBox.from_bbox((x0, y0, x0 + cols * size, y0 + rows * size), crs=district["crs"], resolution=res)


def to_blocks(arr: np.ndarray, district: dict) -> np.ndarray:
    """(y north->south, x) fine grid -> per-block mean, row 0 = south, row-major."""
    rows, cols = district["rows"], district["cols"]
    f = arr.shape[0] // rows
    with np.errstate(invalid="ignore"):
        m = np.nanmean(arr.reshape(rows, f, cols, f), axis=(1, 3))
    return m[::-1].ravel()


def land_cover(district: dict, bbox: list[float]) -> tuple[dict, dict]:
    cat = pystac_client.Client.open("https://planetarycomputer.microsoft.com/api/stac/v1",
                                    modifier=planetary_computer.sign_inplace)
    items = [i for i in cat.search(collections=["esa-worldcover"], bbox=bbox).items() if "2021" in i.id]
    ds = odc.stac.load(items, bands=["map"], geobox=block_grid(district, 10.0), resampling="nearest")
    cls = ds["map"].isel(time=0).values
    blocks = {}
    for name, codes in WC.items():
        blocks["wc" + name.capitalize()] = addons.rounded(to_blocks(np.isin(cls, codes).astype(float), district), 3)
    shares = {k: float(np.isin(cls, c).mean()) for k, c in WC.items()}
    print("WorldCover district shares:", {k: f"{v:.1%}" for k, v in shares.items()})
    return blocks, {"available": 1, "source": "ESA WorldCover 10 m 2021 v200 (Zanaga et al. 2022), CC BY 4.0",
                    "item": items[0].id, **{k + "Share": round(v, 4) for k, v in shares.items()}}


def canopy(district: dict, lat: float, lon: float) -> tuple[dict, dict]:
    qk = quadkey(lat, lon, 9)
    with rasterio.Env(GDAL_DISABLE_READDIR_ON_OPEN="EMPTY_DIR", GDAL_HTTP_MAX_RETRY="3"):
        src = rioxarray.open_rasterio("/vsicurl/" + CHM_URL.format(qk), masked=True).sel(band=1)
        gb = block_grid(district, 1.0)
        l, b, r, t = gb.extent.to_crs(src.rio.crs).boundingbox
        win = src.rio.clip_box(l - 50, b - 50, r + 50, t + 50).load()
    target = xr.DataArray(np.zeros(gb.shape, "float32"), dims=("y", "x"),
                          coords={"y": gb.coords["y"].values, "x": gb.coords["x"].values}).rio.write_crs(district["crs"])
    chm = win.rio.reproject_match(target, resampling=Resampling.nearest).values
    tall = (chm >= CANOPY_MIN_M).astype(float)
    tall[~np.isfinite(chm)] = np.nan
    cover = to_blocks(tall, district)
    h = np.where(chm >= CANOPY_MIN_M, chm, np.nan)
    rows, cols = district["rows"], district["cols"]
    f = h.shape[0] // rows
    with np.errstate(invalid="ignore"):
        mean_h = np.nanmean(h.reshape(rows, f, cols, f), axis=(1, 3))[::-1].ravel()
    print(f"Canopy >= {CANOPY_MIN_M:.0f} m: {np.nanmean(tall):.1%} of the district, "
          f"mean height {np.nanmean(h):.1f} m (tile {qk})")
    return ({"canopyCover": addons.rounded(cover, 3), "canopyHeightM": addons.rounded(mean_h, 2)},
            {"available": 1, "minHeightM": CANOPY_MIN_M, "districtCover": round(float(np.nanmean(tall)), 4),
             "meanHeightM": round(float(np.nanmean(h)), 2), "tile": qk,
             "source": "Meta / WRI global canopy height 1 m (Tolan et al. 2024), CC BY 4.0"})


def ghsl_context(cfg, district: dict) -> dict:
    epochs = [1975, 1990, 2000, 2010, 2020]
    for y in epochs:
        ghsl.PRODUCTS[f"built{y}"] = ("GHS_BUILT_S_GLOBE_R2023A", f"GHS_BUILT_S_E{y}_GLOBE_R2023A_54009_100")
    ghsl.PRODUCTS["smod"] = ("GHS_SMOD_GLOBE_R2023A", "GHS_SMOD_E2020_GLOBE_R2023A_54009_1000")
    model_bbox = cfg["model_aoi"]["bbox_wgs84"]
    disp_bbox = cfg["display_aoi"]["bbox_wgs84"]
    to_moll = Transformer.from_crs("EPSG:4326", ghsl.MOLLWEIDE, always_xy=True)

    def inside(da, bbox):
        w, s, e, n = ghsl.mollweide_bbox(bbox)
        return da.sel(x=slice(w, e), y=slice(n, s))

    district_km2, east_km2 = [], []
    for y in epochs:
        da = ghsl.read(f"built{y}", model_bbox)
        district_km2.append(round(float(inside(da, disp_bbox).sum()) / 1e6, 3))
        east_km2.append(round(float(inside(da, model_bbox).sum()) / 1e6, 2))
    smod = ghsl.read("smod", disp_bbox, pad_m=2000)
    cx, cy = to_moll.transform((disp_bbox[0] + disp_bbox[2]) / 2, (disp_bbox[1] + disp_bbox[3]) / 2)
    code = int(smod.sel(x=cx, y=cy, method="nearest"))
    names = {30: "urban centre", 23: "dense urban cluster", 22: "semi-dense urban cluster", 21: "suburban",
             13: "rural cluster", 12: "low-density rural", 11: "very low-density rural", 10: "water"}
    print(f"GHSL built-up, district km2 {district_km2}; east Cairo km2 {east_km2}; SMOD {code}")
    return {"available": 1, "epochs": epochs, "districtBuiltKm2": district_km2, "eastCairoBuiltKm2": east_km2,
            "smodCode": code, "smodName": names.get(code, "unknown"),
            "source": "GHSL R2023A: GHS-BUILT-S 1975-2020 (100 m), GHS-SMOD 2020 (1 km), European Commission JRC, CC BY 4.0"}


def uhi_card() -> dict:
    lst = xr.open_dataarray(DATA_DIR / "lst_30m.nc").values
    built = xr.open_dataarray(DATA_DIR / "ghsl_built_30m.nc").values
    ok = np.isfinite(lst) & np.isfinite(built) & (lst > 25)   # > 25 C drops water and bad pixels
    urban = ok & (built >= 0.30)
    rural = ok & (built < 0.02)
    u, r = float(np.median(lst[urban])), float(np.median(lst[rural]))
    print(f"SUHI: urban {u:.2f} C ({urban.sum()} px) - rural {r:.2f} C ({rural.sum()} px) = {u - r:+.2f} C")
    return {"available": 1, "urbanC": round(u, 2), "ruralC": round(r, 2), "suhiC": round(u - r, 2),
            "urbanPixels": int(urban.sum()), "ruralPixels": int(rural.sum()), "urbanMinBuilt": 0.30,
            "ruralMaxBuilt": 0.02,
            "method": ("Summer daytime surface urban heat island by the Yale Global Surface UHI Explorer's "
                       "method (Chakraborty & Lee 2019): median Landsat summer surface temperature 2023-25 of "
                       "urban 30 m pixels (GHSL built-up share >= 30%) minus rural ones (< 2%) in east Cairo. "
                       "Computed by CoolCairo, not Yale's published value; no elevation matching.")}


def main() -> int:
    cfg = load_config()
    district, text = addons.load()
    x, y = addons.block_centres(district)
    lon, lat = Transformer.from_crs(district["crs"], "EPSG:4326", always_xy=True).transform(x.mean(), y.mean())
    wc_blocks, wc_info = land_cover(district, cfg["display_aoi"]["bbox_wgs84"])
    ch_blocks, ch_info = canopy(district, lat, lon)
    addons.write(district, text,
                 top={"landCover": wc_info, "canopy": ch_info, "ghslContext": ghsl_context(cfg, district),
                      "uhiCard": uhi_card()},
                 blocks={**wc_blocks, **ch_blocks})
    return 0


if __name__ == "__main__":
    sys.exit(main())
