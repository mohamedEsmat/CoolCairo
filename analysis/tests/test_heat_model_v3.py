"""Heat model v3 building blocks (heat_model_v3): neighbour rings, context inputs, effects."""

import numpy as np
import pandas as pd
import pytest

from coolcairo import heat_model_v3 as v3


def grid(n: int, step: float = 90.0) -> np.ndarray:
    xs, ys = np.meshgrid(np.arange(n) * step, np.arange(n) * step)
    return np.column_stack([xs.ravel(), ys.ravel()])


def test_rings_average_the_right_neighbours():
    xy = grid(9)
    rings = v3.Rings.from_xy(xy)
    centre = 4 * 9 + 4
    vals = np.zeros((len(xy), 1))
    vals[centre - 1] = 8.0  # west neighbour, 90 m: first ring (0-150 m) of the centre
    out = rings.apply(vals)
    # the centre's first ring holds its 8 neighbours at 90 and 127 m: mean 8 / 8 = 1
    assert out[centre, 0] == pytest.approx(1.0)
    # 90 m is not in the 150-300 m ring
    assert out[centre, 1] == pytest.approx(0.0)
    # a block 270 m east of that neighbour sees it in its second ring
    assert out[centre - 1 + 3, 1] > 0


def test_lonely_block_takes_its_own_value():
    xy = np.array([[0.0, 0.0], [10_000.0, 0.0]])
    out = v3.Rings.from_xy(xy).apply(np.array([[3.0], [5.0]]))
    assert out[:, 0].tolist() == [3.0, 5.0]


def test_context_features():
    xy = grid(5)
    elev = np.arange(len(xy), dtype=float)
    sand = np.zeros(len(xy))
    sand[0] = 0.9
    roof = np.full(len(xy), 0.3)
    roof[0] = 0.0
    ctx = v3.context_features(xy, elev, sand, roof)
    assert ctx.dist_desert_m[0] == 0.0
    assert ctx.dist_desert_m[1] == pytest.approx(90.0)
    assert ctx.rel_elev_m.mean() == pytest.approx(0.0, abs=1e-9)


class Linear:
    """A stand-in model: temperature = own vegetation x a + first-ring vegetation x b."""

    def __init__(self, a: float, b: float, ncols: int):
        self.a, self.b, self.ncols = a, b, ncols

    def predict(self, X):
        k = self.ncols
        return self.a * X[:, 0] + self.b * X[:, k]


def test_conversion_effects_direct_adjacent_full():
    xy = grid(12)
    n = len(xy)
    base = pd.DataFrame({"veg": np.full(n, 0.1), "asphalt": np.full(n, 0.5)})
    ctx = pd.DataFrame({c: np.zeros(n) for c in v3.CONTEXT})
    d = v3.Design(base=base, context=ctx, rings=v3.Rings.from_xy(xy), train=np.arange(n),
                  y=np.zeros(n))
    model = Linear(-4.0, -2.0, ncols=2)
    e = v3.conversion_effects(model, d, "asphalt", base.asphalt.to_numpy(), "veg", [], {},
                              lst_all=np.arange(n, dtype=float))
    assert e["direct"] == pytest.approx(-4.0)
    # the first ring adds cooling to the neighbours: adjacent is stronger than direct; with only
    # the first ring in the model, the full spread equals the adjacent one
    assert e["adjacent"] < e["direct"]
    assert e["full"] == pytest.approx(e["adjacent"])
    assert e["treated_blocks"] == n // 3


def test_make_model_monotone_columns():
    m = v3.make_model(["enmap: Vegetation", "r0-150 enmap: Vegetation", "roof_frac"],
                      ("enmap: Vegetation",))
    assert list(m.monotonic_cst) == [-1, -1, 0]


def test_dissimilarity_flags_inputs_far_from_training():
    rng = np.random.default_rng(1)
    X = rng.normal(size=(600, 3))
    xy = rng.uniform(0, 5000, size=(600, 2))
    thr, di = v3.dissimilarity(X, xy, np.array([[0.0, 0.0, 0.0], [8.0, 8.0, 8.0]]), folds=5)
    assert di[0] < thr < di[1]


def test_shadow_share_of_blocks_from_a_tower():
    import xarray as xr
    h = np.zeros((90, 90))
    h[40:50, 40:50] = 30.0                               # 40 m tower block, 1 m grid
    grid = xr.DataArray(h, dims=("y", "x"),
                        coords={"y": np.arange(89.5, 0, -1.0), "x": np.arange(0.5, 90, 1.0)})
    s = v3.shadow_share(grid, 45.0, 90.0, np.array([45.0]), np.array([45.0]), 90.0)
    # Sun in the east at 45 deg: 30 m tall, 10 m wide -> 30 x 10 m2 of shadow west of it.
    assert abs(s[0] - 300 / 8100) < 0.01


def test_heat_model_is_flat_outside_the_training_range():
    rng = np.random.default_rng(2)
    X = rng.uniform(0, 1, size=(500, 2))
    y = -3 * X[:, 0] + X[:, 1] + rng.normal(0, 0.1, 500)
    m = v3.make_model(["enmap: Vegetation", "other"], ("Vegetation",)).fit(X, y)
    edge, beyond = m.predict([[1.0, 0.5], [3.0, 0.5]])
    assert abs(edge - beyond) < 1e-9          # no extrapolation past the largest share seen
