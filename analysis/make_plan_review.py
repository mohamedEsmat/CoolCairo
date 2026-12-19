"""Data file for the app's Plan Review: score a compound drawn on empty land (19 Dec 2026).

The plan model is heat model v3 on Sentinel-2 inputs (heat_model_s2) without GHSL's built-up share,
which no drawing states (check_plan_review.NOT_IN_A_PLAN). It is additive, one step curve per input,
so the app holds the curves themselves and scores a drawing live, without Python.

Writes, for the area of the active config (New Cairo: config/aoi_newcairo.yaml):
  curves      per model input: step edges and the degrees it adds; intercept
  blocks      every 90 m block of the model area: today's inputs, terrain, elevation
  types       what one block of villas, apartments, park ... is made of: the mean of real blocks
  layouts     finished neighbourhoods, TILE x TILE blocks each: the score's yardstick. The score is
              the share of them that would be hotter than the drawing if laid on the same site
              (repeated over it like tiles), so the place itself drops out
  selftest    a drawn plan, its temperatures from scikit-learn and its score, for the self-test

Run from analysis/:
    COOLCAIRO_CONFIG=config/aoi_newcairo.yaml COOLCAIRO_DATA_DIR=data/user/newcairo \\
        python make_plan_review.py ../unity/Assets/CoolCairo/Resources/PlanReview/newcairo.json
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np
import pandas as pd
from pyproj import Transformer
from scipy.spatial import cKDTree
from sklearn.ensemble import HistGradientBoostingRegressor

from check_plan_review import BUILT_MIN, MIN_BLOCKS, OUT, built_share
from coolcairo import heat_model_s2
from coolcairo import heat_model_v3 as v3
from coolcairo.config import load_config
from coolcairo.pipeline import build_blocks

DIGITS = 6              # model inputs are rounded to this, here and in the app
TILE = 5                # blocks: 450 m, about the size of the developments in the test
BUILT_TILE = 0.9        # a finished neighbourhood: at least this share of its blocks is built ...
SAND_TILE_MAX = 0.5     # ... and no more than this mean share of bare sand (not a building site)
INPUTS = [c for c in heat_model_s2.BASE if c != "ghsl_built_frac"]


def curve(
    model: HistGradientBoostingRegressor, j: int, ref: np.ndarray, base: float
) -> tuple[list[float], list[float]]:
    """Step edges of input j and what each step adds to the prediction at `ref`. A value equal to
    an edge belongs to the step below it, as in scikit-learn (x <= threshold goes left)."""
    cuts = sorted({float(n["num_threshold"]) for trees in model._predictors for t in trees
                   for n in t.nodes if not n["is_leaf"] and n["feature_idx"] == j})
    if not cuts:
        return [], [0.0]
    e = np.array(cuts)
    at = np.append(e, e[-1] + 1)      # an edge is the last value of its step
    x = np.repeat(ref[None], len(at), axis=0)
    x[:, j] = at
    add = model.predict(x) - base
    keep = np.concatenate([[True], np.abs(np.diff(add)) > 1e-6])
    return e[keep[1:]].tolist(), add[keep].tolist()


def types(b: pd.DataFrame, ob: np.ndarray) -> list[dict]:
    """Block types a planner can paint, each the mean of real blocks of this area."""
    h, r = b.mean_height_m, b.roof_frac
    rules = [
        ("Villas", (r > 0.12) & (r < 0.3) & (h > 3) & (h < 9) & (ob > 0.1)),
        ("Apartments", (r >= 0.2) & (r < 0.4) & (h >= 11) & (h < 18) & (ob > 0.1)),
        ("Dense apartments", (r >= 0.4) & (h >= 11) & (h < 18) & (ob > 0.2)),
        ("Tall buildings", (r > 0.12) & (h >= 18) & (ob > 0.1)),
        ("Park", (b.veg_frac > 0.5) & (r < 0.05)),
        ("Asphalt, parking", (b.dark_ground_frac > 0.5) & (r < 0.05)),
    ]
    return [{"name": n, "realBlocks": int(m.sum()),
             "inputs": [round(float(v), 4) for v in b.loc[m, INPUTS].mean()]} for n, m in rules]


def main(out: Path) -> int:
    cfg = load_config()
    blocks, _, _ = build_blocks(cfg)
    d, pool = heat_model_s2.design(cfg, blocks)
    base = d.base[INPUTS].round(4)            # as written to the file, so the app sees the same
    d = v3.Design(base=base, context=d.context.round(2), rings=d.rings, train=d.train, y=d.y)
    xy = pool[["x", "y"]].to_numpy()
    size = cfg.block_size
    cols, rows = pool.x.nunique(), pool.y.nunique()
    order = np.lexsort((pool.x, pool.y))          # south-west first, row by row, as the app's grid
    assert len(pool) == rows * cols, "the app needs every block of the model area"

    X = d.matrix().round(DIGITS)
    model = v3.make_model(d.cols, heat_model_s2.DECREASING).fit(X[d.train], d.y)
    ref = np.median(X[d.train], axis=0)
    p0 = float(model.predict(ref[None])[0])
    curves = [curve(model, j, ref, p0) for j in range(len(d.cols))]

    def lookup(x: np.ndarray) -> np.ndarray:
        t = np.full(len(x), p0)
        for j, (e, a) in enumerate(curves):
            t += np.asarray(a)[np.searchsorted(e, x[:, j], side="left")]
        return t

    worst = float(np.abs(lookup(X) - model.predict(X)).max())
    print(f"{len(d.train)} training blocks; curves reproduce the model within {worst:.5f} C")
    assert worst < 1e-3

    pmin = cfg["growth"]["presence_min"]
    after = built_share(2023, xy, size, pmin)
    # Every finished TILE x TILE neighbourhood, side by side (row and column numbers on the grid).
    row = np.rint((xy[:, 1] - xy[:, 1].min()) / size).astype(int)
    col = np.rint((xy[:, 0] - xy[:, 0].min()) / size).astype(int)
    at = np.empty((rows, cols), int)
    at[row, col] = np.arange(len(pool))
    sand = base.soil_frac.to_numpy()
    tiles = [(i, j) for i in range(0, rows - TILE + 1, TILE)
             for j in range(0, cols - TILE + 1, TILE)
             if (after[t := at[i : i + TILE, j : j + TILE]] >= BUILT_MIN).mean() >= BUILT_TILE
             and sand[t].mean() <= SAND_TILE_MAX]
    kinds = types(base, after)

    # A plan for the self-test: 6 x 5 blocks on the emptiest land of the display district.
    lon0, lat0, lon1, lat1 = cfg["display_aoi"]["bbox_wgs84"]
    tf = Transformer.from_crs("EPSG:4326", cfg.crs, always_xy=True)
    (x0, y0), (x1, y1) = tf.transform(lon0, lat0), tf.transform(lon1, lat1)
    empty = (base.roof_frac.to_numpy() < 0.02) & (after < 0.01)
    best = max(((empty & (abs(xy[:, 0] - cx) < 3 * size) & (abs(xy[:, 1] - cy) < 2.5 * size)).sum(),
                -cx, -cy) for cx in np.arange(x0 + 4 * size, x1 - 4 * size, size)
               for cy in np.arange(y0 + 4 * size, y1 - 4 * size, size))
    site = np.flatnonzero((abs(xy[:, 0] + best[1]) < 3 * size)
                          & (abs(xy[:, 1] + best[2]) < 2.5 * size))
    pick = np.arange(len(site)) % len(kinds)
    planned = base.to_numpy().copy()
    planned[site] = np.array([kinds[k]["inputs"] for k in pick])
    ctx = d.context.copy()
    desert = (planned[:, INPUTS.index("soil_frac")] >= v3.DESERT_SAND_MIN) & \
             (planned[:, INPUTS.index("roof_frac")] < v3.DESERT_ROOF_MAX)
    ctx["dist_desert_m"] = cKDTree(xy[desert]).query(xy)[0]

    def site_lst(inputs: np.ndarray | None) -> np.ndarray:
        q = base.to_numpy().copy()
        if inputs is not None:
            q[site] = inputs
        x = v3.Design(base, ctx, d.rings, d.train, d.y).matrix(base=q)[site]
        return model.predict(x.round(DIGITS))

    want = site_lst(planned[site])
    tile_at = np.array([[at[i + a, j + b] for a, b in zip(
        (row[site] - row[site].min()) % TILE, (col[site] - col[site].min()) % TILE, strict=True)]
        for i, j in tiles])
    real = [site_lst(base.to_numpy()[t]).mean() for t in tile_at]
    score = int(round(100 * float(np.mean(np.array(real) > want.mean()))))
    inv = np.empty(len(pool), int)
    inv[order] = np.arange(len(pool))

    test = json.loads(OUT.with_name("plan_review_test_newcairo.json").read_text(encoding="utf-8"))
    by = test["by_development"]
    r = lambda a, n: [round(float(v), n) for v in a]  # noqa: E731
    lo, hi = np.percentile(X[d.train], [0.5, 99.5], axis=0)
    body = {
        "area": cfg["display_aoi"]["name"], "crs": cfg.crs, "blockSize": size,
        "rows": rows, "cols": cols,
        "originX": float(pool.x.min() - size / 2), "originY": float(pool.y.min() - size / 2),
        "inputs": INPUTS, "digits": DIGITS, "ringsM": [v for ring in v3.RINGS_M for v in ring],
        "desertSandMin": v3.DESERT_SAND_MIN, "desertRoofMax": v3.DESERT_ROOF_MAX,
        "intercept": round(p0, 5), "trainingBlocks": int(len(d.train)),
        "curves": [{"input": c, "edges": r(e, 8), "adds": r(a, 5), "low": round(float(lo[j]), 4),
                    "high": round(float(hi[j]), 4)}
                   for j, (c, (e, a)) in enumerate(zip(d.cols, curves, strict=True))],
        "base": r(base.to_numpy()[order].ravel(), 4),
        "elevationM": r(d.context.elevation_m.to_numpy()[order], 2),
        "relElevM": r(d.context.rel_elev_m.to_numpy()[order], 2),
        "types": kinds,
        "tile": TILE, "layouts": [int(i * cols + j) for i, j in tiles], "minBlocks": MIN_BLOCKS,
        "test": {"developments": test["developments"],
                 "pairsRight": by["plan only"]["pairs_ranked_right"],
                 "maeC": by["plan only"]["mae_c"], "areaMeanMaeC": by["baseline"]["mae_c"]},
        "selftest": {"blocks": inv[site].tolist(), "types": pick.tolist(), "lstC": r(want, 4),
                     "score": score},
    }
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(body, separators=(",", ":")), encoding="utf-8")
    print(f"{out}: {out.stat().st_size / 1e6:.2f} MB; {len(tiles)} layouts;",
          ", ".join(f"{k['name']} ({k['realBlocks']})" for k in kinds))
    # What the same site would be with each type and each real layout, for a sanity look.
    for name, v in [(k["name"], k["inputs"]) for k in kinds] + [("today", None)]:
        t = site_lst(v).mean()
        print(f"  {name:18s} {t:.2f} C, score {100 * np.mean(np.array(real) > t):.0f}", v)
    print("  real neighbourhoods:", np.round(np.percentile(real, [0, 10, 25, 50, 75, 90, 100]), 2))
    print(f"  self-test plan: score {score}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(Path(sys.argv[1])))
