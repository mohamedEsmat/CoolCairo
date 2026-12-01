"""Row 7: does simulating Sentinel-2 with Gaussian SRFs (course method) instead of box passbands
change the EnMAP vs S2 comparison? Recomputes the two published tests with both simulations."""
import numpy as np
import xarray as xr

from coolcairo import enmap, separability
from coolcairo.buildings import footprint_mask
from coolcairo.config import geobox_for, load_config
from coolcairo.model import spatial_groups, training_rows
from coolcairo.pipeline import (
    FINE_RESOLUTION,
    build_blocks,
    load_enmap,
    load_osm_buildings,
    load_sentinel2,
)

# Sentinel-2A centre / FWHM (nm), same table as the course's hsi_utils.SENTINEL2_BANDS (+ B08)
S2_GAUSS = {"B02": (492.4, 66), "B03": (559.8, 36), "B04": (664.6, 31),
            "B08": (832.8, 106), "B11": (1613.7, 91), "B12": (2202.4, 175)}


def simulate_gauss(refl: xr.DataArray) -> xr.Dataset:
    wl = refl.wavelength.values
    out = xr.Dataset()
    for name, (c, fwhm) in S2_GAUSS.items():
        s = fwhm / (2 * np.sqrt(2 * np.log(2)))
        w = np.exp(-0.5 * ((wl - c) / s) ** 2)
        w[w < 1e-4] = 0
        wda = xr.DataArray(w, dims="wavelength", coords={"wavelength": wl})
        out[name] = (refl * wda).sum("wavelength", skipna=True) / (wda * refl.notnull()).sum("wavelength")
    return out


cfg = load_config()
refl = load_enmap(cfg)
print("EnMAP bands kept:", refl.sizes["wavelength"])
box, gau = enmap.simulate_sentinel2(refl), simulate_gauss(refl)
for b in S2_GAUSS:
    n_box = int(((refl.wavelength >= enmap.S2_PASSBANDS_NM[b][0]) & (refl.wavelength <= enmap.S2_PASSBANDS_NM[b][1])).sum())
    d = (gau[b] - box[b]).values
    print(f"{b}: {n_box:2d} EnMAP bands in box; mean |gauss-box| = {np.nanmean(np.abs(d)):.4f} refl")

# Test 1: heat R2 per block (same as report heat_r2_table, block spectra only)
blocks, material, buildings = build_blocks(cfg)
train = training_rows(blocks, cfg["min_building_coverage"])
sets = {
    "S2 sim, box (published)": separability.block_spectra(box.to_array("feature"), 3, train),
    "S2 sim, Gaussian SRF": separability.block_spectra(gau.to_array("feature"), 3, train),
    "EnMAP full spectrum": separability.block_spectra(refl, 3, train),
}
for t in (1000, 2000, 3000):
    print(f"\nHeat R2, held-out tiles {t} m")
    print(separability.heat_r2(sets, train.lst_c.to_numpy(), spatial_groups(train, t), cfg["cv_folds"]).round(3).to_string())

# Test 2: material separability (same as report)
s2 = load_sentinel2(cfg)
osm = load_osm_buildings(cfg)
roof10 = footprint_mask(osm, geobox_for(cfg, "model_aoi", FINE_RESOLUTION)).values
s2_30 = s2.coarsen(x=3, y=3, boundary="trim").mean().assign_coords(x=refl.x, y=refl.y)
ndvi30 = ((s2_30.B08 - s2_30.B04) / (s2_30.B08 + s2_30.B04)).values
labels = separability.labels_30m(roof10, ndvi30, cfg["s2_classification"]["ndvi_vegetation"])
sep = separability.compare({
    "S2 sim, box (published)": box.to_array("feature"),
    "S2 sim, Gaussian SRF": gau.to_array("feature"),
    "EnMAP full spectrum": refl.rename(wavelength="feature"),
}, labels, refl.x.values, refl.y.values, cfg["cv_tile_size"], cfg["cv_folds"])
print("\nMaterial separability")
print(sep.round(3).to_string())
