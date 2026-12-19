"""Can the heat model score a development that is not built yet? (Plan Review service, 19 Dec 2026)

Test on places that were empty in 2016 and are built today (Google Open Buildings 2.5D Temporal):
each new development is hidden from the model, with every training block within BUFFER_M of it, and
its summer heat is predicted from its layout. The prediction is compared with the Landsat summer
temperature measured after it was built.

Inputs used for the prediction:
  full       every input of heat model v3, as measured today
  plan only  what a masterplan states: roof, road and green shares, building height, shadow and the
             surroundings. The three SWIR band depths are dropped (a drawing has no spectrum).
  same plan  the plan-only model, but every development gets the average built block's layout, so
             only its location and surroundings are left. If this did as well as "plan only", the
             score would be about the site and not the design.
  baseline   no model: every development gets the mean temperature of the training blocks

Limits: the as-built surfaces seen by satellite stand in for the drawing, so errors in reading a
real drawing, and changes made while building, are not included.

Area: east Cairo with the EnMAP heat model, or any area whose config says `enmap: false` with the
Sentinel-2 one ("plan only" then leaves out GHSL's built-up share, a 2020 satellite map). New
Cairo (19 Dec 2026): COOLCAIRO_CONFIG / COOLCAIRO_DATA_DIR = data/user/newcairo(/aoi.yaml).

Writes results/plan_review_test[_<data folder>].json.
Run from analysis/: uv run python check_plan_review.py
"""

from __future__ import annotations

import argparse
import json

import numpy as np
import xarray as xr
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
from scipy.spatial import cKDTree
from scipy.stats import spearmanr
from sklearn.metrics import mean_absolute_error, r2_score

from coolcairo import heat_model_s2
from coolcairo import heat_model_v3 as v3
from coolcairo.config import DATA_DIR, REPO_ROOT, load_config
from coolcairo.enmap_materials import DEPTHS, V3_DECREASING, city_endmembers, v3_design
from coolcairo.model import training_rows
from coolcairo.pipeline import build_blocks, load_enmap

OUT = (
    REPO_ROOT
    / "results"
    / (
        "plan_review_test.json"
        if DATA_DIR.name == "data"
        else f"plan_review_test_{DATA_DIR.name}.json"
    )
)
EMPTY_MAX = 0.03  # built share in 2016 below this: empty
BUILT_MIN = 0.10  # built share in 2023 at least this: built
MIN_BLOCKS = 8  # smallest development kept (8 blocks = 6.5 ha)
# Inputs no drawing states: the SWIR band depths, and GHSL's built-up map (2020, so it misses or
# half-sees compounds built since).
NOT_IN_A_PLAN = (*DEPTHS, "ghsl_built_frac")
BUFFER_M = 500.0  # training blocks this close to a development are hidden too


def built_share(year: int, xy: np.ndarray, size: float, presence_min: float) -> np.ndarray:
    """Share of each block covered by buildings in `year`."""
    d = xr.open_dataarray(DATA_DIR / f"ob_presence_{year}_4m.nc")
    half = size / 2
    built = np.where(
        d.values < 0, np.nan, d.values / 1000.0 >= presence_min
    )  # cached as thousandths
    gx, gy = d.x.values, d.y.values
    out = np.full(len(xy), np.nan)
    for i, (x, y) in enumerate(xy):
        a = built[np.abs(gy - y) <= half][:, np.abs(gx - x) <= half]
        if a.size:
            out[i] = np.nanmean(a)
    return out


def scores(y: np.ndarray, p: np.ndarray) -> dict:
    return {
        "r2": round(float(r2_score(y, p)), 3),
        "mae_c": round(float(mean_absolute_error(y, p)), 3),
        "bias_c": round(float(np.mean(p - y)), 3),
    }


def developments(xy: np.ndarray, new: np.ndarray, size: float) -> list[np.ndarray]:
    """Groups of touching new blocks (row numbers `new`) of at least MIN_BLOCKS blocks."""
    pairs = cKDTree(xy[new]).query_pairs(size * 1.5, output_type="ndarray")
    g = coo_matrix((np.ones(len(pairs)), (pairs[:, 0], pairs[:, 1])), shape=(len(new), len(new)))
    _, lab = connected_components(g, directed=False)
    return [new[lab == k] for k in np.unique(lab) if (lab == k).sum() >= MIN_BLOCKS]


