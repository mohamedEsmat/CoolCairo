"""Public open space per block (app v1.5), for an SDG 11.7.1-style indicator before and after a plan.

SDG 11.7.1 (UN-Habitat) asks for the share of a city's built-up area that is open space for
public use, and how many residents live within 400 m walking of one. This is the open-space part
only (streets are not counted): OpenStreetMap areas tagged as public open space,
  leisure = park, garden, playground, recreation_ground, common, dog_park, nature_reserve,
            pitch (only with access = yes / public)
  landuse = recreation_ground, village_green
  place = square;  highway = pedestrian (areas)
skipping anything with access = private / no / customers, and pieces under MIN_AREA_M2.
Polygons are clipped to each 90 m block (area in m2); for access, the straight-line distance from
each block centre to the nearest open space (0 inside one), searched 500 m past the grid so a park
just outside still counts. Straight line is shorter than walking: the app says so.
Small strips are everywhere in OSM (most blocks are within 400 m of one), so the app's access
figure is WHO Europe's proposed indicator instead: residents within 300 m (straight line) of an
open space of at least 1 ha (touching pieces merged; Annerstedt van den Bosch et al. 2016).

Additive: new arrays in export/district.json (and the Unity copy); every existing key and value is
unchanged (checked before writing). Run from analysis/:
    .venv/Scripts/python make_open_space.py
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import geopandas as gpd
import numpy as np
import osmnx as ox
from shapely.geometry import Point, box
from shapely.ops import unary_union

from coolcairo.config import EXPORT_DIR, load_config

ROOT = Path(__file__).resolve().parent
UNITY_COPY = ROOT.parent / "unity" / "Assets" / "CoolCairo" / "Data" / "district.json"
MARGIN_M = 500.0
MIN_AREA_M2 = 100.0
ACCESS_M = 400.0
LARGE_M2 = 10000.0
LARGE_ACCESS_M = 300.0
TAGS = {
    "leisure": ["park", "garden", "playground", "recreation_ground", "common", "dog_park", "nature_reserve", "pitch"],
    "landuse": ["recreation_ground", "village_green"],
    "place": ["square"],
    "highway": ["pedestrian"],
}
PRIVATE = {"private", "no", "customers", "permissive_no"}


def col(df: gpd.GeoDataFrame, name: str) -> gpd.pd.Series:
    return df[name] if name in df.columns else gpd.pd.Series([None] * len(df), index=df.index)


def main() -> int:
    cfg = load_config()
    path = EXPORT_DIR / "district.json"
    text = path.read_text(encoding="utf-8")
    district = json.loads(text)
    if json.dumps(district, separators=(",", ":")) != text:
        print("district.json does not round-trip byte for byte; refusing to rewrite it.")
        return 1
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    x0, y0 = district["originX"], district["originY"]
    crs = district["crs"]
    grid = box(x0, y0, x0 + cols * size, y0 + rows * size)
    search = gpd.GeoSeries([grid.buffer(MARGIN_M)], crs=crs).to_crs(4326).iloc[0]

    ox.settings.use_cache = True
    ox.settings.cache_folder = str(ROOT / "cache")
    raw = ox.features_from_polygon(search, TAGS)
    raw = raw[raw.geometry.type.isin(["Polygon", "MultiPolygon"])].copy()
    access = col(raw, "access").fillna("").str.lower()
    leisure = col(raw, "leisure").fillna("")
    highway = col(raw, "highway").fillna("")
    area_flag = col(raw, "area").fillna("")
    keep = ~access.isin(PRIVATE)
    keep &= ~((leisure == "pitch") & ~access.isin({"yes", "public"}))
    keep &= ~((highway == "pedestrian") & (area_flag != "yes") & (leisure == ""))
    ops = raw[keep].to_crs(crs)
    ops = ops[ops.geometry.area >= MIN_AREA_M2]
    print(f"OSM features: {len(raw)} polygons, {len(ops)} public open spaces after filters")
    for tag in ("leisure", "landuse", "place", "highway"):
        if tag in ops.columns:
            counts = ops[tag].dropna().value_counts()
            if len(counts):
                print(f"  {tag}: {counts.to_dict()}")
    merged = unary_union(list(ops.geometry)) if len(ops) else None
    parts = list(getattr(merged, "geoms", [merged])) if merged is not None else []
    large = [p for p in parts if p.area >= LARGE_M2]
    large_union = unary_union(large) if large else None
    print(f"merged pieces {len(parts)}, of 1 ha or more {len(large)} ({sum(p.area for p in large):,.0f} m2)")

    n = rows * cols
    area = np.zeros(n)
    dist = np.full(n, 99999.0)
    dist_large = np.full(n, 99999.0)
    for r in range(rows):
        for c in range(cols):
            i = r * cols + c
            cell = box(x0 + c * size, y0 + r * size, x0 + (c + 1) * size, y0 + (r + 1) * size)
            if merged is not None:
                area[i] = merged.intersection(cell).area
                dist[i] = merged.distance(Point(x0 + (c + 0.5) * size, y0 + (r + 0.5) * size))
            if large_union is not None:
                dist_large[i] = large_union.distance(Point(x0 + (c + 0.5) * size, y0 + (r + 0.5) * size))
    valid = np.array(district["blocks"]["valid"]) == 1
    pop = np.maximum(0.0, np.array(district["blocks"]["population"], dtype=float))
    land = valid.sum() * size * size
    share = area[valid].sum() / land
    within = pop[valid & (dist <= ACCESS_M)].sum() / max(pop[valid].sum(), 1.0)
    within_large = pop[valid & (dist_large <= LARGE_ACCESS_M)].sum() / max(pop[valid].sum(), 1.0)
    print(f"residents within {LARGE_ACCESS_M:.0f} m of 1 ha or more: {within_large:.1%}")
    print(f"open space {area[valid].sum():,.0f} m2 = {share:.2%} of {land:,.0f} m2 valid land; "
          f"{(area > 0).sum()} blocks touch one; residents within {ACCESS_M:.0f} m (straight line) {within:.1%}")
    print(f"distance block centre -> open space: median {np.median(dist[valid]):.0f} m, max {dist[valid].max():.0f} m")
    stamp = ""
    for f in sorted((ROOT / "cache").glob("*.json"), key=lambda p: p.stat().st_mtime, reverse=True)[:1]:
        stamp = json.loads(f.read_text(encoding="utf-8")).get("osm3s", {}).get("timestamp_osm_base", "")

    blocks = district["blocks"]
    for key in ("openSpaceM2", "openSpaceDistM", "openSpaceLargeDistM"):
        blocks.pop(key, None)
    blocks["openSpaceM2"] = [round(float(v), 1) for v in area]
    blocks["openSpaceDistM"] = [round(float(min(v, 99999.0)), 1) for v in dist]
    blocks["openSpaceLargeDistM"] = [round(float(min(v, 99999.0)), 1) for v in dist_large]
    district["openSpace"] = {
        "available": 1,
        "areaM2": round(float(area[valid].sum()), 1),
        "share": round(float(share), 5),
        "residentsWithin": round(float(within), 4),
        "accessM": ACCESS_M,
        "largeM2": LARGE_M2,
        "largeAccessM": LARGE_ACCESS_M,
        "largePieces": int(len(large)),
        "residentsWithinLarge": round(float(within_large), 4),
        "polygons": int(len(ops)),
        "minAreaM2": MIN_AREA_M2,
        "osmTimestamp": stamp,
        "source": "OpenStreetMap public open space (parks, gardens, playgrounds, squares, pedestrian areas), "
                  "ODbL; streets not counted",
    }
    out = json.dumps(district, separators=(",", ":"))
    before, after = json.loads(text), json.loads(out)
    for k, v in before.items():
        if k == "blocks":
            assert all(after["blocks"][bk] == bv for bk, bv in v.items()), "a block array changed"
        elif k != "openSpace":
            assert after[k] == v, f"{k} changed"
    path.write_text(out, encoding="utf-8")
    UNITY_COPY.write_text(out, encoding="utf-8")
    print(f"wrote {path} and {UNITY_COPY}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
