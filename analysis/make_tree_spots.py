"""Where street trees can go (app v1.5): spots along the kerbs of OpenStreetMap streets.

For every street of the OSM drive network (motorways and their links skipped) both kerbs are
followed at half the carriageway width (by road class, or from `lanes`) plus 1.5 m into the
pavement, and a spot is placed every SPACING_M. A spot is dropped when it is
  - within CROSSING_M of a street crossing (an OSM node joining 3 or more streets),
  - on a carriageway (inside any street's half width + 0.5 m),
  - inside or within BUILDING_CLEAR_M of a building footprint (the footprints the app draws),
  - within MIN_GAP_M of a spot already kept (kerbs of close parallel streets).
Spots are stored per 90 m block in district coordinates (metres east / north of the grid's
south-west corner), for the app's tree layer and the "room for N street trees" figures.
Sidewalk width, underground services and existing trees are not in OSM here: a spot is a place
a tree could go, to be checked on site.

Additive: new arrays in export/district.json (and the Unity copy); every existing key and value
is unchanged (checked before writing). Run from analysis/:
    .venv/Scripts/python make_tree_spots.py
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import geopandas as gpd
import numpy as np
import osmnx as ox
from shapely.geometry import LineString, MultiLineString, Point, Polygon, box
from shapely.strtree import STRtree

from coolcairo.config import EXPORT_DIR

ROOT = Path(__file__).resolve().parent
UNITY_COPY = ROOT.parent / "unity" / "Assets" / "CoolCairo" / "Data" / "district.json"
SPACING_M = 8.0
KERB_INSET_M = 1.5
CROSSING_M = 12.0
BUILDING_CLEAR_M = 1.5
MIN_GAP_M = 6.0
LANE_M = 3.25
HALF_WIDTH_M = {"trunk": 12.0, "primary": 9.0, "secondary": 7.0, "tertiary": 6.0, "residential": 4.5,
                "unclassified": 4.5, "living_street": 3.0, "service": 3.0, "road": 4.5}
SKIP = {"motorway", "motorway_link", "trunk_link", "primary_link", "secondary_link", "tertiary_link"}


def first(v):
    return v[0] if isinstance(v, list) else v


def half_width(row) -> float | None:
    hw = first(row.get("highway"))
    if hw in SKIP or hw not in HALF_WIDTH_M:
        return None
    lanes = first(row.get("lanes"))
    try:
        n = float(str(lanes).split(";")[0])
        if 1 <= n <= 10:
            return max(3.0, n * LANE_M / 2)
    except (TypeError, ValueError):
        pass
    return HALF_WIDTH_M[hw]


def lines(g):
    if isinstance(g, LineString):
        return [g]
    if isinstance(g, MultiLineString):
        return list(g.geoms)
    return []


def main() -> int:
    path = EXPORT_DIR / "district.json"
    text = path.read_text(encoding="utf-8")
    district = json.loads(text)
    if json.dumps(district, separators=(",", ":")) != text:
        print("district.json does not round-trip byte for byte; refusing to rewrite it.")
        return 1
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    x0, y0, crs = district["originX"], district["originY"], district["crs"]
    grid = box(x0, y0, x0 + cols * size, y0 + rows * size)
    search = gpd.GeoSeries([grid.buffer(60.0)], crs=crs).to_crs(4326).iloc[0]

    ox.settings.use_cache = True
    ox.settings.cache_folder = str(ROOT / "cache")
    g = ox.graph_from_polygon(search, network_type="drive", simplify=True, truncate_by_edge=True)
    g = ox.project_graph(g, to_crs=crs)
    gu = ox.convert.to_undirected(g)
    nodes, edges = ox.graph_to_gdfs(gu)
    degree = dict(gu.degree())
    crossings = [Point(r.geometry.x, r.geometry.y) for i, r in nodes.iterrows() if degree.get(i, 0) >= 3]
    print(f"OSM drive network: {len(edges)} street pieces, {len(crossings)} crossings")

    carriage, kerbs = [], []
    lengths = {}
    for _, row in edges.iterrows():
        hw = half_width(row)
        if hw is None:
            continue
        geom = row.geometry
        carriage.append(geom.buffer(hw + 0.5, cap_style="flat"))
        lengths[first(row.get("highway"))] = lengths.get(first(row.get("highway")), 0.0) + geom.length
        for side in (1, -1):
            for part in lines(geom.offset_curve(side * (hw + KERB_INSET_M))):
                kerbs.append(part)
    print("street length by class (km): " + ", ".join(f"{k} {v / 1000:.1f}" for k, v in sorted(lengths.items(), key=lambda t: -t[1])))

    # Building footprints as the app draws them (district coordinates: metres from the SW corner).
    b = district["buildings"]
    xz = b["xz"]
    footprints = []
    for k in range(b["count"]):
        s, n = b["vertexStart"][k], b["vertexCount"][k]
        pts = [(x0 + xz[2 * (s + j)], y0 + xz[2 * (s + j) + 1]) for j in range(n)]
        if len(pts) >= 3:
            poly = Polygon(pts)
            if not poly.is_valid:
                poly = poly.buffer(0)
            footprints.append(poly.buffer(BUILDING_CLEAR_M))
    print(f"building footprints: {len(footprints)}")

    trees = {name: STRtree(geoms) for name, geoms in
             (("crossing", crossings), ("carriage", carriage), ("building", footprints))}
    geoms = {"crossing": crossings, "carriage": carriage, "building": footprints}
    dropped = {"crossing": 0, "carriage": 0, "building": 0, "gap": 0, "outside": 0}
    kept: list[tuple[float, float]] = []
    cell: dict[tuple[int, int], list[tuple[float, float]]] = {}
    for line in kerbs:
        n = int(line.length // SPACING_M)
        for i in range(n):
            p = line.interpolate(SPACING_M / 2 + i * SPACING_M)
            if not grid.contains(p):
                dropped["outside"] += 1
                continue
            if any(geoms["crossing"][j].distance(p) < CROSSING_M for j in trees["crossing"].query(p.buffer(CROSSING_M))):
                dropped["crossing"] += 1
                continue
            if any(geoms["carriage"][j].contains(p) for j in trees["carriage"].query(p)):
                dropped["carriage"] += 1
                continue
            if any(geoms["building"][j].contains(p) for j in trees["building"].query(p)):
                dropped["building"] += 1
                continue
            key = (int(p.x // MIN_GAP_M), int(p.y // MIN_GAP_M))
            near = [q for dx in (-1, 0, 1) for dy in (-1, 0, 1) for q in cell.get((key[0] + dx, key[1] + dy), [])]
            if any((q[0] - p.x) ** 2 + (q[1] - p.y) ** 2 < MIN_GAP_M ** 2 for q in near):
                dropped["gap"] += 1
                continue
            cell.setdefault(key, []).append((p.x, p.y))
            kept.append((p.x, p.y))
    print(f"spots kept {len(kept)}; dropped {dropped}")

    nblocks = rows * cols
    per_block: list[list[tuple[float, float]]] = [[] for _ in range(nblocks)]
    for x, y in kept:
        c, r = int((x - x0) // size), int((y - y0) // size)
        if 0 <= c < cols and 0 <= r < rows:
            per_block[r * cols + c].append((round(x - x0, 1), round(y - y0, 1)))
    start, count, flat = [], [], []
    for spots in per_block:
        spots.sort()
        start.append(len(flat) // 2)
        count.append(len(spots))
        for x, y in spots:
            flat += [x, y]
    valid = np.array(district["blocks"]["valid"]) == 1
    cnt = np.array(count)
    print(f"spots per valid block: median {np.median(cnt[valid]):.0f}, max {cnt[valid].max()}, "
          f"blocks with none {(cnt[valid] == 0).sum()} of {valid.sum()}")

    blocks = district["blocks"]
    for key in ("treeSpotStart", "treeSpotCount"):
        blocks.pop(key, None)
    blocks["treeSpotStart"] = start
    blocks["treeSpotCount"] = count
    district["treeSpots"] = {
        "available": 1,
        "count": len(flat) // 2,
        "xz": flat,
        "spacingM": SPACING_M,
        "kerbInsetM": KERB_INSET_M,
        "crossingM": CROSSING_M,
        "buildingClearM": BUILDING_CLEAR_M,
        "minGapM": MIN_GAP_M,
        "source": "OpenStreetMap drive network (ODbL) and the app's building footprints; "
                  "motorways and links skipped; check each spot on site",
    }
    out = json.dumps(district, separators=(",", ":"))
    before, after = json.loads(text), json.loads(out)
    for k, v in before.items():
        if k == "blocks":
            assert all(after["blocks"][bk] == bv for bk, bv in v.items()), "a block array changed"
        elif k != "treeSpots":
            assert after[k] == v, f"{k} changed"
    path.write_text(out, encoding="utf-8")
    UNITY_COPY.write_text(out, encoding="utf-8")
    print(f"wrote {path} ({len(out) / 1e6:.2f} MB) and {UNITY_COPY}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
