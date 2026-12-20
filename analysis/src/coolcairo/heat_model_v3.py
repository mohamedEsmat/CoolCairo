"""Heat model v3 (app v1.9; course check row 74, 16 Dec 2026).

Heat model v2 (enmap_materials) is a straight-line model of a block's own EnMAP fractions, roof
cover, height and three SWIR band depths (all through the 100 m thermal footprint): held-out
R2 0.52 on 1 km tiles in Cairo. v3 keeps those inputs and adds three things:

  neighbour rings  the mean v2 inputs of the blocks whose centres lie 0-150, 150-300 and
                   300-500 m away (all blocks with inputs, including desert and open land). Only
                   the neighbours' surfaces are used, never their temperature, so a what-if plan
                   that changes surfaces also changes its neighbours' rings.
  context          terrain height (Copernicus DEM GLO-30), height relative to the blocks within
                   2 km, and distance to the nearest open-desert block. No plan changes these.
  smooth model     an additive boosted model (scikit-learn HistGradientBoosting with no
                   interactions: one smooth curve per input, like a GAM / EBM), with fixed
                   directions where physics is clear: more vegetation or shade never warms.

App v1.10 (row 75a) adds a fourth: the share of each block in cast shadow at the Landsat overpass
(building heights from Open Buildings 2.5D at 4 m, the scenes' median sun angle), as an own input
with its rings. No plan changes it. Where a city has no 4 m heights it is 0 everywhere (constant:
the model ignores it). Cairo: R2 0.70 -> 0.75 (0.71 -> 0.77 with map coordinates also in, so it is
not location in disguise).

Heat model v4 (20 Dec 2026, `enmap_spectrum` in the config) is this model with more own inputs: the
first principal components of the block's whole EnMAP spectrum (enmap_materials.v3_design), with
their rings. A plan moves them by area x (new material's spectrum - old one's), exact because a
mixed pixel's spectrum is the area-weighted mean. Cairo: R2 0.75 -> 0.81, and closer to the real
2016-18 -> 2023-25 changes than v3 (check_spectral_model.py).

Cairo v1.9, held-out 1 km tiles: R2 0.52 -> 0.70, mean error 0.97 -> 0.73 C. Against real
2016-18 -> 2023-25 Landsat changes (row 74b) v3 no longer over-states desert -> built (v2 -2.2 C
predicted vs -0.95 measured; v3 -0.5) and gets greening right (-0.99 vs -0.87).

Street trees (asphalt -> vegetation) and pocket parks (sand -> vegetation) are measured on the
model by converting a small share of every eligible training block (band depths move with the
surface, from the library spectra) and predicting the change, per unit of block area converted:
  weak     the treated block only (its neighbours' rings held)
  central  the hottest third of eligible blocks converted; the treated blocks and the ring of
           adjacent blocks (0-150 m) follow the change, summed over all blocks
  strong   the same with all three rings following (the full spread)
The weak and strong ends are the 95th / 5th percentiles of a spatial bootstrap (1 km tiles
resampled with replacement). The past-change test removes the area-wide change of each place,
so it supports the treated block and its near differences; the wider spread stays the strong end.
"""

from __future__ import annotations

from dataclasses import dataclass

import numpy as np
import pandas as pd
from scipy import sparse
from scipy.spatial import cKDTree

RINGS_M: tuple[tuple[int, int], ...] = ((0, 150), (150, 300), (300, 500))
CONTEXT = ["elevation_m", "rel_elev_m", "dist_desert_m"]
REL_ELEV_RADIUS_M = 2000.0
DESERT_SAND_MIN = 0.6     # open-desert block: EnMAP sand fraction at least this ...
DESERT_ROOF_MAX = 0.02    # ... and roof cover below this
STEP = 0.10               # share of block area converted when measuring an effect
MIN_FROM = 0.15           # eligible block: at least this share of the surface being converted
TARGET_SHARE = 1 / 3      # central / strong: the hottest third of eligible blocks
# App v1.10 (master list 2.6, 2.9): a city whose effect rests on fewer than MIN_ELIGIBLE blocks
# borrows Cairo's; no street-tree or park effect goes beyond EFFECT_CAP_C per unit area (Cairo's
# strongest bootstrap end is about -9.3; Dubai's 23-block estimate was -14.6).
MIN_ELIGIBLE = 100
EFFECT_CAP_C = -10.0
BOOTSTRAP_DRAWS = 30
BOOTSTRAP_SEED = 20261216


