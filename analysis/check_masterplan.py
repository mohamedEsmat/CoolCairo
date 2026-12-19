"""Does an imported masterplan drawing score like the finished place? (Plan Review, 20 Dec 2026)

The app reads a drawing (DXF or GeoJSON) and turns its buildings, paving, green areas and undrawn
ground into the surface shares the heat model was trained on. Those come from satellites, and a
satellite sees a Cairo road or yard differently from a drawing: dust makes asphalt look pale, and
the ground around buildings holds plants and sand nobody drew. This script

1. learns what one square metre of each drawn surface looks like to the satellite, on finished
   blocks at least BUFFER_M from every test development (conversion table, written for the app);
2. repeats the test of check_plan_review.py on New Cairo's new developments, with a map of each
   one standing in for its masterplan: buildings and heights from Google Open Buildings 2023, roads
   and gardens from OpenStreetMap. The map is all the model gets about the development; its heat is
   predicted without it and compared with Landsat.

Limits: a map of what was built is not a masterplan. OpenStreetMap draws few gardens, so here most
greenery is missing from the "drawing" and the undrawn ground counts as an ordinary finished yard;
a real masterplan draws its landscaping. "map with its greenery" adds the greenery the satellite
measured, as a drawing with its landscape layers would. (OpenStreetMap's own buildings
cannot be used: 21 of the 31 developments have none.)

Needs the OpenStreetMap layout once (Overpass, cached in osm_layout.gpkg). Run from analysis/:
    COOLCAIRO_CONFIG=config/aoi_newcairo.yaml COOLCAIRO_DATA_DIR=data/user/newcairo \\
        uv run python check_masterplan.py
Writes results/masterplan_test_newcairo.json.
"""

from __future__ import annotations

import json

import geopandas as gpd
import numpy as np
import osmnx as ox
from rasterio.features import rasterize
from rasterio.transform import from_origin
from scipy.optimize import lsq_linear
from scipy.spatial import cKDTree
from scipy.stats import spearmanr

from check_plan_review import (
    BUFFER_M,
    BUILT_MIN,
    EMPTY_MAX,
    NOT_IN_A_PLAN,
    built_share,
    developments,
    scores,
)
from coolcairo import heat_model_s2
from coolcairo import heat_model_v3 as v3
from coolcairo.config import DATA_DIR, REPO_ROOT, Config, load_config
from coolcairo.pipeline import build_blocks

OUT = REPO_ROOT / "results" / f"masterplan_test_{DATA_DIR.name}.json"
CELL_M = 3  # as in the app (MasterplanImport.cs)
# Drawn width of a road by class (m), both directions of a divided road being separate lines.
ROAD_M = {
    "motorway": 15, "trunk": 14, "primary": 11, "secondary": 10, "tertiary": 9, "residential": 7,
    "unclassified": 7, "living_street": 6, "service": 5,
}  # fmt: skip
PATHS = ["footway", "path", "steps", "pedestrian"]
TAGS = {
    "highway": True, "landuse": True, "leisure": True, "amenity": ["parking"],
    "natural": ["wood", "scrub", "grassland", "water", "tree_row", "sand"], "area:highway": True,
}  # fmt: skip
ROADS_MAPPED = 0.08  # developments whose streets are on the map: this share of their land
SURFACES = ["ground", "green", "paving", "building"]


def osm_layout(cfg: Config) -> gpd.GeoDataFrame:
    path = DATA_DIR / "osm_layout.gpkg"
    if not path.exists():
        g = ox.features_from_bbox(tuple(cfg["model_aoi"]["bbox_wgs84"]), tags=TAGS)
        keep = [c for c in ("highway", "landuse", "leisure", "natural", "amenity") if c in g]
        g[[*keep, "geometry"]].reset_index(drop=True).to_crs(cfg.crs).to_file(path, driver="GPKG")
    return gpd.read_file(path)


def drawn_shares(cfg: Config, xy: np.ndarray, roof: np.ndarray) -> np.ndarray:
    """Share of each block that is undrawn ground, green, paving and building on the map."""
    s, k = cfg.block_size, cfg.block_size // CELL_M
    x0, y0 = xy.min(0) - s / 2
    cols, rows = np.round((xy.max(0) + s / 2 - (x0, y0)) / s).astype(int)
    t = from_origin(x0, y0 + rows * s, CELL_M, CELL_M)

    def ras(geoms: list) -> np.ndarray:
        geoms = [q for q in geoms if q is not None and not q.is_empty]
        return rasterize(geoms, out_shape=(rows * k, cols * k), transform=t)[::-1] > 0

    g = osm_layout(cfg)
    line = g[g.geom_type.isin(["LineString", "MultiLineString"])]
    kind = line.highway.astype(str).str.replace("_link", "")
    width = kind.map(ROAD_M).fillna(kind.isin(PATHS) * 2.0)
    area = g[g.geom_type.isin(["Polygon", "MultiPolygon"])]
    green = area[
        area.landuse.isin(
            ["grass", "orchard", "recreation_ground", "village_green", "flowerbed", "meadow"]
        )
        | area.leisure.isin(["garden", "park", "golf_course"])
        | area.natural.isin(["wood", "scrub", "grassland"])
    ]
    paving = [*line.buffer(width / 2)[width > 0], *area[area.amenity.eq("parking")].geometry]
    cls = np.zeros((rows * k, cols * k), int)
    for i, shapes in enumerate((green.geometry, paving), 1):
        cls[ras(shapes)] = i  # same order as the app: paving over green
    share = np.stack([(cls == i).reshape(rows, k, cols, k).mean((1, 3)) for i in range(3)], axis=-1)
    c, r = np.floor((xy - (x0, y0)) / s).astype(int).T
    # Buildings stand on the undrawn ground first, then push the other two aside.
    out = np.column_stack([share[r, c], roof])
    over = np.maximum(roof - out[:, 0], 0)
    out[:, 0] = np.maximum(out[:, 0] - roof, 0)
    rest = out[:, 1] + out[:, 2]
    out[:, 1:3] *= (1 - np.divide(over, rest, out=np.zeros_like(over), where=rest > 0))[:, None]
    return out


