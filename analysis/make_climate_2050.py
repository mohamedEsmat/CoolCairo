"""Hot summers around 2045 (app v1.12): how much hotter the district's summers get, from CMIP6.

Daily maximum air temperature at the district from the CMIP6 HighResMIP models served by the
Open-Meteo climate API (free, no key, CC BY 4.0; ~10-50 km models, future runs SSP5-8.5-like
"highres-future" to 2050). Only the district's centre coordinates are sent.

Per model, compared with its own 1995-2014 summers (June-August), so each model's bias cancels:
  * the change in mean summer daily maximum (deltaC), 2036-2050 vs 1995-2014;
  * days per summer above that model's own 1995-2014 summer 90th percentile ("as hot as today's
    hottest 10 % of days"; about 9 per summer by definition in the baseline).
The app's 2045 view shifts every block's surface temperature by the models' median deltaC. That
assumes the surface warms like the air above it (a simplification, stated in the app).

Additive (coolcairo.addons): only `climate2050` is added. Run from analysis/:
    uv run python make_climate_2050.py
"""

from __future__ import annotations

import sys

import numpy as np
import pandas as pd
import requests
from pyproj import Transformer

from coolcairo import addons

URL = "https://climate-api.open-meteo.com/v1/climate"
MODELS = ["CMCC_CM2_VHR4", "FGOALS_f3_H", "HiRAM_SIT_HR", "MRI_AGCM3_2_S", "EC_Earth3P_HR",
          "MPI_ESM1_2_XR", "NICAM16_8S"]
BASE = (1995, 2014)
FUTURE = (2036, 2050)


def main() -> int:
    district, text = addons.load()
    x, y = addons.block_centres(district)
    lon, lat = Transformer.from_crs(district["crs"], "EPSG:4326", always_xy=True).transform(x.mean(), y.mean())
    r = requests.get(URL, params={"latitude": round(lat, 3), "longitude": round(lon, 3),
                                  "start_date": f"{BASE[0]}-01-01", "end_date": f"{FUTURE[1]}-12-31",
                                  "models": ",".join(MODELS), "daily": "temperature_2m_max"}, timeout=300)
    r.raise_for_status()
    daily = r.json()["daily"]
    t = pd.to_datetime(daily["time"])
    summer = t.month.isin([6, 7, 8])
    rows = []
    for m in MODELS:
        key = f"temperature_2m_max_{m}"
        if key not in daily:
            print(f"{m}: missing")
            continue
        v = pd.Series(daily[key], index=t, dtype=float)[summer].dropna()
        base = v[(v.index.year >= BASE[0]) & (v.index.year <= BASE[1])]
        fut = v[(v.index.year >= FUTURE[0]) & (v.index.year <= FUTURE[1])]
        if len(base) < 1000 or len(fut) < 800:
            print(f"{m}: too few days ({len(base)}, {len(fut)})")
            continue
        p90 = float(np.percentile(base, 90))
        per_summer = lambda s: float((s > p90).groupby(s.index.year).sum().mean())
        rows.append({"model": m, "baseC": float(base.mean()), "futureC": float(fut.mean()),
                     "deltaC": float(fut.mean() - base.mean()), "p90C": p90,
                     "hotDaysBase": per_summer(base), "hotDaysFuture": per_summer(fut)})
        print(f"{m:15s} base {base.mean():5.1f}  future {fut.mean():5.1f}  delta {fut.mean() - base.mean():+.2f} C  "
              f"hot days {rows[-1]['hotDaysBase']:4.1f} -> {rows[-1]['hotDaysFuture']:4.1f}")
    df = pd.DataFrame(rows)
    delta = float(df.deltaC.median())
    print(f"{len(df)} models: median delta {delta:+.2f} C (range {df.deltaC.min():+.2f} to {df.deltaC.max():+.2f}); "
          f"hot days {df.hotDaysBase.median():.1f} -> {df.hotDaysFuture.median():.1f} per summer")
    addons.write(district, text, top={"climate2050": {
        "available": 1,
        "baseYears": list(BASE), "futureYears": list(FUTURE),
        "deltaC": round(delta, 2), "deltaMinC": round(float(df.deltaC.min()), 2), "deltaMaxC": round(float(df.deltaC.max()), 2),
        "hotDaysBase": round(float(df.hotDaysBase.median()), 1), "hotDaysFuture": round(float(df.hotDaysFuture.median()), 1),
        "models": df.model.tolist(), "modelDeltaC": [round(v, 2) for v in df.deltaC],
        "modelHotDaysFuture": [round(v, 1) for v in df.hotDaysFuture],
        "latitude": round(lat, 3), "longitude": round(lon, 3),
        "source": "CMIP6 HighResMIP via the Open-Meteo climate API (CC BY 4.0)",
        "method": ("Summer (Jun-Aug) daily maximum air temperature at the district, each model's 2036-2050 against "
                   "its own 1995-2014. Hot days: above that model's 1995-2014 summer 90th percentile. The app adds "
                   "the models' median change to every block's surface temperature, assuming the surface warms "
                   "like the air (a simplification)."),
    }})
    return 0


if __name__ == "__main__":
    sys.exit(main())