def ring_name(ring: tuple[int, int], col: str) -> str:
    return f"r{ring[0]}-{ring[1]} {col}"


@dataclass
class Rings:
    """Row-normalised neighbour matrices, one per ring. A block with no neighbour in a ring takes
    its own value there."""

    ops: list[sparse.csr_matrix]

    @classmethod
    def from_xy(cls, xy: np.ndarray) -> "Rings":
        tree = cKDTree(xy)
        n = len(xy)
        ops = []
        for lo, hi in RINGS_M:
            pairs = tree.query_pairs(hi, output_type="ndarray")
            d = np.hypot(*(xy[pairs[:, 0]] - xy[pairs[:, 1]]).T)
            pairs = pairs[d > lo]
            i = np.concatenate([pairs[:, 0], pairs[:, 1]])
            j = np.concatenate([pairs[:, 1], pairs[:, 0]])
            m = sparse.csr_matrix((np.ones(len(i)), (i, j)), shape=(n, n))
            deg = np.asarray(m.sum(axis=1)).ravel()
            lonely = deg == 0
            m = m + sparse.csr_matrix((lonely.astype(float), (np.arange(n), np.arange(n))),
                                      shape=(n, n))
            deg = np.where(lonely, 1.0, deg)
            ops.append(sparse.diags(1.0 / deg) @ m)
        return cls([o.tocsr() for o in ops])

    def apply(self, values: np.ndarray) -> np.ndarray:
        """Ring means of every column of `values` (n x k) -> n x (k x rings), ring-major."""
        return np.hstack([op @ values for op in self.ops])


def ring_columns(cols: list[str]) -> list[str]:
    return [ring_name(r, c) for r in RINGS_M for c in cols]


def context_features(xy: np.ndarray, elevation_m: np.ndarray, sand: np.ndarray,
                     roof: np.ndarray) -> pd.DataFrame:
    """Context inputs from block centres, block elevation, EnMAP sand fraction and roof cover."""
    tree = cKDTree(xy)
    nb = tree.query_ball_point(xy, REL_ELEV_RADIUS_M)
    rel = elevation_m - np.array([np.nanmean(elevation_m[k]) for k in nb])
    desert = (sand >= DESERT_SAND_MIN) & (roof < DESERT_ROOF_MAX)
    # No open-desert block in the area (e.g. Dubai's district): every block counts as far from it,
    # the span of the area, so the input is constant and adds nothing.
    span = float(np.hypot(*(xy.max(axis=0) - xy.min(axis=0))))
    dist = cKDTree(xy[desert]).query(xy)[0] if desert.any() else np.full(len(xy), span)
    return pd.DataFrame({"elevation_m": elevation_m, "rel_elev_m": rel, "dist_desert_m": dist})


SHADOW = "shadow_share"


def shadow_share(heights, sun_elevation: float, sun_azimuth: float, x: np.ndarray, y: np.ndarray,
                 block_size: float) -> np.ndarray:
    """Share of each block (centres x, y) in cast shadow at the given sun, from a regular height
    grid (library.shadow_mask). Blocks outside the grid get 0."""
    from coolcairo import library as lib

    shadow = lib.shadow_mask(heights, sun_elevation, sun_azimuth)
    gx, gy = heights.x.values, heights.y.values
    x0, y1 = x.min() - block_size / 2, y.max() + block_size / 2
    nx = int(round((x.max() - x.min()) / block_size)) + 1
    ny = int(round((y.max() - y.min()) / block_size)) + 1
    cols = np.floor((gx - x0) / block_size).astype(int)
    rows = np.floor((y1 - gy) / block_size).astype(int)
    rr, cc = np.meshgrid(rows, cols, indexing="ij")
    ok = (rr >= 0) & (rr < ny) & (cc >= 0) & (cc < nx) & np.isfinite(heights.values)
    idx = rr[ok] * nx + cc[ok]
    total = np.bincount(idx, weights=shadow[ok].astype(float), minlength=nx * ny)
    count = np.bincount(idx, minlength=nx * ny)
    share = np.divide(total, count, out=np.zeros(nx * ny), where=count > 0)
    br = np.round((y1 - block_size / 2 - y) / block_size).astype(int)
    bc = np.round((x - x0 - block_size / 2) / block_size).astype(int)
    return share[br * nx + bc]


