"""Row 14: per-band signal-to-noise ratio of our 203 kept EnMAP bands.

Homogeneous-area method: in 3 x 3 patches of uniform open sand, pixel-to-pixel variation is mostly
sensor noise, so SNR = local mean / local standard deviation; the median over many patches is a
robust estimate (real surface texture can only lower it, so this is a lower bound).
Run from CoolCairo/analysis with its .venv python.
"""
import numpy as np
from scipy.ndimage import uniform_filter

from coolcairo import library as lib
from coolcairo.buildings import footprint_mask
from coolcairo.config import geobox_for, load_config
from coolcairo.pipeline import FINE_RESOLUTION, load_enmap, load_osm_buildings

cfg = load_config()
refl = load_enmap(cfg)
fine = geobox_for(cfg, "model_aoi", FINE_RESOLUTION)
roof10 = footprint_mask(load_osm_buildings(cfg), fine).values
shape = (refl.sizes["y"], refl.sizes["x"])
masks = lib.rule_masks(refl, roof10, np.zeros_like(roof10, bool), np.zeros(shape))
sand = masks[lib.SAND]
angle = lib.neighbour_angle(refl)
uniform = sand & (angle <= np.nanpercentile(angle[sand], 25))  # Most uniform quarter of sand
print(f"uniform sand patches used: {int(uniform.sum()):,}")

wl = refl.wavelength.values
v = refl.values.astype("float64")
snr = np.empty(len(wl))
for b in range(len(wl)):
    m = uniform_filter(v[b], 3)
    sd = np.sqrt(np.maximum(uniform_filter(v[b] ** 2, 3) - m ** 2, 0) * 9 / 8)
    snr[b] = np.nanmedian((m / sd)[uniform])

order = np.argsort(snr)
print("\nLowest-SNR bands:")
for i in order[:12]:
    print(f"  {wl[i]:7.1f} nm  SNR {snr[i]:6.1f}")
print(f"\nMedian SNR all bands {np.median(snr):.0f}; VNIR (<1000 nm) {np.median(snr[wl < 1000]):.0f};"
      f" SWIR (>1000 nm) {np.median(snr[wl > 1000]):.0f}")
for lo, hi in ((420, 450), (1300, 1330), (1480, 1520), (1750, 1780), (1990, 2030), (2350, 2400)):
    sel = (wl >= lo) & (wl <= hi)
    if sel.any():
        print(f"  edge {lo}-{hi} nm: {sel.sum()} bands, SNR {snr[sel].round(0).astype(int).tolist()}")
low = snr < 0.25 * np.median(snr)
print(f"\nBands below a quarter of the median SNR: {int(low.sum())} -> "
      f"{[round(float(w)) for w in wl[low]]}")

# Method 2 (texture-free): noise is independent between bands, texture is shared by neighbours.
# r = x_b - (x_{b-1} + x_{b+1}) / 2 removes the shared part; for white noise var(r) = 1.5 sigma^2.
# Only bands whose neighbours are both kept and within 15 nm (not across a dropped window).
pix = v[:, uniform]                                    # (band, n)
snr2 = np.full(len(wl), np.nan)
for b in range(1, len(wl) - 1):
    if wl[b + 1] - wl[b - 1] > 30:
        continue
    r = pix[b] - (pix[b - 1] + pix[b + 1]) / 2
    sigma = (np.percentile(r, 75) - np.percentile(r, 25)) / 1.349 / np.sqrt(1.5)  # robust std
    snr2[b] = np.median(pix[b]) / sigma
ok = np.isfinite(snr2)
print(f"\nMethod 2 (band-difference): median SNR {np.nanmedian(snr2):.0f}; "
      f"VNIR {np.nanmedian(snr2[wl < 1000]):.0f}; SWIR {np.nanmedian(snr2[wl > 1000]):.0f}")
for i in np.argsort(np.where(ok, snr2, np.inf))[:12]:
    print(f"  {wl[i]:7.1f} nm  SNR {snr2[i]:6.0f}")
for lo, hi in ((420, 450), (1300, 1330), (1480, 1520), (1750, 1780), (1990, 2030), (2300, 2400)):
    sel = ok & (wl >= lo) & (wl <= hi)
    if sel.any():
        print(f"  {lo}-{hi} nm: SNR {snr2[sel].round(0).astype(int).tolist()}")
low2 = ok & (snr2 < 0.25 * np.nanmedian(snr2))
print(f"Bands below a quarter of the median: {int(low2.sum())} -> {[round(float(w)) for w in wl[low2]]}")
