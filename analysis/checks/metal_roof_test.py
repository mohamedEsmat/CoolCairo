"""Can EnMAP tell metal roofs from other roofs? (master list 2.5, 17 Dec 2026)

Uses the 50 ACE sites a person labelled blind on 17 Dec (docs/ace/ace_review_log.csv, agreed
answers). Each site is a few 30 m EnMAP pixels (the red squares in docs/ace/ace_viewer.html).
Reads only the agreed labels and the squares: not the detection/control key.

1. Spectra: mean reflectance of the pixels at "Metal roof" sites vs "Other roof" sites.
2. Separability: spectral angle between the two means and to the confirmed library's classes; and a
   leave-one-site-out test (nearest mean by spectral angle) of metal vs other roof, per site.
3. Writes docs/spectral_library/metal_roof/ (summary.json, spectra.png, sites.csv).

Usage (from /analysis):  uv run python checks/metal_roof_test.py
"""

from __future__ import annotations

import json
import re
import sys

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt  # noqa: E402
import numpy as np  # noqa: E402
import pandas as pd  # noqa: E402
import xarray as xr  # noqa: E402
from pyproj import Transformer  # noqa: E402

sys.path.insert(0, "src")
from coolcairo.config import ANALYSIS_ROOT, REPO_ROOT  # noqa: E402
from coolcairo.enmap_materials import confirmed_library  # noqa: E402

OUT = REPO_ROOT / "docs" / "spectral_library" / "metal_roof"


def angle(a: np.ndarray, b: np.ndarray) -> float:
    c = np.dot(a, b) / (np.linalg.norm(a) * np.linalg.norm(b))
    return float(np.degrees(np.arccos(np.clip(c, -1, 1))))


def site_pixels(refl: xr.DataArray) -> dict[int, np.ndarray]:
    """Pixel spectra under each site's squares (centre of each 30 m ring -> nearest EnMAP pixel)."""
    html = (REPO_ROOT / "docs" / "ace" / "ace_viewer.html").read_text(encoding="utf-8")
    rows = json.loads(re.search(r"const P = (\[.*?\]);", html, re.S).group(1))
    to_utm = Transformer.from_crs(4326, 32636, always_xy=True)
    xs, ys = refl.x.values, refl.y.values
    out = {}
    for r in rows:
        spectra = []
        for ring in r["rings"]:
            lat = np.mean([p[0] for p in ring[:4]])
            lon = np.mean([p[1] for p in ring[:4]])
            x, y = to_utm.transform(lon, lat)
            i, j = int(np.abs(ys - y).argmin()), int(np.abs(xs - x).argmin())
            spectra.append(refl.values[:, i, j])
        out[int(r["n"])] = np.array(spectra)
    return out


def main() -> None:
    refl = xr.load_dataarray(ANALYSIS_ROOT / "data" / "enmap_30m.nc", engine="scipy")
    wl = refl.wavelength.values.astype(float)
    labels = pd.read_csv(REPO_ROOT / "docs" / "ace" / "ace_review_log.csv").set_index("#")
    px = site_pixels(refl)
    lib, _ = confirmed_library(refl, REPO_ROOT / "docs" / "spectral_library")

    rows = []
    for n, spectra in px.items():
        good = spectra[np.isfinite(spectra).all(axis=1) & (spectra.sum(axis=1) > 0)]
        if len(good) == 0:
            continue
        rows.append({"site": n, "label": labels.loc[n, "agreed_answer"], "pixels": len(good),
                     "spectrum": good.mean(axis=0)})
    sites = pd.DataFrame(rows)
    metal = sites[sites.label == "Metal roof"]
    other = sites[sites.label == "Other roof"]
    mixed = sites[sites.label == "Mixed"]
    m_mean = np.mean(np.stack(metal.spectrum), axis=0)
    o_mean = np.mean(np.stack(other.spectrum), axis=0)

    # Leave one site out: nearer (by spectral angle) to the metal or the other-roof mean?
    def loo(frame: pd.DataFrame, same: str) -> int:
        right = 0
        for _, r in frame.iterrows():
            mm = np.mean(np.stack(metal[metal.site != r.site].spectrum), axis=0)
            oo = np.mean(np.stack(other[other.site != r.site].spectrum), axis=0)
            guess = "Metal roof" if angle(r.spectrum, mm) < angle(r.spectrum, oo) else "Other roof"
            right += guess == same
        return right

    metal_right, other_right = loo(metal, "Metal roof"), loo(other, "Other roof")
    to_lib = {c: round(angle(m_mean, lib[c].to_numpy()), 2) for c in lib.columns if c.lower() != "shade"}
    albedo_band = (wl > 400) & (wl < 2400)
    summary = {
        "sites": {"metal_roof": int(len(metal)), "other_roof": int(len(other)), "mixed": int(len(mixed))},
        "pixels_metal": int(metal.pixels.sum()),
        "angle_metal_vs_other_roof_deg": round(angle(m_mean, o_mean), 2),
        "angle_metal_to_library_deg": to_lib,
        "nearest_library_class": min(to_lib, key=to_lib.get),
        "brightness_metal": round(float(np.nanmean(m_mean[albedo_band])), 4),
        "brightness_other_roof": round(float(np.nanmean(o_mean[albedo_band])), 4),
        "leave_one_site_out": {"metal_correct": metal_right, "metal_n": int(len(metal)),
                               "other_correct": other_right, "other_n": int(len(other)),
                               "balanced_accuracy": round(0.5 * (metal_right / len(metal) + other_right / len(other)), 3)},
    }
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    sites.drop(columns="spectrum").to_csv(OUT / "sites.csv", index=False)

    fig, ax = plt.subplots(figsize=(6.4, 3.2))
    for s in metal.spectrum:
        ax.plot(wl, s, color="#2a78d6", lw=0.5, alpha=0.35)
    for s in other.spectrum:
        ax.plot(wl, s, color="#eb6834", lw=0.5, alpha=0.35)
    ax.plot(wl, m_mean, color="#2a78d6", lw=2, label=f"Metal roof sites (n={len(metal)}), judged by eye")
    ax.plot(wl, o_mean, color="#eb6834", lw=2, label=f"Other roof sites (n={len(other)})")
    if "Pale roof" in lib.columns:
        ax.plot(wl, lib["Pale roof"].to_numpy(), color="#1f2328", lw=1.2, ls="--", label="Library: pale roof")
    ax.set_xlabel("Wavelength (nm)"), ax.set_ylabel("Reflectance")
    ax.set_title(f"EnMAP: metal vs other roofs, angle {summary['angle_metal_vs_other_roof_deg']}°", loc="left", fontsize=9.5)
    ax.legend(fontsize=7, frameon=False)
    fig.savefig(OUT / "spectra.png", dpi=200, bbox_inches="tight")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