def dem_at_points(crs: str, x: np.ndarray, y: np.ndarray, block_size: float) -> np.ndarray:
    """Mean Copernicus DEM GLO-30 elevation over each block (3 x 3 samples), from the Planetary
    Computer."""
    import planetary_computer
    import pystac_client
    import rasterio
    from pyproj import Transformer

    tf = Transformer.from_crs(crs, "EPSG:4326", always_xy=True)
    offs = np.array([-block_size / 3, 0.0, block_size / 3])
    ox, oy = np.meshgrid(offs, offs)
    px = (x[:, None] + ox.ravel()).ravel()
    py = (y[:, None] + oy.ravel()).ravel()
    lon, lat = tf.transform(px, py)
    cat = pystac_client.Client.open("https://planetarycomputer.microsoft.com/api/stac/v1",
                                    modifier=planetary_computer.sign_inplace)
    items = cat.search(collections=["cop-dem-glo-30"],
                       bbox=[lon.min(), lat.min(), lon.max(), lat.max()]).item_collection()
    elev = np.full(len(px), np.nan)
    for it in items:
        with rasterio.open(it.assets["data"].href) as src:
            b = src.bounds
            m = ((lon >= b.left) & (lon < b.right) & (lat > b.bottom) & (lat <= b.top)
                 & np.isnan(elev))
            if m.any():
                elev[m] = np.array([v[0] for v in src.sample(zip(lon[m], lat[m]))], float)
    return np.nanmean(elev.reshape(len(x), 9), axis=1)


def make_model(cols: list[str], decreasing: tuple[str, ...]):
    """The additive boosted model: one curve per input, `decreasing` inputs can only cool."""
    from sklearn.ensemble import HistGradientBoostingRegressor

    return HistGradientBoostingRegressor(
        max_iter=600, learning_rate=0.05, max_leaf_nodes=8, min_samples_leaf=40,
        l2_regularization=1.0,
        monotonic_cst=[-1 if c.split(" ", 1)[-1] in decreasing or c in decreasing else 0
                       for c in cols],
        interaction_cst=[[i] for i in range(len(cols))], random_state=0)


@dataclass
class Design:
    """Everything a v3 prediction needs for all blocks with inputs."""

    base: pd.DataFrame          # own inputs (v2 columns), all blocks
    context: pd.DataFrame       # CONTEXT columns, all blocks
    rings: Rings
    train: np.ndarray           # row indices of the training blocks
    y: np.ndarray               # their temperature
    # Per measure ("trees", "parks"): how the inputs that are not fractions (band depths, spectrum
    # components) move per unit of block area converted.
    moves: dict[str, dict[str, float]] | None = None

    @property
    def base_cols(self) -> list[str]:
        return list(self.base.columns)

    @property
    def cols(self) -> list[str]:
        return self.base_cols + ring_columns(self.base_cols) + CONTEXT

    def matrix(self, base: np.ndarray | None = None, ring_from: np.ndarray | None = None,
               ring_mask: list[bool] | None = None) -> np.ndarray:
        """Model matrix. `base` replaces the own inputs; rings are computed from `ring_from`
        (default: the same inputs); `ring_mask` keeps a ring at today's value where False."""
        own = self.base.to_numpy() if base is None else base
        src = own if ring_from is None else ring_from
        k = own.shape[1]
        rings_new = self.rings.apply(src)
        if ring_mask is not None:
            rings_now = self.rings.apply(self.base.to_numpy())
            for r, keep_new in enumerate(ring_mask):
                if not keep_new:
                    rings_new[:, r * k:(r + 1) * k] = rings_now[:, r * k:(r + 1) * k]
        return np.hstack([own, rings_new, self.context.to_numpy()])


