"""analyze_city.py: the place's district box, UTM zone and config (no pipeline run)."""
import math

import yaml

import analyze_city as ac
from make_city_configs import city_config


def test_district_box_is_2_2_km():
    lon0, lat0, lon1, lat1 = ac.bbox(21.4858, 39.1925, ac.DISPLAY_HALF_KM)
    ns = (lat1 - lat0) * 111.32
    ew = (lon1 - lon0) * 111.32 * math.cos(math.radians(21.4858))
    assert abs(ns - 2.2) < 0.01 and abs(ew - 2.2) < 0.01


def test_utm_zone_matches_the_existing_cities():
    assert ac.utm_epsg(30.06, 31.34) == 32636   # Cairo (aoi.yaml)
    assert ac.utm_epsg(33.58, -7.56) == 32629   # Casablanca
    assert ac.utm_epsg(25.25, 55.31) == 32640   # Dubai
    assert ac.utm_epsg(-33.9, 18.4) == 32734    # Cape Town: southern hemisphere


def test_config_has_the_place_and_cairo_settings():
    cfg = yaml.safe_load(city_config("Jeddah", "Jeddah", 32637, "SAU", [39.18, 21.48, 39.20, 21.50],
                                     [39.13, 21.43, 39.25, 21.54], None, made_by="analyze_city.py"))
    assert cfg["crs"] == "EPSG:32637"
    assert cfg["display_aoi"]["bbox_wgs84"] == [39.18, 21.48, 39.20, 21.50]
    assert cfg["display_aoi"]["city"] == "Jeddah"
    assert cfg["enmap"] is False and cfg["open_buildings"] is False
    assert "/SAU/" in cfg["worldpop"]["url"] and "sau_pop_2024" in cfg["worldpop"]["url"]
    assert cfg["block_size"] == 90 and cfg["max_cloud_cover"] == 10
