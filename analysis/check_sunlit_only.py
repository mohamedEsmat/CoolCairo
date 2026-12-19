"""Sunlit-only test, suggested by the UN review jury (10 Dec 2026): does building shade change
CoolCairo's materials map or heat model if shaded pixels are thrown away?

Building shadows are modelled at 4 m (Open Buildings 2.5D heights) for the sun at the EnMAP scene
and at the Landsat summer overpass. Three comparisons, against the app's model (all pixels):

  pixels     EnMAP pixels with more than a given share of modelled shadow are dropped before the
             materials and band depths are averaged into blocks. The rest is the app's model.
  random     as many pixels dropped in each 300 m square, picked at random instead of by shade:
             what losing pixels costs by itself.
  blocks     only the blocks with little shadow at the Landsat pass train and test the model.

Every version is scored on the same blocks, hidden in the same 1 km tiles. The street-tree and
pocket-park effects, which the app's plans rest on, are measured again on each version.

Limits: the heights are modelled (Open Buildings 2.5D), tree shade is not in them, and Landsat's
100 m temperature cannot be split into sunlit and shaded parts, so the target keeps its shade.

Writes results/sunlit_only.json. Run from analysis/: uv run python check_sunlit_only.py
"""

from __future__ import annotations

import json

import numpy as np
import pandas as pd
import xarray as xr
from sklearn.metrics import mean_absolute_error, r2_score
from sklearn.model_selection import GroupKFold

from coolcairo import enmap_materials as em
from coolcairo import heat_model_v3 as v3
from coolcairo import library as lib
from coolcairo.config import REPO_ROOT, load_config
from coolcairo.enmap_materials import V3_DECREASING, city_endmembers, v3_design
from coolcairo.model import training_rows
from coolcairo.pipeline import build_blocks, load_enmap, load_open_buildings_heights
from make_library_candidates import sun_angles

OUT = REPO_ROOT / "results" / "sunlit_only.json"
LIMITS = (0.10, 0.05, 0.02)  # largest share of modelled shadow in a 30 m pixel that is kept
BLOCK_LIMIT = 0.02  # the same for whole blocks at the Landsat overpass
DRAWS = 3