def cv_scores(design: Design, decreasing: tuple[str, ...], folds: int,
              tiles_m=(1000, 2000, 3000), xy: np.ndarray | None = None
              ) -> tuple[dict, np.ndarray]:
    """Held-out R2 / MAE on GroupKFold by tile, and the 1 km out-of-fold predictions."""
    from sklearn.metrics import mean_absolute_error, r2_score
    from sklearn.model_selection import GroupKFold

    X = design.matrix()[design.train]
    y = design.y
    scores, pred1 = {}, None
    for t in tiles_m:
        g = (np.floor(xy[:, 0] / t).astype(int) * 100_000 + np.floor(xy[:, 1] / t).astype(int))
        pred = np.empty_like(y)
        for tr, te in GroupKFold(n_splits=folds).split(X, y, g):
            pred[te] = make_model(design.cols, decreasing).fit(X[tr], y[tr]).predict(X[te])
        scores[str(t)] = {"r2": round(float(r2_score(y, pred)), 4),
                          "mae_c": round(float(mean_absolute_error(y, pred)), 4)}
        if t == tiles_m[0]:
            pred1 = pred
    return scores, pred1


def conversion_effects(model, design: Design, frm_col: str | None, frm_level: np.ndarray,
                       veg_col: str, depth_cols: list[str], depth_delta: dict[str, float],
                       lst_all: np.ndarray) -> dict[str, float]:
    """Per unit of block area converted from `frm_col` (None: the reference class, sand) to
    vegetation: direct / adjacent / full spread (module docstring)."""
    cols = design.base_cols
    now = design.base.to_numpy()
    elig = np.zeros(len(now), bool)
    elig[design.train] = frm_level[design.train] >= MIN_FROM
    new = now.copy()
    if frm_col is not None:
        new[elig, cols.index(frm_col)] -= STEP
    new[elig, cols.index(veg_col)] += STEP
    for d in depth_cols:
        new[elig, cols.index(d)] += STEP * depth_delta[d]
    p0 = model.predict(design.matrix())
    direct = model.predict(design.matrix(base=new, ring_from=now))
    out = {"direct": float(np.mean((direct - p0)[elig]) / STEP), "eligible": int(elig.sum())}
    ei = np.flatnonzero(elig)
    hot = np.zeros(len(now), bool)
    hot[ei[np.argsort(-lst_all[ei])[: int(len(ei) * TARGET_SHARE)]]] = True
    third = now.copy()
    third[hot] = new[hot]
    tr = design.train
    adj = model.predict(design.matrix(base=third, ring_mask=[True, False, False]))
    full = model.predict(design.matrix(base=third))
    area = hot.sum() * STEP
    out["adjacent"] = float((adj - p0)[tr].sum() / area)
    out["full"] = float((full - p0)[tr].sum() / area)
    out["treated_blocks"] = int(hot.sum())
    return out


def dissimilarity(X_train: np.ndarray, xy_train: np.ndarray, X_new: np.ndarray,
                  folds: int, tile_m: float = 1000.0) -> tuple[float, np.ndarray]:
    """Area of applicability (Meyer & Pebesma 2021): dissimilarity index of new input vectors and
    the threshold beyond which the model is extrapolating.

    Inputs are standardised with the training mean and s.d. DI = distance to the nearest
    training block / mean nearest-neighbour distance within the training blocks. The threshold
    is the largest cross-validated DI of the training blocks (each against the blocks outside its
    own 1 km fold) that is not a box-plot outlier (above Q3 + 1.5 IQR).
    Returns (threshold, DI of X_new).
    """
    from sklearn.model_selection import GroupKFold

    mu, sd = X_train.mean(axis=0), X_train.std(axis=0)
    sd[sd == 0] = 1.0
    Z, Zn = (X_train - mu) / sd, (X_new - mu) / sd
    dbar = float(np.mean(cKDTree(Z).query(Z, k=2)[0][:, 1]))
    g = np.floor(xy_train[:, 0] / tile_m).astype(int) * 100_000 + \
        np.floor(xy_train[:, 1] / tile_m).astype(int)
    di_cv = np.empty(len(Z))
    for tr, te in GroupKFold(n_splits=folds).split(Z, groups=g):
        di_cv[te] = cKDTree(Z[tr]).query(Z[te])[0] / dbar
    q1, q3 = np.percentile(di_cv, [25, 75])
    threshold = float(di_cv[di_cv <= q3 + 1.5 * (q3 - q1)].max())
    return threshold, cKDTree(Z).query(Zn)[0] / dbar