def main() -> int:
    ap = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    ap.add_argument(
        "--built-min",
        type=float,
        default=BUILT_MIN,
        help="built share in 2023 that counts as built; a value other than the default "
        "is a sensitivity check, saved under its own name",
    )
    built_min = ap.parse_args().built_min
    path = OUT if built_min == BUILT_MIN else OUT.with_stem(f"{OUT.stem}_built{built_min:g}")
    cfg = load_config()
    blocks, _, _ = build_blocks(cfg)
    if cfg.raw.get("enmap", True):
        train = training_rows(blocks, cfg["min_building_coverage"])
        refl = load_enmap(cfg)
        endmembers, _, _ = city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
        design, pool = v3_design(cfg, refl, endmembers, train, blocks)
        cooling = V3_DECREASING
    else:
        design, pool = heat_model_s2.design(cfg, blocks)
        cooling = heat_model_s2.DECREASING
    xy = pool[["x", "y"]].to_numpy()
    lst = pool.lst_c.to_numpy()
    pmin = cfg["growth"]["presence_min"]
    before = built_share(2016, xy, cfg.block_size, pmin)
    after = built_share(2023, xy, cfg.block_size, pmin)
    new = np.flatnonzero((before < EMPTY_MAX) & (after >= built_min))

    devs = developments(xy, new, cfg.block_size)
    print(f"{len(new)} blocks built since 2016, {len(devs)} developments of {MIN_BLOCKS}+ blocks")

    X = design.matrix()
    cols = design.cols
    keep = {
        "full": np.arange(len(cols)),
        "plan only": np.array([i for i, c in enumerate(cols) if not c.endswith(NOT_IN_A_PLAN)]),
    }
    pred = {k: np.full(len(pool), np.nan) for k in [*keep, "same plan", "baseline"]}
    for d in devs:
        far = cKDTree(xy[d]).query(xy[design.train])[0] > BUFFER_M
        tr = design.train[far]
        for name, ci in keep.items():
            m = v3.make_model([cols[i] for i in ci], cooling).fit(X[tr][:, ci], lst[tr])
            pred[name][d] = m.predict(X[d][:, ci])
            if name == "plan only":
                base = design.base.to_numpy().copy()
                base[d] = base[tr].mean(axis=0)
                pred["same plan"][d] = m.predict(design.matrix(base=base)[d][:, ci])
        pred["baseline"][d] = lst[tr].mean()

    allb = np.concatenate(devs)
    mean = {k: np.array([np.mean(p[d]) for d in devs]) for k, p in pred.items()}
    real = np.array([lst[d].mean() for d in devs])
    out = {
        "definition": {
            "empty_2016_max": EMPTY_MAX,
            "built_2023_min": built_min,
            "min_blocks": MIN_BLOCKS,
            "buffer_m": BUFFER_M,
        },
        "developments": len(devs),
        "blocks": int(len(allb)),
        "by_block": {},
        "by_development": {},
    }
    ii, jj = np.triu_indices(len(devs), 1)
    clear = np.abs(real[ii] - real[jj]) >= 1.0
    for k in pred:
        out["by_block"][k] = scores(lst[allb], pred[k][allb])
        r = scores(real, mean[k])
        if k != "baseline":
            rho = spearmanr(real, mean[k])
            right = np.sign(real[ii] - real[jj]) == np.sign(mean[k][ii] - mean[k][jj])
            r |= {
                "rank_correlation": round(float(rho.statistic), 3),
                "p": round(float(rho.pvalue), 5),
                "pairs_1c_apart": int(clear.sum()),
                "pairs_ranked_right": round(float(right[clear].mean()), 3),
            }
            inside = [spearmanr(lst[d], pred[k][d]).statistic for d in devs if len(d) >= 15]
            r["inside_median_rank_corr"] = round(float(np.median(inside)), 3)
            r["inside_developments"] = len(inside)
        out["by_development"][k] = r
    # Design effect: measured minus the same-plan prediction, against what the layout adds.
    gain, meas = mean["plan only"] - mean["same plan"], real - mean["same plan"]
    s = spearmanr(gain, meas)
    out["design_effect"] = {
        "rank_correlation": round(float(s.statistic), 3),
        "p": round(float(s.pvalue), 5),
        "layout_moves_score_c": [round(float(v), 2) for v in (gain.min(), gain.max())],
    }
    gb, mb = (pred["plan only"] - pred["same plan"])[allb], (lst - pred["same plan"])[allb]
    out["design_effect"]["by_block_rank_correlation"] = round(float(spearmanr(gb, mb).statistic), 3)
    out["list"] = [
        {
            "x": round(float(xy[d, 0].mean())),
            "y": round(float(xy[d, 1].mean())),
            "blocks": int(len(d)),
            "measured_c": round(float(real[i]), 2),
            "plan_only_c": round(float(mean["plan only"][i]), 2),
        }
        for i, d in enumerate(devs)
    ]
    path.write_text(json.dumps(out, indent=1), encoding="utf-8")
    print(json.dumps({k: v for k, v in out.items() if k != "list"}, indent=1))
    for r in out["list"]:
        print(r)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
