"""Shade by hour (app v1.12): the share of each display block in building shadow, hour by hour.

Heat model v3 already uses the share in shadow at the Landsat overpass (~10:30). This repeats the
same shadow cast (library.shadow_mask on the Open Buildings 2.5D height grid, 4 m) for every hour
from 06:00 to 18:00 local time on a mid-summer day (15 July), so the app can show where the
street-level shade is at each hour, and turn its own sun to match.

The sun is computed with NOAA's solar-position equations (accurate to well under 1 degree here).
Shadows come from buildings only: trees and awnings are not in the height data.

Additive (coolcairo.addons): only `shadeByHour` is added. Run from analysis/:
    uv run python make_shade_by_hour.py
"""

from __future__ import annotations

import json
import math
import sys
from datetime import datetime, timedelta, timezone

import numpy as np
from pyproj import Transformer

from coolcairo import addons
from coolcairo import heat_model_v3 as v3
from coolcairo.config import DATA_DIR, load_config
from coolcairo.pipeline import load_open_buildings_heights

DAY = (2025, 7, 15)
HOURS = list(range(6, 19))
UTC_OFFSET = 3   # Egypt summer time (EEST) since 2023


def sun_position(lat: float, lon: float, when_utc: datetime) -> tuple[float, float]:
    """Sun elevation and azimuth (degrees, azimuth clockwise from north), NOAA equations."""
    jd = when_utc.timestamp() / 86400.0 + 2440587.5
    t = (jd - 2451545.0) / 36525.0
    l0 = (280.46646 + t * (36000.76983 + 0.0003032 * t)) % 360
    m = 357.52911 + t * (35999.05029 - 0.0001537 * t)
    e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t)
    mr = math.radians(m)
    c = (math.sin(mr) * (1.914602 - t * (0.004817 + 0.000014 * t)) + math.sin(2 * mr) * (0.019993 - 0.000101 * t)
         + math.sin(3 * mr) * 0.000289)
    true_long = l0 + c
    omega = 125.04 - 1934.136 * t
    app_long = true_long - 0.00569 - 0.00478 * math.sin(math.radians(omega))
    eps0 = 23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60) / 60
    eps = eps0 + 0.00256 * math.cos(math.radians(omega))
    decl = math.degrees(math.asin(math.sin(math.radians(eps)) * math.sin(math.radians(app_long))))
    y = math.tan(math.radians(eps / 2)) ** 2
    l0r = math.radians(l0)
    eq_time = 4 * math.degrees(y * math.sin(2 * l0r) - 2 * e * math.sin(mr) + 4 * e * y * math.sin(mr) * math.cos(2 * l0r)
                               - 0.5 * y * y * math.sin(4 * l0r) - 1.25 * e * e * math.sin(2 * mr))
    minutes = when_utc.hour * 60 + when_utc.minute + when_utc.second / 60
    tst = (minutes + eq_time + 4 * lon) % 1440
    ha = tst / 4 - 180
    latr, declr, har = math.radians(lat), math.radians(decl), math.radians(ha)
    cos_zen = math.sin(latr) * math.sin(declr) + math.cos(latr) * math.cos(declr) * math.cos(har)
    zen = math.degrees(math.acos(max(-1.0, min(1.0, cos_zen))))
    az = math.degrees(math.atan2(math.sin(har), math.cos(har) * math.sin(latr) - math.tan(declr) * math.cos(latr)))
    return 90.0 - zen, (az + 180.0) % 360


def main() -> int:
    cfg = load_config()
    district, text = addons.load()
    x, y = addons.block_centres(district)
    lon, lat = Transformer.from_crs(district["crs"], "EPSG:4326", always_xy=True).transform(x.mean(), y.mean())
    heights = load_open_buildings_heights(cfg)
    size = district["blockSize"]

    # Check against the shadow share heat model v3 uses at the Landsat sun.
    sun = json.loads((DATA_DIR / "landsat_sun.json").read_text())
    at_pass = v3.shadow_share(heights, sun["sun_elevation_deg"], sun["sun_azimuth_deg"], x, y, size)

    hours, elev, azim, shares = [], [], [], []
    for h in HOURS:
        when = datetime(*DAY, h, 0, tzinfo=timezone.utc) - timedelta(hours=UTC_OFFSET)
        e, a = sun_position(lat, lon, when)
        if e < 3:
            continue
        s = v3.shadow_share(heights, e, a, x, y, size)
        hours.append(h), elev.append(round(e, 2)), azim.append(round(a, 2)), shares.append(s)
        print(f"{h:02d}:00  sun {e:5.1f} deg at {a:5.1f}  district shade {s.mean():.1%}")
    shares = np.array(shares)
    # Landsat passes at ~10:30 standard time, 11:30 summer time: between the 11:00 and 12:00 casts.
    k = hours.index(11)
    between = 0.5 * (shares[k] + shares[k + 1])
    print(f"Landsat-sun shade {at_pass.mean():.1%} vs mean of 11:00/12:00 {between.mean():.1%}")
    addons.write(district, text, top={"shadeByHour": {
        "available": 1,
        "date": f"{DAY[0]}-{DAY[1]:02d}-{DAY[2]:02d}",
        "utcOffset": UTC_OFFSET,
        "hours": hours,
        "sunElevation": elev,
        "sunAzimuth": azim,
        "share": addons.rounded(shares, 3),   # hour-major: hour k is share[k*blocks : (k+1)*blocks]
        "atLandsatPass": addons.rounded(at_pass, 3),
        "method": ("Share of each 90 m block in building shadow, cast from the Google Open Buildings 2.5D "
                   "height grid (4 m) with the sun of 15 July at each full hour (NOAA solar position). "
                   "Buildings only: trees and awnings are not in the height data."),
    }})
    return 0


if __name__ == "__main__":
    sys.exit(main())
