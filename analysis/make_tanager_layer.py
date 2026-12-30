"""Tanager materials layer: what Planet's Tanager satellite says each 90 m block is made of.

One Tanager scene (30 Nov 2025, 426 bands, 30 m), corrected for the atmosphere by us (ISOFIT),
moved onto Sentinel-2 and unmixed (FCLS) with the same eye-checked spectral library as the
EnMAP materials. The app shows it for comparison only: plans, heat model and every number stay
on EnMAP, because this map scored lower on both of our checks (SCORES).

The imagery is licensed by Planet and is not in this repository. This script takes the two
30 m maps made from it privately (npz: frac, names, x, y) and exports block averages only.
Position check: the same averaging applied to our EnMAP map must give the EnMAP shares that are
already in the district file.

Additive (coolcairo.addons): `tanagerMaterials` and the block arrays tanagerSand, tanagerPaleRoof,
tanagerDustyRoof, tanagerAsphalt, tanagerVegetation, tanagerShade. Run from analysis/:
    uv run python make_tanager_layer.py <tanager map.npz> <enmap map.npz>
"""

from __future__ import annotations

import sys

import numpy as np

from coolcairo import addons
from coolcairo import library as lib

COLUMNS = {lib.SAND: "Sand", lib.PALE_ROOF: "PaleRoof", lib.DUSTY_ROOF: "DustyRoof",
           lib.ASPHALT: "Asphalt", lib.VEGETATION: "Vegetation", "Shade": "Shade"}

# Both maps scored on the same points and pixels, 30 Dec 2026. EnMAP is the map in the app.
SCORES = {"libraryPixels": 44, "blindPoints": 143, "blindMatch": 0.224, "blindMatchEnmap": 0.364,
          "blindEither": 0.350, "blindEitherEnmap": 0.524, "roofPixels": 1135, "roofFound": 0.49, "roofFoundEnmap": 0.82}


def block_shares(path: str, district: dict) -> dict[str, np.ndarray]:
    """Mean share per block, row-major from the south-west corner; NaN unless all 9 pixels are seen."""
    z = np.load(path)
    x, y, names = z["x"], z["y"], [str(n) for n in z["names"]]
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    f = int(round(size / 30))
    c0 = int(np.flatnonzero(np.abs(x - district["originX"] - 15) < 1)[0])
    r1 = int(np.flatnonzero(np.abs(y - district["originY"] - 15) < 1)[0]) + 1  # southernmost row, north-up
    out = {}
    for name, column in COLUMNS.items():
        part = z["frac"][names.index(name), r1 - rows * f:r1, c0:c0 + cols * f].astype(float)
        assert part.shape == (rows * f, cols * f), part.shape
        out[column] = part.reshape(rows, f, cols, f).mean(axis=(1, 3))[::-1].ravel()
    return out


def main() -> int:
    if len(sys.argv) != 3:
        print(__doc__)
        return 1
    district, text = addons.load()
    b = district["blocks"]
    valid = np.array(b["valid"]) == 1
    ours, enmap = block_shares(sys.argv[1], district), block_shares(sys.argv[2], district)
    for k, v in enmap.items():
        off = np.abs(v - np.array(b["enmap" + k]))[valid]
        print(f"position check, EnMAP {k}: largest difference {np.nanmax(off):.4f}")
        assert np.nanmax(off) < 0.001, "the block grid does not match the app's EnMAP shares"
    seen = valid & np.isfinite(np.stack(list(ours.values()))).all(0)
    total = np.sum(list(ours.values()), axis=0)
    assert np.allclose(total[seen], 1, atol=0.02), "shares do not sum to 1"
    r = {k: float(np.corrcoef(ours[k][seen], enmap[k][seen])[0, 1]) for k in ours}
    print(f"blocks seen {seen.sum()} of {valid.sum()}")
    for k in ours:
        print(f"{k:11s} Tanager {ours[k][seen].mean():.3f}  EnMAP {enmap[k][seen].mean():.3f}  r {r[k]:.2f}")
    addons.write(district, text,
                 top={"tanagerMaterials": {
                     "available": 1, "acquired": "2025-11-30", "bands": 426, "tiltDeg": 21, **SCORES,
                     "blocksSeen": int(seen.sum()), "vegetationR": round(r["Vegetation"], 3),
                     "roofShare": round(float((ours["PaleRoof"] + ours["DustyRoof"])[seen].mean()), 4),
                     "roofShareEnmap": round(float((enmap["PaleRoof"] + enmap["DustyRoof"])[seen].mean()), 4),
                     "source": "Contains Tanager data © 2025 Planet Labs PBC",
                     "method": ("One Planet Tanager radiance scene, atmospheric correction with ISOFIT, moved onto "
                                "Sentinel-2, unmixed (FCLS) with the same spectral library as the EnMAP materials; "
                                "30 m shares averaged to 90 m blocks. Shown for comparison; not used by the heat model.")}},
                 blocks={"tanager" + k: addons.rounded(np.where(seen, v, np.nan), 3) for k, v in ours.items()})
    return 0


if __name__ == "__main__":
    sys.exit(main())
