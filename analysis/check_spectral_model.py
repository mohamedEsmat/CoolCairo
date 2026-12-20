"""Can the full EnMAP spectrum enter the app's heat model and keep it usable for plans?

Heat model v3 sees a block's spectrum as six materials and three band depths. Like for like, the
full spectrum explains heat better (check_enmap_vs_s2.py), but a plan cannot set 203 band values.
Two ways round that, both with v3's inputs, neighbour rings, context and settings unchanged:

  leftover k  adds k principal components of the spectrum the materials do NOT explain (block
              spectrum minus library x fractions). A plan changes materials, the leftover stays.
  mixture k   adds k principal components of the whole spectrum. A plan moves them by
              area x (new material's spectrum - old one's), exact because mixing is linear.
  "+ rings"   the neighbours' components too.

Rule, fixed before the first run. A version can replace v3 in the app only if all hold:
  1. Score: R2 gain over v3 at least 0.02, its 95 % range (whole 1 km tiles resampled) above
     zero, and positive with 2 and 3 km tiles.
  2. Past changes: over the greener / less green groups with stable buildings, the mean gap
     between predicted and measured Landsat change (2016-18 -> 2023-25) is at most 0.05 C worse
     than v3's, and so is the gap for new buildings.
  3. Plans: the central street-tree and pocket-park effects stay inside v3's own weak-strong
     range, and more vegetation never warms.
Passing 1 but not 2 or 3: the spectrum may describe today's heat, v3 keeps doing the plans.

The past-change table is outside the repository (course checks, row 71b): pass its path.
Writes results/spectral_model.json. Run from analysis/:
  uv run python check_spectral_model.py [trackB_blocks.csv]
"""

from __future__ import annotations

import json
import sys

import numpy as np
import pandas as pd
from joblib import Parallel, delayed
from scipy.spatial import cKDTree
from sklearn.decomposition import PCA
from sklearn.ensemble import HistGradientBoostingRegressor
from sklearn.linear_model import LinearRegression
from sklearn.metrics import mean_absolute_error

from check_enmap_vs_s2 import predict
from coolcairo import enmap_materials as em
from coolcairo import heat_model_v3 as v3
from coolcairo import library as lib
from coolcairo.config import REPO_ROOT, load_config
from coolcairo.model import FEATURES, training_rows
from coolcairo.pipeline import build_blocks, load_enmap

OUT = REPO_ROOT / "results" / "spectral_model.json"
REPEATS, DRAWS, SEED = 4, 2000, 20261220
VEG, ASPHALT = f"enmap: {lib.VEGETATION}", f"enmap: {lib.ASPHALT}"
VERSIONS = {"v3": (None, 0, False), "leftover 5": ("left", 5, False),
            "leftover 10": ("left", 10, False), "leftover 20": ("left", 20, False),
            "leftover 10 + rings": ("left", 10, True), "leftover 20 + rings": ("left", 20, True),
            "mixture 10": ("mix", 10, False), "mixture 20": ("mix", 20, False),
            "mixture 20 + rings": ("mix", 20, True)}


def local_shift(xy: np.ndarray, d: np.ndarray, unchanged: np.ndarray) -> np.ndarray:
    """Median of `d` over the unchanged blocks within 2 km (as row 71)."""
    ok = unchanged & np.isfinite(d)
    near = cKDTree(xy[ok]).query_ball_point(xy, 2000.0)
    vals = d[ok]
    return np.array([np.median(vals[k]) if len(k) >= 30 else np.nan for k in near])


