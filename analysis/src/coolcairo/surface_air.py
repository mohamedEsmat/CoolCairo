"""Surface vs air temperature over a summer day, for the app's "Surface vs air" chart (master list 5.5).

The app's numbers are land SURFACE temperature from Landsat at one moment (~10:30). People feel AIR
temperature, which peaks later and is much cooler than sunlit surfaces. This puts the two side by
side for an average summer day (June-August of the study years):

* air: hourly 2 m air temperature measured at Cairo International Airport (NOAA ISD, as in
  coolcairo.air), the mean for each hour of the day;
* ground: hourly top-soil (0-7 cm) temperature from ERA5-Land (Copernicus, ~9 km grid cell over
  the district), a model estimate of how the ground heats and cools through the day; it is soil in
  a 9 km cell, not a city roof, so it shows the shape of the day, not the district's surface value;
* surface: Landsat land surface temperature of the display district at the satellite's morning
  overpass, one value per clear summer scene (from results/air_temperature_check.csv).

ERA5-Land is read through the Open-Meteo historical-weather API (no key; data: Copernicus Climate
Change Service, ERA5-Land, Munoz Sabater 2019, CC BY 4.0) and cached in the git-ignored data folder.
Hours are Egypt standard time (UTC+2), which keeps the overpass at ~10:30 as everywhere else.
"""

from __future__ import annotations

import json
import urllib.request
from pathlib import Path

import numpy as np
import pandas as pd

from coolcairo.air import station_hourly
from coolcairo.config import DATA_DIR, REPO_ROOT, Config

OPEN_METEO = ("https://archive-api.open-meteo.com/v1/archive?latitude={lat:.4f}&longitude={lon:.4f}"
              "&start_date={start}&end_date={end}&hourly=temperature_2m,soil_temperature_0_to_7cm"
              "&models=era5_land&timezone=GMT")
UTC_OFFSET_H = 2   # Egypt standard time; the 10:30 overpass in every other text uses it
SUMMER = (6, 7, 8)


def era5_land_hourly(lat: float, lon: float, years: list[int], cache: Path = DATA_DIR / "air") -> pd.DataFrame:
    """Hourly ERA5-Land 2 m air and 0-7 cm soil temperature (UTC) for June-August of each year."""
    cache.mkdir(parents=True, exist_ok=True)
    frames = []
    for y in years:
        path = cache / f"era5_land_{lat:.3f}_{lon:.3f}_{y}.json"
        if not path.exists():
            url = OPEN_METEO.format(lat=lat, lon=lon, start=f"{y}-06-01", end=f"{y}-08-31")
            req = urllib.request.Request(url, headers={"User-Agent": "CoolCairo-analysis"})
            with urllib.request.urlopen(req, timeout=120) as r:
                path.write_bytes(r.read())
        h = json.loads(path.read_text(encoding="utf-8"))["hourly"]
        frames.append(pd.DataFrame({"time": pd.to_datetime(h["time"]), "air_c": h["temperature_2m"],
                                    "ground_c": h["soil_temperature_0_to_7cm"]}))
    return pd.concat(frames, ignore_index=True).dropna()


def _by_hour(df: pd.DataFrame, col: str) -> list[float]:
    local = df.time + pd.Timedelta(hours=UTC_OFFSET_H)
    sub = df[local.dt.month.isin(SUMMER)]
    means = sub.groupby((local[sub.index]).dt.hour)[col].mean().reindex(range(24))
    return [round(float(v), 2) for v in means.to_numpy()]


def surface_air(cfg: Config) -> dict:
    """Mean summer day: hourly air (station), ground (ERA5-Land), and Landsat surface at overpass."""
    c = cfg["air_check"]
    years = cfg["dates"]["years"]
    lon0, lat0, lon1, lat1 = cfg["display_aoi"]["bbox_wgs84"]
    lat, lon = (lat0 + lat1) / 2, (lon0 + lon1) / 2

    station = station_hourly(c["station"]["id"], years)
    station = station[station.time.dt.year.isin(years)]
    era = era5_land_hourly(lat, lon, years)
    scenes = pd.read_csv(REPO_ROOT / "results" / "air_temperature_check.csv", parse_dates=["overpass_utc"])
    scenes = scenes[scenes.gap_min <= c["max_gap_min"]]
    local = scenes.overpass_utc + pd.Timedelta(hours=UTC_OFFSET_H)
    hour = float((local.dt.hour + local.dt.minute / 60).mean())
    lst = scenes.lst_district_c

    air = _by_hour(station.rename(columns={"air_c": "v"}), "v")
    ground = _by_hour(era, "ground_c")
    era_air = _by_hour(era, "air_c")
    peak = int(np.nanargmax(air))
    at = int(round(hour))
    return {
        "hours": list(range(24)), "utcOffsetH": UTC_OFFSET_H,
        "airStation": air, "groundEra5": ground, "airEra5": era_air,
        "overpassHour": round(hour, 2),
        "surfaceMeanC": round(float(lst.mean()), 2),
        "surfaceLoC": round(float(lst.quantile(0.1)), 2), "surfaceHiC": round(float(lst.quantile(0.9)), 2),
        "airAtOverpassC": round(float(scenes.air_c.mean()), 2),
        "airPeakC": round(float(air[peak]), 2), "airPeakHour": peak,
        "groundAtOverpassC": round(float(ground[at]), 2),
        "nScenes": int(len(scenes)), "years": [int(y) for y in years],
        "station": c["station"]["name"],
        "era5Cell": [round(lat, 3), round(lon, 3)],
        "sources": "Air: NOAA ISD, Cairo International Airport. Ground: ERA5-Land top soil 0-7 cm "
                   "(Copernicus C3S, via Open-Meteo). Surface: Landsat 8/9 Collection 2 surface temperature.",
    }
