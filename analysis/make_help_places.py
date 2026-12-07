"""Walking distance to help on a hot day (app v1.5): the nearest clinic and the nearest cool public place.

From OpenStreetMap, searched 1.5 km past the district so places just outside count:
  health:  amenity = hospital, clinic, doctors  (pharmacies not counted)
  cool:    indoor places open to the public, usually air-conditioned or thick-walled:
           shop = mall, department_store; amenity = library, community_centre, place_of_worship
For every 90 m block, the walk from the block centre (nearest node of the OSM walking network) to
the nearest place of each kind, along the network (Dijkstra from all places at once). The walk
starts and ends at the nearest network node, so the straight bits at both ends are added.
OSM in Cairo misses some clinics and many small mosques: the distances are upper bounds, to be
checked on the ground. Opening hours and air conditioning are not known.

Additive: new arrays in export/district.json (and the Unity copy); every existing key and value is
unchanged (checked before writing). Run from analysis/:
    .venv/Scripts/python make_help_places.py
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import geopandas as gpd
import networkx as nx
import numpy as np
import osmnx as ox
from shapely.geometry import box

from coolcairo.config import EXPORT_DIR

ROOT = Path(__file__).resolve().parent
UNITY_COPY = ROOT.parent / "unity" / "Assets" / "CoolCairo" / "Data" / "district.json"
MARGIN_M = 1500.0
WALK_LIMIT_M = 5000.0
NEAR_M = 800.0   # about 10 minutes on foot
HEALTH = {"amenity": ["hospital", "clinic", "doctors"]}
COOL = {"shop": ["mall", "department_store"], "amenity": ["library", "community_centre", "place_of_worship"]}


def places(search, tags, crs):
    raw = ox.features_from_polygon(search, tags).to_crs(crs)
    pts = raw.geometry.representative_point()
    kinds = []
    for _, r in raw.iterrows():
        k = next((str(r.get(t)) for t in tags if isinstance(r.get(t), str) and r.get(t) in tags[t]), "")
        kinds.append(k)
    return gpd.GeoDataFrame({"kind": kinds, "name": raw.get("name", gpd.pd.Series([None] * len(raw), index=raw.index)).fillna("").values},
                            geometry=pts.values, crs=crs)


def walk_from(g, xs, ys):
    """Nearest node and the straight distance to it, for each point."""
    nodes = ox.distance.nearest_nodes(g, xs, ys, return_dist=True)
    return list(nodes[0]), list(nodes[1])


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
    search = gpd.GeoSeries([grid.buffer(MARGIN_M)], crs=crs).to_crs(4326).iloc[0]

    ox.settings.use_cache = True
    ox.settings.cache_folder = str(ROOT / "cache")
    g = ox.project_graph(ox.graph_from_polygon(search, network_type="walk", simplify=True), to_crs=crs)
    g = ox.convert.to_undirected(g)
    print(f"walk network: {g.number_of_nodes()} nodes, {g.number_of_edges()} edges")

    cx = np.array([x0 + (i % cols + 0.5) * size for i in range(rows * cols)])
    cy = np.array([y0 + (i // cols + 0.5) * size for i in range(rows * cols)])
    block_nodes, block_snap = walk_from(g, cx, cy)

    out_places = {}
    dist = {}
    for name, tags in (("health", HEALTH), ("cool", COOL)):
        p = places(search, tags, crs)
        print(f"{name}: {len(p)} places " + str(p["kind"].value_counts().to_dict()))
        pn, ps = walk_from(g, p.geometry.x.values, p.geometry.y.values)
        # Multi-source Dijkstra; each source starts at its own snap distance.
        g.add_node("__src__")
        for node, snap in zip(pn, ps):
            if g.has_edge("__src__", node):
                g["__src__"][node][0]["length"] = min(g["__src__"][node][0]["length"], snap)
            else:
                g.add_edge("__src__", node, length=float(snap))
        d = nx.single_source_dijkstra_path_length(g, "__src__", cutoff=WALK_LIMIT_M, weight="length")
        g.remove_node("__src__")
        walk = np.array([d.get(n, np.inf) + s for n, s in zip(block_nodes, block_snap)])
        dist[name] = np.minimum(walk, 99999.0)
        inside = p[p.geometry.within(grid.buffer(200.0))]
        out_places[name] = [(round(float(q.x - x0), 1), round(float(q.y - y0), 1)) for q in inside.geometry]

    valid = np.array(district["blocks"]["valid"]) == 1
    pop = np.maximum(0.0, np.array(district["blocks"]["population"], dtype=float))
    summary = {}
    for name in dist:
        w = dist[name]
        near = pop[valid & (w <= NEAR_M)].sum() / max(pop[valid].sum(), 1.0)
        summary[name] = near
        print(f"{name}: median walk {np.median(w[valid]):.0f} m, max {w[valid].max():.0f} m, "
              f"residents within {NEAR_M:.0f} m {near:.1%}")

    blocks = district["blocks"]
    for key in ("clinicWalkM", "coolWalkM"):
        blocks.pop(key, None)
    blocks["clinicWalkM"] = [round(float(v), 0) for v in dist["health"]]
    blocks["coolWalkM"] = [round(float(v), 0) for v in dist["cool"]]
    district["helpPlaces"] = {
        "available": 1,
        "nearM": NEAR_M,
        "residentsNearClinic": round(float(summary["health"]), 4),
        "residentsNearCool": round(float(summary["cool"]), 4),
        "clinicXZ": [c for p in out_places["health"] for c in p],
        "coolXZ": [c for p in out_places["cool"] for c in p],
        "source": "OpenStreetMap (ODbL): hospitals, clinics, doctors; malls, department stores, libraries, "
                  "community centres, places of worship; walks along the OSM walking network",
    }
    out = json.dumps(district, separators=(",", ":"))
    before, after = json.loads(text), json.loads(out)
    for k, v in before.items():
        if k == "blocks":
            assert all(after["blocks"][bk] == bv for bk, bv in v.items()), "a block array changed"
        elif k != "helpPlaces":
            assert after[k] == v, f"{k} changed"
    path.write_text(out, encoding="utf-8")
    UNITY_COPY.write_text(out, encoding="utf-8")
    print(f"wrote {path} ({len(out) / 1e6:.2f} MB) and {UNITY_COPY}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
