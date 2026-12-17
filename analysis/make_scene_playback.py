"""Scene playback (app v1.12): every clear summer Landsat scene per display block, in date order.

The heat map is the median of the clear summer scenes 2023-2025; make_hot_days.py keeps their
percentiles. This keeps the scenes themselves (the same cache, the same >= 80 % coverage rule),
so the app can play the summers scene by scene. Each scene is ~10:30 local time; a block that
was cloudy in a scene is -999 there.

Additive (coolcairo.addons): only `scenePlayback` is added. Run from analysis/:
    uv run python make_scene_playback.py
"""

from __future__ import annotations

import sys

import numpy as np

from coolcairo import addons
from make_hot_days import CACHE


def main() -> int:
    district, text = addons.load()
    if not CACHE.exists():
        print("No per-scene cache: run make_hot_days.py first.")
        return 1
    z = np.load(CACHE)
    rows, cols = district["rows"], district["cols"]
    flat = z["lst"].reshape(len(z["time"]), rows * cols)
    valid = np.array(district["blocks"]["valid"]) == 1
    keep = np.isfinite(flat[:, valid]).mean(axis=1) >= 0.8
    flat, times = flat[keep], z["time"][keep].astype("datetime64[D]")
    order = np.argsort(times)
    flat, times = flat[order], times[order]
    dates = [str(t) for t in times]
    assert dates == sorted(district["hotDays"]["dates"]), "scenes differ from make_hot_days.py"
    flat[:, ~valid] = np.nan
    with np.errstate(invalid="ignore"):
        med = [float(np.nanmedian(s[valid])) for s in flat]
    print(f"{len(dates)} scenes {dates[0]} .. {dates[-1]}; district median "
          f"{min(med):.1f} .. {max(med):.1f} C")
    addons.write(district, text, top={"scenePlayback": {
        "available": 1,
        "scenes": len(dates),
        "dates": dates,
        "lstC": addons.rounded(flat, 1),   # scene-major: scene k is lstC[k*blocks : (k+1)*blocks]
        "districtMedianC": addons.rounded(med, 2),
        "method": ("Each clear Landsat 8/9 summer scene (Jun-Aug 2023-2025, about 10:30 local, USGS C2 L2 "
                   "surface temperature, QA-masked) averaged per 90 m block; scenes seeing at least 80% of "
                   "the district. Cloudy blocks are left out of that scene. Surface, not air, temperature."),
    }})
    return 0


if __name__ == "__main__":
    sys.exit(main())