def main() -> int:
    cfg = load_config()
    blocks, _, _ = build_blocks(cfg)
    train = training_rows(blocks, cfg["min_building_coverage"])
    refl = load_enmap(cfg)
    endmembers, _, _ = city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
    elev, azim = sun_angles(refl.attrs.get("scene") or em.enmap.scene_ids()[0])
    heights = load_open_buildings_heights(cfg)
    shadow = lib.to_pixels(lib.shadow_mask(heights, elev, azim).astype(float), heights, refl)
    shadow = np.nan_to_num(shadow)

    # The unmixing is the slow part and is the same per pixel in every version: do it once.
    half = cfg.block_size / 2
    sub = refl.sel(
        x=slice(blocks.x.min() - half, blocks.x.max() + half),
        y=slice(blocks.y.max() + half, blocks.y.min() - half),
    )
    frac, rmse = lib.fcls(sub, endmembers)
    shade_px = (
        xr.DataArray(shadow, dims=("y", "x"), coords={"y": refl.y, "x": refl.x})
        .sel(x=sub.x, y=sub.y)
        .values
    )
    depths = {k: lib.band_depth(sub, *v) for k, v in lib.ABSORPTIONS.items()}
    blur, real_fcls, real_depth = em._nan_blur, lib.fcls, lib.band_depth

    def design_with(keep: np.ndarray) -> tuple:
        """The app's own v3 design, with the dropped pixels empty before the footprint blur.
        A dropped pixel takes the mean of the kept ones around it; far from any, it stays empty."""

        def sunlit_blur(a: np.ndarray, sigma: float) -> np.ndarray:
            from scipy import ndimage

            ok = np.isfinite(a) & keep
            num = ndimage.gaussian_filter(np.where(ok, a, 0.0), sigma, mode="nearest")
            den = ndimage.gaussian_filter(ok.astype(float), sigma, mode="nearest")
            return np.where(np.isfinite(a) & (den > 0.05), num / np.maximum(den, 1e-9), np.nan)

        by_spec = {tuple(v): depths[k] for k, v in lib.ABSORPTIONS.items()}
        em._nan_blur = sunlit_blur
        lib.fcls = lambda *_a, **_k: (frac, rmse)
        lib.band_depth = lambda cube, *v: (
            by_spec[tuple(v)] if cube.sizes == sub.sizes else real_depth(cube, *v)
        )
        try:
            return v3_design(cfg, refl, endmembers, train, blocks)
        finally:
            em._nan_blur, lib.fcls, lib.band_depth = blur, real_fcls, real_depth

    rng = np.random.default_rng(20261220)
    n_px = shade_px.size
    keeps = {"all pixels (the app)": np.ones(shade_px.shape, bool)}
    for lim in LIMITS:
        keeps[f"sunlit, shadow <= {lim:.0%}"] = shade_px <= lim
    for lim in LIMITS[1:]:
        # As many pixels dropped in each 300 m square, at random: same gaps, no shade rule.
        lost = shade_px > lim
        cell = (np.arange(lost.shape[0]) // 10)[:, None] * 10_000 + np.arange(lost.shape[1]) // 10
        share = pd.Series(lost.ravel()).groupby(cell.ravel()).transform("mean").to_numpy()
        for k in range(DRAWS):
            keeps[f"random, as many as {lim:.0%} #{k + 1}"] = (rng.random(n_px) >= share).reshape(
                lost.shape
            )
    designs = {}
    for name, keep in keeps.items():
        designs[name] = design_with(keep)
        print(f"{name}: {keep.mean():.1%} of pixels kept", flush=True)

    # Score every version on the same blocks.
    common = None
    for d, pool in designs.values():
        keys = pd.MultiIndex.from_frame(pool.loc[d.train, ["x", "y"]])
        common = keys if common is None else common.intersection(keys)
    print(f"{len(common)} common blocks", flush=True)
    folds = cfg["cv_folds"]
    landsat = designs["all pixels (the app)"][1].set_index(["x", "y"])[v3.SHADOW].loc[common]
    block_sunlit = landsat.to_numpy() <= BLOCK_LIMIT

    def score(
        d: v3.Design, pool: pd.DataFrame, subset: np.ndarray | None = None
    ) -> tuple[dict, dict]:
        keys = pd.MultiIndex.from_frame(pool.loc[d.train, ["x", "y"]])
        at = keys.get_indexer(common)
        x, y = d.matrix()[d.train][at], d.y[at]
        xy = pool[["x", "y"]].to_numpy()[d.train][at]
        g = np.floor(xy[:, 0] / 1000).astype(int) * 100_000 + np.floor(xy[:, 1] / 1000).astype(int)
        fit_on = np.ones(len(y), bool) if subset is None else subset
        pred = np.full(len(y), np.nan)
        for tr, te in GroupKFold(n_splits=folds).split(x, y, g):
            tr = tr[fit_on[tr]]
            pred[te] = v3.make_model(d.cols, V3_DECREASING).fit(x[tr], y[tr]).predict(x[te])

        def s(m: np.ndarray) -> dict:
            return {
                "r2": round(float(r2_score(y[m], pred[m])), 4),
                "mae_c": round(float(mean_absolute_error(y[m], pred[m])), 4),
                "blocks": int(m.sum()),
            }

        tr_all = np.arange(len(y))[fit_on]
        model = v3.make_model(d.cols, V3_DECREASING).fit(x[tr_all], y[tr_all])
        veg = f"enmap: {lib.VEGETATION}"
        eff = {}
        for what, cls in (("trees", lib.ASPHALT), ("parks", lib.SAND)):
            e = v3.conversion_effects(
                model,
                d,
                None if cls == lib.SAND else f"enmap: {cls}",
                pool[f"enmap: {cls}"].to_numpy(),
                veg,
                em.DEPTHS,
                em.depth_contrast(endmembers, lib.VEGETATION, cls),
                pool.lst_c.to_numpy(),
            )
            eff[what] = round(e["adjacent"], 3)
        return {
            "all": s(np.ones(len(y), bool)),
            "sunlit blocks": s(block_sunlit),
            "shaded blocks": s(~block_sunlit),
        }, eff

    app, app_pool = designs["all pixels (the app)"]
    base_tab = app_pool.set_index(["x", "y"]).loc[common]
    classes = list(endmembers.columns)
    out = {}
    for name, (d, pool) in designs.items():
        sc, eff = score(d, pool)
        tab = pool.set_index(["x", "y"]).loc[common]
        shift = {
            c: {
                "mean": round(float((tab[f"enmap: {c}"] - base_tab[f"enmap: {c}"]).mean()), 4),
                "typical": round(
                    float((tab[f"enmap: {c}"] - base_tab[f"enmap: {c}"]).abs().mean()), 4
                ),
            }
            for c in classes
        }
        same = float(
            (
                tab[[f"enmap: {c}" for c in classes if c != em.SHADE]].idxmax(axis=1)
                == base_tab[[f"enmap: {c}" for c in classes if c != em.SHADE]].idxmax(axis=1)
            ).mean()
        )
        out[name] = {
            "pixels_kept": round(float(keeps[name].mean()), 4),
            "scores": sc,
            "effects_c": eff,
            "share_change": shift,
            "same_main_material": round(same, 4),
        }
        print(name, sc, eff, f"same main material {same:.1%}", flush=True)
    sc, eff = score(app, app_pool, block_sunlit)
    out["sunlit blocks only (training)"] = {"scores": sc, "effects_c": eff}
    print("trained on sunlit blocks only", sc, eff, flush=True)

    OUT.write_text(
        json.dumps(
            {
                "scene_sun": {"elevation_deg": round(elev, 2), "azimuth_deg": round(azim, 2)},
                "landsat_sun": dict(
                    zip(("elevation_deg", "azimuth_deg"), em.landsat_sun(cfg), strict=True)
                ),
                "pixel_shadow": {
                    "mean": round(float(shade_px.mean()), 4),
                    **{
                        f"over_{lim:.0%}": round(float((shade_px > lim).mean()), 4)
                        for lim in LIMITS
                    },
                },
                "block_shadow_limit": BLOCK_LIMIT,
                "sunlit_blocks": int(block_sunlit.sum()),
                "common_blocks": int(len(common)),
                "versions": out,
            },
            indent=1,
        ),
        encoding="utf-8",
    )
    print(f"wrote {OUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
