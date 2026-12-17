"""Residual kriging, diagnostic only (CPC / ALL_REMAINING_POINTS row 2.14).

Is there spatial structure left in the app's heat model (EnMAP heat model v3) errors, and would
regression-kriging (model + kriged residuals) predict hidden areas better?

1. Held-out residuals: the 1 km tile spatial CV of the report and app (GroupKFold, cv_folds).
2. Moran's I of those residuals with rook / queen neighbours (blocks <= 130 m apart), and its
   z-score under randomisation.
3. Empirical semivariogram (90 m to 3 km bins) and an exponential model fit (nugget, partial
   sill, practical range).
4. Regression-kriging in the same outer folds: the model is fitted on the training tiles, its
   training residuals come from an inner tile CV (so they are honest residuals, not in-sample
   ones), and each held-out block gets the simple-kriging estimate (mean 0) from its 40 nearest
   training blocks with the fitted variogram. Reported: held-out R2 / MAE with and without.

Diagnostic only: the app's what-if plans change surfaces, not location, so a kriged location
term would not change any plan result. Writes results/residual_kriging.json. Run from analysis/:
    uv run python check_residual_kriging.py
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np
from scipy.optimize import curve_fit
from scipy.spatial import cKDTree
from sklearn.metrics import mean_absolute_error, r2_score
from sklearn.model_selection import GroupKFold

from coolcairo import heat_model_v3 as v3
from coolcairo.config import REPO_ROOT, load_config
from coolcairo.enmap_materials import V3_DECREASING, city_endmembers, v3_design
from coolcairo.model import training_rows
from coolcairo.pipeline import build_blocks, load_enmap

OUT = REPO_ROOT / "results" / "residual_kriging.json"
TILE_M = 1000
NEIGHBOURS = 40


def groups(xy: np.ndarray, tile: float) -> np.ndarray:
    return np.floor(xy[:, 0] / tile).astype(int) * 100_000 + np.floor(xy[:, 1] / tile).astype(int)


def morans_i(xy: np.ndarray, r: np.ndarray, max_d: float = 130.0) -> tuple[float, float]:
    pairs = cKDTree(xy).query_pairs(max_d, output_type="ndarray")
    z = r - r.mean()
    n, w = len(r), 2 * len(pairs)
    num = 2 * np.sum(z[pairs[:, 0]] * z[pairs[:, 1]])
    i = n / w * num / np.sum(z * z)
    # Expected value and variance under randomisation (normal approximation, symmetric binary weights).
    e = -1 / (n - 1)
    deg = np.bincount(pairs.ravel(), minlength=n).astype(float)
    s1, s2 = 2 * w, np.sum((2 * deg) ** 2)
    k = n * np.sum(z ** 4) / np.sum(z ** 2) ** 2
    a = n * ((n * n - 3 * n + 3) * s1 - n * s2 + 3 * w * w)
    b = k * ((n * n - n) * s1 - 2 * n * s2 + 6 * w * w)
    var = (a - b) / ((n - 1) * (n - 2) * (n - 3) * w * w) - e * e
    return float(i), float((i - e) / np.sqrt(var))


def exp_model(h, nugget, psill, rng):
    return nugget + psill * (1 - np.exp(-3 * h / rng))


def semivariogram(xy: np.ndarray, r: np.ndarray, edges: np.ndarray, sample: int = 6000, seed: int = 0):
    rng = np.random.default_rng(seed)
    idx = rng.choice(len(r), size=min(sample, len(r)), replace=False)
    p, v = xy[idx], r[idx]
    pairs = cKDTree(p).query_pairs(edges[-1], output_type="ndarray")
    d = np.linalg.norm(p[pairs[:, 0]] - p[pairs[:, 1]], axis=1)
    g = 0.5 * (v[pairs[:, 0]] - v[pairs[:, 1]]) ** 2
    which = np.digitize(d, edges) - 1
    mids, gam, cnt = [], [], []
    for k in range(len(edges) - 1):
        m = which == k
        if m.sum() > 50:
            mids.append(float(d[m].mean())), gam.append(float(g[m].mean())), cnt.append(int(m.sum()))
    return np.array(mids), np.array(gam), cnt


def cov_fn(nugget, psill, rng):
    sill = nugget + psill
    return lambda h: np.where(h == 0, sill, psill * np.exp(-3 * h / rng))


def krige(xy_tr, r_tr, xy_te, cov) -> np.ndarray:
    tree = cKDTree(xy_tr)
    _, nn = tree.query(xy_te, k=NEIGHBOURS)
    out = np.empty(len(xy_te))
    for i, idx in enumerate(nn):
        p = xy_tr[idx]
        c = cov(np.linalg.norm(p[:, None] - p[None], axis=2))
        c0 = cov(np.linalg.norm(p - xy_te[i], axis=1))
        out[i] = np.linalg.solve(c + 1e-9 * np.eye(len(idx)), c0) @ r_tr[idx]
    return out


def main() -> int:
    cfg = load_config()
    blocks, _, _ = build_blocks(cfg)
    train = training_rows(blocks, cfg["min_building_coverage"])
    refl = load_enmap(cfg)
    endmembers, _, _ = city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
    design, pool = v3_design(cfg, refl, endmembers, train, blocks)
    X = design.matrix()[design.train]
    y = design.y
    xy = pool[["x", "y"]].to_numpy()[design.train]
    folds = cfg["cv_folds"]
    g = groups(xy, TILE_M)
    print(f"{len(y)} blocks, {len(np.unique(g))} tiles of {TILE_M} m, {folds} folds", flush=True)

    def fit(idx):
        return v3.make_model(design.cols, V3_DECREASING).fit(X[idx], y[idx])

    pred = np.empty_like(y)
    split = list(GroupKFold(n_splits=folds).split(X, y, g))
    for tr, te in split:
        pred[te] = fit(tr).predict(X[te])
    resid = y - pred
    base = {"r2": round(float(r2_score(y, pred)), 4), "mae_c": round(float(mean_absolute_error(y, pred)), 4)}
    mi, mz = morans_i(xy, resid)
    print(f"held-out R2 {base['r2']} MAE {base['mae_c']}; Moran's I {mi:.3f} (z {mz:.1f})", flush=True)

    edges = np.array([0, 135, 225, 315, 450, 600, 800, 1000, 1300, 1600, 2000, 2500, 3000], float)
    h, gam, cnt = semivariogram(xy, resid, edges)
    (nug, ps, rg), _ = curve_fit(exp_model, h, gam, p0=[gam[0] / 2, gam[-1] / 2, 800.0],
                                 bounds=([0, 0, 50], [10, 10, 20000]))
    print(f"variogram: nugget {nug:.3f}, partial sill {ps:.3f}, practical range {rg:.0f} m "
          f"(structured share {ps / (nug + ps):.0%})", flush=True)
    cov = cov_fn(nug, ps, rg)

    rk = np.empty_like(y)
    for k, (tr, te) in enumerate(split):
        inner = np.empty(len(tr))
        for itr, ite in GroupKFold(n_splits=folds).split(X[tr], y[tr], g[tr]):
            inner[ite] = fit(tr[itr]).predict(X[tr][ite])
        r_tr = y[tr] - inner
        rk[te] = pred[te] + krige(xy[tr], r_tr, xy[te], cov)
        print(f"fold {k + 1}/{folds} done", flush=True)
    with_k = {"r2": round(float(r2_score(y, rk)), 4), "mae_c": round(float(mean_absolute_error(y, rk)), 4)}
    # Where kriging can help at all: held-out blocks within 300 m of a training block.
    d_near = np.empty(len(y))
    for tr, te in split:
        d_near[te] = cKDTree(xy[tr]).query(xy[te])[0]
    near = d_near <= 300
    edge = {"blocks": int(near.sum()),
            "r2": round(float(r2_score(y[near], pred[near])), 4),
            "r2_kriged": round(float(r2_score(y[near], rk[near])), 4)}
    print(f"regression-kriging R2 {with_k['r2']} MAE {with_k['mae_c']}; near tile edges {edge}", flush=True)

    OUT.write_text(json.dumps({
        "model": "EnMAP heat model v3 (app), 1 km tile spatial CV",
        "blocks": int(len(y)), "folds": folds, "tileM": TILE_M,
        "heldOut": base,
        "moransI": {"I": round(mi, 4), "z": round(mz, 1), "neighbourMaxM": 130},
        "variogram": {"model": "exponential", "nugget": round(float(nug), 4), "partialSill": round(float(ps), 4),
                      "practicalRangeM": round(float(rg), 0), "structuredShare": round(float(ps / (nug + ps)), 3),
                      "lagM": [round(float(v), 0) for v in h], "gamma": [round(float(v), 4) for v in gam],
                      "pairs": cnt},
        "regressionKriging": {**with_k, "neighbours": NEIGHBOURS, "nearEdge300m": edge},
        "note": ("Diagnostic only: plans change surfaces, not location, so a kriged location term changes no plan "
                 "result. Inner-CV residuals are used for kriging, so the gain is honest."),
    }, indent=1), encoding="utf-8")
    print(f"wrote {OUT}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