def main() -> int:
    cfg = load_config()
    blocks, _, _ = build_blocks(cfg)
    train = training_rows(blocks, cfg["min_building_coverage"])
    refl = load_enmap(cfg)
    ends, _, _ = em.city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
    d, pool = em.v3_design(cfg, refl, ends, train, blocks)
    n, names = len(pool), list(ends.columns)
    spectra = em.footprint_spectra(refl, pool, cfg.block_size)
    E = ends.to_numpy().T                                   # material x band
    fractions = pool[[f"enmap: {c}" for c in names]].to_numpy()
    left = spectra - fractions @ E
    print(f"{n} blocks; leftover holds {left.var(0).sum() / spectra.var(0).sum():.1%} of the "
          "spectral variance", flush=True)
    pca = {"left": PCA(20, random_state=0).fit(left), "mix": PCA(20, random_state=0).fit(spectra)}
    pcs = {"left": pca["left"].transform(left), "mix": pca["mix"].transform(spectra)}
    base, bcols = d.base.to_numpy(), d.base_cols
    ctx, rows, y = d.context.to_numpy(), d.train, d.y
    xy = pool[["x", "y"]].to_numpy()

    def matrix(ver: str, own: np.ndarray | None = None, ring_src: np.ndarray | None = None,
               ring_mask: tuple[bool, ...] = (True, True, True), move: np.ndarray | None = None,
               ring_move: np.ndarray | None = None) -> np.ndarray:
        """Inputs for all blocks. `own` / `ring_src` replace the v3 inputs (block / neighbours);
        `move` / `ring_move` add to the components (mixture only)."""
        kind, k, ringed = VERSIONS[ver]
        own = base if own is None else own
        src = base if ring_src is None else ring_src

        def rings(new: np.ndarray, now: np.ndarray) -> list[np.ndarray]:
            return [op @ (new if m else now) for op, m in zip(d.rings.ops, ring_mask, strict=True)]

        parts = [own, *rings(src, base), ctx]
        if kind:
            p = pcs[kind][:, :k]
            parts.append(p if move is None or kind == "left" else p + move[:, :k])
            if ringed:
                moved = p if ring_move is None or kind == "left" else p + ring_move[:, :k]
                parts += rings(moved, p)
        return np.hstack(parts)

    def cols(ver: str) -> list[str]:
        _, k, ringed = VERSIONS[ver]
        c = [f"pc{i}" for i in range(k)]
        return [*d.cols, *c, *(v3.ring_columns(c) if ringed else [])]

    # 1. Scores.
    X = {v: matrix(v)[rows] for v in VERSIONS}
    tiles = {t: np.unique(np.floor(xy[rows] / t).astype(int), axis=0,
                          return_inverse=True)[1].ravel() for t in em.TILES_M}
    tags = [(v, t, r) for v in VERSIONS for t in em.TILES_M for r in range(REPEATS)]
    done = Parallel(n_jobs=5, inner_max_num_threads=2)(
        delayed(predict)(X[v], y, cols(v), tiles[t], SEED + r, cfg["cv_folds"]) for v, t, r in tags)
    g, nt = tiles[1000], tiles[1000].max() + 1
    w = np.random.default_rng(SEED).multinomial(nt, np.full(nt, 1 / nt), size=DRAWS)
    cnt, sy, syy = (np.bincount(g, z, nt) for z in (np.ones(len(y)), y, y * y))
    tot, tot_all = (w @ syy) - (w @ sy) ** 2 / (w @ cnt), float(((y - y.mean()) ** 2).sum())
    sse = {(v, t): np.mean([np.bincount(g, (y - p) ** 2, nt) for (a, b, _), p in
                            zip(tags, done, strict=True) if (a, b) == (v, t)], axis=0)
           for v in VERSIONS for t in em.TILES_M}
    out = {v: {"scores": {}} for v in VERSIONS}
    for (v, t), s in sse.items():
        gain = sse["v3", t] - s
        out[v]["scores"][str(t)] = {
            "r2": round(float(1 - s.sum() / tot_all), 4),
            "gain": round(float(gain.sum() / tot_all), 4),
            "range95": [round(float(q), 4) for q in np.percentile(w @ gain / tot, [2.5, 97.5])],
            "mae_c": round(float(np.mean([mean_absolute_error(y, p) for (a, b, _), p in
                                          zip(tags, done, strict=True) if (a, b) == (v, t)])), 4)}
    for v in VERSIONS:
        print(f"{v:20s}", {t: (z["r2"], z["gain"], z["range95"])
                           for t, z in out[v]["scores"].items()}, flush=True)

    # 3. Plan effects, measured as heat_model_v3.conversion_effects does.
    lst = pool.lst_c.to_numpy()
    veg = bcols.index(VEG)

    def effects(ver: str, model: HistGradientBoostingRegressor) -> dict:
        res, p0 = {}, model.predict(matrix(ver))
        for name, frm in (("trees", lib.ASPHALT), ("parks", lib.SAND)):
            level = pool[f"enmap: {frm}"].to_numpy()
            elig = np.zeros(n, bool)
            elig[rows] = level[rows] >= v3.MIN_FROM
            new = base.copy()
            new[elig, veg] += v3.STEP
            if frm == lib.ASPHALT:
                new[elig, bcols.index(ASPHALT)] -= v3.STEP
            for c, dd in em.depth_contrast(ends, lib.VEGETATION, frm).items():
                new[elig, bcols.index(c)] += v3.STEP * dd
            shift = v3.STEP * ((E[names.index(lib.VEGETATION)] - E[names.index(frm)])
                               @ pca["mix"].components_.T)
            move = np.where(elig[:, None], shift, 0.0)
            direct = model.predict(matrix(ver, own=new, move=move)) - p0
            ei = np.flatnonzero(elig)
            hot = np.zeros(n, bool)
            hot[ei[np.argsort(-lst[ei])[: int(len(ei) * v3.TARGET_SHARE)]]] = True
            third, mv = np.where(hot[:, None], new, base), np.where(hot[:, None], move, 0.0)
            area = hot.sum() * v3.STEP
            res[name] = {"direct": float(direct[elig].mean() / v3.STEP)}
            for part, mask in (("adjacent", (True, False, False)), ("full", (True,) * 3)):
                q = model.predict(matrix(ver, third, third, mask, mv, mv))
                res[name][part] = float((q - p0)[rows].sum() / area)
        return {a: {b: round(z, 3) for b, z in e.items()} for a, e in res.items()}

    def fit(ver: str, keep: slice | np.ndarray = slice(None)) -> HistGradientBoostingRegressor:
        return v3.make_model(cols(ver), em.V3_DECREASING).fit(X[ver][keep], y[keep])

    for v, e in zip(VERSIONS, Parallel(n_jobs=5, prefer="threads")(
            delayed(lambda a: effects(a, fit(a)))(v) for v in VERSIONS), strict=True):
        out[v]["effects"] = e
        print(f"{v:20s}", e, flush=True)

    # 2. Past changes (row 74b's method): predict 2016-18 -> 2023-25 out of fold.
    if len(sys.argv) > 1:
        b = pd.read_csv(sys.argv[1])
        b = b.merge(pool[["x", "y"]].reset_index(names="row"), on=["x", "y"], how="inner")
        r = b.row.to_numpy()
        frac_cols = [f"enmap: {c}" for c in names]
        now = np.hstack([pool.loc[r, frac_cols].to_numpy(), base[r][:, [bcols.index(c)
                                                                      for c in em.DEPTHS]]])
        tr = LinearRegression().fit(b[FEATURES].to_numpy(), now)
        dd = (b[FEATURES].to_numpy() - b[[f"{c}_b" for c in FEATURES]].to_numpy()) @ tr.coef_.T
        before = base.copy()
        for j, c in enumerate([*frac_cols, *em.DEPTHS]):
            if c in bcols:
                before[r, bcols.index(c)] -= dd[:, j]
        for c in em.BUILDING_FEATURES:
            before[r, bcols.index(c)] -= (b[c] - b[f"{c}_b"]).to_numpy()
        move = np.zeros((n, 20))
        move[r] = -(dd[:, : len(names)] @ E) @ pca["mix"].components_.T
        unchanged = ((b.d_cover.abs() < 0.02) & (b.d_ndvi.abs() < 0.05)).to_numpy()
        stable = (b.d_cover.abs() < 0.02) & (b.built_2023 >= cfg["growth"]["built_block_min"])
        groups = {"greener +0.05": stable & (b.d_ndvi >= 0.05),
                  "greener +0.10": stable & (b.d_ndvi >= 0.10),
                  "less green -0.05": stable & (b.d_ndvi <= -0.05),
                  "new built": (b.built_2017 < 0.02) & (b.built_2023 >= 0.10)}
        key = {t: i for i, t in enumerate(dict.fromkeys(map(tuple, np.floor(xy[rows] / 1000))))}
        tile_b = np.array([key.get(tuple(t), -1) for t in np.floor(xy[r] / 1000)])
        tile_tr = np.array([key[tuple(t)] for t in np.floor(xy[rows] / 1000)])
        fold = np.random.default_rng(SEED).permutation(len(key)) % cfg["cv_folds"]

        def past(ver: str) -> dict:
            A, B = matrix(ver)[r], matrix(ver, before, before, move=move, ring_move=move)[r]
            p = np.full(len(r), np.nan)
            for f in range(cfg["cv_folds"]):
                m = fit(ver, fold[tile_tr] != f)
                sel = (tile_b >= 0) & (fold[tile_b] == f)
                p[sel] = m.predict(A[sel]) - m.predict(B[sel])
            p -= local_shift(xy[r], p, unchanged)
            res = {}
            for gname, m in groups.items():
                m = (m & b.d_obs.notna()).to_numpy() & np.isfinite(p)
                res[gname] = {"blocks": int(m.sum()), "predicted_c": round(float(p[m].mean()), 3),
                              "measured_c": round(float(b.d_obs[m].mean()), 3)}
            res["green_gap_c"] = round(float(np.mean(
                [abs(res[q]["predicted_c"] - res[q]["measured_c"]) for q in list(groups)[:3]])), 3)
            res["built_gap_c"] = round(abs(res["new built"]["predicted_c"]
                                           - res["new built"]["measured_c"]), 3)
            return res

        for v, e in zip(VERSIONS, Parallel(n_jobs=5, prefer="threads")(
                delayed(past)(v) for v in VERSIONS), strict=True):
            out[v]["past_change"] = e
            print(f"{v:20s}", {a: (z["predicted_c"], z["measured_c"]) if isinstance(z, dict) else z
                               for a, z in e.items()}, flush=True)

    # Verdict.
    boot = json.loads((REPO_ROOT / "export" / "heat_model.json").read_text(encoding="utf-8")
                      )["v3"]["bootstrap"]
    span = {k: (min(boot[f"{k}_{p}_p5_p95"][0] for p in ("direct", "adjacent", "full")),
                max(boot[f"{k}_{p}_p5_p95"][1] for p in ("direct", "adjacent", "full")))
            for k in ("trees", "parks")}
    for v, z in out.items():
        s = z["scores"]
        z["passes"] = {"score": s["1000"]["gain"] >= 0.02 and s["1000"]["range95"][0] > 0
                       and all(q["gain"] > 0 for q in s.values()),
                       "plans": all(lo <= z["effects"][k]["adjacent"] <= hi
                                    for k, (lo, hi) in span.items())}
        if "past_change" in z:
            z["passes"]["past"] = all(z["past_change"][q] <= out["v3"]["past_change"][q] + 0.05
                                      for q in ("green_gap_c", "built_gap_c"))
        z["passes"] = {k: bool(q) for k, q in z["passes"].items()}
        print(f"{v:20s}", z["passes"])
    OUT.write_text(json.dumps({"blocks": len(y), "repeats": REPEATS, "v3_effect_span_c": span,
                               "versions": out}, indent=1) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