def main() -> int:
    cfg = load_config()
    blocks, _, _ = build_blocks(cfg)
    design, pool = heat_model_s2.design(cfg, blocks)
    xy, lst = pool[["x", "y"]].to_numpy(), pool.lst_c.to_numpy()
    pmin = cfg["growth"]["presence_min"]
    new = np.flatnonzero(
        (built_share(2016, xy, cfg.block_size, pmin) < EMPTY_MAX)
        & (built_share(2023, xy, cfg.block_size, pmin) >= BUILT_MIN)
    )
    devs = developments(xy, new, cfg.block_size)
    allb = np.concatenate(devs)
    base = design.base.copy()
    drawn = drawn_shares(cfg, xy, base.roof_frac.to_numpy())

    # 1. Conversion table, on finished blocks away from every test development.
    away = cKDTree(xy[allb]).query(xy)[0] > BUFFER_M
    fit = np.flatnonzero(
        away & (drawn[:, 3] >= cfg["min_building_coverage"]) & (drawn[:, 2] > 0.03)
    )
    table = {}
    for col in ("veg_frac", "dark_ground_frac", "soil_frac"):
        # A roof has none of these, so buildings take no part.
        r = lsq_linear(drawn[fit][:, :3], base[col].to_numpy()[fit], bounds=(0, 1))
        table[col] = dict(zip(SURFACES[:3], r.x.round(2).tolist(), strict=True))
    print(f"conversion from {len(fit)} blocks:", json.dumps(table, indent=1))

    # 2. Each development's map instead of its measured surfaces.
    b = base.copy()
    for col, row in table.items():
        b[col] = drawn[:, :3] @ np.array(list(row.values()))
    b["dark_roof_frac"], b["roof_frac"] = 0.0, drawn[:, 3]
    # The same with the landscaping drawn: the satellite's greenery takes the place of the yards'.
    green = b.copy()
    green["veg_frac"] = np.minimum(base.veg_frac, 1 - drawn[:, 3])
    bare = 1 - drawn[:, 3]
    left = np.divide(
        bare - green.veg_frac, bare - b.veg_frac, out=np.ones(len(b)), where=bare > b.veg_frac
    )
    for col in ("dark_ground_frac", "soil_frac"):
        green[col] = np.minimum(b[col] * left, bare - green.veg_frac)
    naive = base.copy()
    naive["veg_frac"], naive["dark_ground_frac"] = drawn[:, 1], drawn[:, 2]
    naive["soil_frac"], naive["dark_roof_frac"], naive["roof_frac"] = drawn[:, 0], 0.0, drawn[:, 3]
    X, cols = design.matrix(), design.cols
    ci = np.array([i for i, c in enumerate(cols) if not c.endswith(NOT_IN_A_PLAN)])
    names = ["measured surfaces", "map", "map with its greenery", "map, no conversion", "same plan"]
    mean = {k: np.full(len(devs), np.nan) for k in names}
    for n, d in enumerate(devs):
        tr = design.train[cKDTree(xy[d]).query(xy[design.train])[0] > BUFFER_M]
        m = v3.make_model([cols[i] for i in ci], heat_model_s2.DECREASING).fit(
            X[tr][:, ci], lst[tr]
        )
        for k, src in zip(names, (base, b, green, naive, None), strict=True):
            q = base.to_numpy().copy()
            q[d] = base.to_numpy()[tr].mean(0) if src is None else src.to_numpy()[d]
            mean[k][n] = m.predict(design.matrix(base=q)[d][:, ci]).mean()
    real = np.array([lst[d].mean() for d in devs])
    paved = np.array([drawn[d, 2].mean() for d in devs])

    def test(keep: np.ndarray) -> dict:
        ii, jj = np.triu_indices(keep.sum(), 1)
        y = real[keep]
        clear = np.abs(y[ii] - y[jj]) >= 1.0
        out = {"developments": int(keep.sum()), "pairs_1c_apart": int(clear.sum())}
        for k, p in mean.items():
            right = np.sign(y[ii] - y[jj]) == np.sign(p[keep][ii] - p[keep][jj])
            out[k] = scores(y, p[keep]) | {
                "rank_correlation": round(float(spearmanr(y, p[keep]).statistic), 3),
                "pairs_ranked_right": round(float(right[clear].mean()), 3),
                "agrees_with_measured": round(
                    float(spearmanr(mean["measured surfaces"][keep], p[keep]).statistic), 3
                ),
            }
        return out

    out = {
        "conversion": table,
        "conversion_blocks": int(len(fit)),
        "all": test(np.ones(len(devs), bool)),
        "roads_mapped": test(paved >= ROADS_MAPPED),
        "drawn_paving_share": [round(float(v), 3) for v in paved],
    }
    OUT.write_text(json.dumps(out, indent=1), encoding="utf-8")
    print(json.dumps({k: out[k] for k in ("all", "roads_mapped", "drawn_paving_share")}, indent=1))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
