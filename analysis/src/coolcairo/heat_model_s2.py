"""Heat model v3 on Sentinel-2 inputs, for cities without EnMAP (app v1.11).

A city searched in the app has no EnMAP scene processed (DLR login, manual download), so its
heat model was the straight-line Sentinel-2 model (model.fit): held-out R2 0.39 in Cairo, 0.15 in
Alexandria. This fits heat model v3's machinery (heat_model_v3: neighbour rings, terrain, distance
to open desert, the additive boosted model with vegetation only cooling) on the Sentinel-2 shares
plus GHSL's built-up share, on every built-up block (OSM roofs or GHSL built >= GHSL_BUILT_MIN).
Held-out 1 km tiles (17 Dec 2026): Cairo 0.39 -> 0.70, Alexandria 0.17 -> 0.49; Cairo's full v3
with EnMAP and shadow is 0.75.

Street trees (dark ground -> vegetation) and pocket parks (bare soil -> vegetation) are measured
on the model as in heat_model_v3 (central = treated blocks + adjacent ring, hottest third;
weak / strong = widest bootstrap ends), capped at EFFECT_CAP_C, and borrowed from Cairo where
fewer than MIN_ELIGIBLE blocks could be converted. Cool roofs and cool pavements stay on
published physics (interventions.py), as in every city.
"""

from __future__ import annotations

import numpy as np
import pandas as pd

from coolcairo import heat_model_v3 as v3
from coolcairo.config import Config

BASE = ["veg_frac", "dark_roof_frac", "dark_ground_frac", "soil_frac", "roof_frac",
        "mean_height_m", "ghsl_built_frac"]
DECREASING = ("veg_frac",)
GHSL_BUILT_MIN = 0.2      # a block counts as built-up from this GHSL built share (or OSM roofs)
TILES_M = (1000, 2000, 3000)


def design(cfg: Config, blocks: pd.DataFrame) -> tuple[v3.Design, pd.DataFrame]:
    """v3 design on every block with a temperature (inputs missing -> 0, e.g. no GHSL), and that
    block table. Elevations are cached in the data folder (dem_blocks_s2.csv)."""
    from coolcairo.config import DATA_DIR

    pool = blocks[blocks.lst_c.notna()].reset_index(drop=True)
    base = pool[BASE].astype(float).fillna(0.0)
    cache = DATA_DIR / "dem_blocks_s2.csv"   # its own: the EnMAP model's pool differs
    elev = None
    if cache.exists():
        m = pool[["x", "y"]].merge(pd.read_csv(cache), on=["x", "y"], how="left")
        if m.elevation_m.notna().all():
            elev = m.elevation_m.to_numpy()
    if elev is None:
        elev = v3.dem_at_points(cfg.crs, pool.x.to_numpy(), pool.y.to_numpy(), cfg.block_size)
        pd.DataFrame({"x": pool.x, "y": pool.y, "elevation_m": elev}).to_csv(cache, index=False)
    xy = pool[["x", "y"]].to_numpy()
    ctx = v3.context_features(xy, elev, base.soil_frac.to_numpy(), base.roof_frac.to_numpy())
    built = (base.roof_frac >= cfg["min_building_coverage"]) | (base.ghsl_built_frac >= GHSL_BUILT_MIN)
    idx = np.flatnonzero(built.to_numpy() & ctx.notna().all(axis=1).to_numpy())
    d = v3.Design(base=base, context=ctx.fillna(0.0), rings=v3.Rings.from_xy(xy), train=idx,
                  y=pool.lst_c.to_numpy()[idx])
    return d, pool


def fit(cfg: Config, blocks: pd.DataFrame) -> dict:
    """Held-out scores and the street-tree / pocket-park effects with their ranges."""
    from coolcairo.enmap_materials import borrow_thin_effects

    d, pool = design(cfg, blocks)
    xy = pool[["x", "y"]].to_numpy()[d.train]
    scores, _ = v3.cv_scores(d, DECREASING, cfg["cv_folds"], TILES_M, xy)
    X = d.matrix()[d.train]
    lst_all = pool.lst_c.to_numpy()
    conversions = {"trees": ("dark_ground_frac", d.base.dark_ground_frac.to_numpy()),
                   "parks": ("soil_frac", d.base.soil_frac.to_numpy())}

    def effects(model) -> dict:
        return {k: v3.conversion_effects(model, d, frm, lvl, "veg_frac", [], {}, lst_all)
                for k, (frm, lvl) in conversions.items()}

    central = effects(v3.make_model(d.cols, DECREASING).fit(X, d.y))
    rng = np.random.default_rng(v3.BOOTSTRAP_SEED)
    tile = np.floor(xy[:, 0] / 1000).astype(int) * 100_000 + np.floor(xy[:, 1] / 1000).astype(int)
    tiles = np.unique(tile)
    rows_of = {t: np.flatnonzero(tile == t) for t in tiles}
    draws = {k: {p: [] for p in ("direct", "adjacent", "full")} for k in conversions}
    for _ in range(v3.BOOTSTRAP_DRAWS):
        i = np.concatenate([rows_of[t] for t in rng.choice(tiles, len(tiles))])
        e = effects(v3.make_model(d.cols, DECREASING).fit(X[i], d.y[i]))
        for k in conversions:
            for p in draws[k]:
                draws[k][p].append(e[k][p])
    record = {"effects": central, "bootstrap": {
        f"{k}_{p}_p5_p95": [float(np.percentile(v, 5)), float(np.percentile(v, 95))]
        for k, dd in draws.items() for p, v in dd.items()}}
    source, warnings = {"trees": "city", "parks": "city"}, []
    record = borrow_thin_effects(record, source, warnings)

    out = {"heatModel": "v3-sentinel2", "r2SpatialCv": scores["1000"]["r2"],
           "maeSpatialCv": scores["1000"]["mae_c"], "r2SpatialCv2km": scores["2000"]["r2"],
           "r2SpatialCv3km": scores["3000"]["r2"], "nBlocks": int(len(d.train)),
           "treesSource": source["trees"], "pocketParkSource": source["parks"],
           "effectCapC": v3.EFFECT_CAP_C, "minEligibleBlocks": v3.MIN_ELIGIBLE}
    for k, name in (("trees", "trees"), ("parks", "pocketPark")):
        c = min(record["effects"][k]["adjacent"], 0.0)   # vegetation never warms
        b = record["bootstrap"]
        lo = min(b[f"{k}_{p}_p5_p95"][0] for p in ("direct", "adjacent", "full"))
        hi = max(b[f"{k}_{p}_p5_p95"][1] for p in ("direct", "adjacent", "full"))
        weak, strong = (0.0, 0.0) if c == 0.0 else (min(max(hi, c), 0.0), min(lo, c))
        capped = int(min(c, strong) < v3.EFFECT_CAP_C)
        if capped:
            warnings.append(f"{name} effect capped at {v3.EFFECT_CAP_C:.0f} C per unit area.")
        out[f"{name}DeltaC"] = max(c, v3.EFFECT_CAP_C)
        out[f"{name}DeltaCWeak"] = max(weak, v3.EFFECT_CAP_C)
        out[f"{name}DeltaCStrong"] = max(strong, v3.EFFECT_CAP_C)
        out[f"{name}Capped"] = capped
        out[f"{name}EligibleBlocks"] = int(record["effects"][k]["eligible"])
    out["warnings"] = warnings
    return out
