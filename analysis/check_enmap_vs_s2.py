"""Like-for-like test: how much does hyperspectral (EnMAP) add to today's heat model?

The app's two scores, 0.75 with EnMAP and 0.70 with Sentinel-2, are not a fair pair: the
Sentinel-2 model has no shadow input, covers other blocks and skips the 100 m thermal footprint.
Here everything is the same (blocks, hidden tiles, roofs, heights, shadow, terrain, neighbour
rings, footprint smoothing, model settings) and only the surface inputs change:

  none              no surface inputs: roofs, heights, shadow and terrain only
  s2 classes        the app's four Sentinel-2 shares (summer median 2023-25)
  s2 unmixed        real Sentinel-2 unmixed with the same confirmed library as EnMAP
  s2 bands          the six Sentinel-2 band values themselves (B02 B03 B04 B08 B11 B12)
  s2 everything     classes + unmixed + bands: the most Sentinel-2 can offer here
  enmap as s2       the EnMAP scene cut down to Sentinel-2's bands, unmixed the same way
  enmap s2 bands    the same cut-down EnMAP scene as six raw band values
  enmap fractions   the app's EnMAP materials without the SWIR band depths
  enmap app         the app's EnMAP materials with the band depths
  enmap spectrum    20 principal components of the full spectrum (cannot be used for plans)
  both              enmap app + s2 classes

Main comparison: enmap app against the best of the Sentinel-2 versions a plan can use
(s2 classes, s2 unmixed). Second: enmap app against enmap as s2 (same scene, same day, same
method: spectral detail only).

Third, added after a one-split trial run showed the full spectrum well ahead: enmap spectrum
against s2 everything and against enmap s2 bands, under the same rule.

Rule, fixed before the first run. Hyperspectral "adds" if the 95 % range of the R2 difference
(whole 1 km tiles resampled) is above zero, and the difference is also positive with 2 and 3 km
tiles. It is a "useful" gain from 0.02 R2 up.

Each version is scored on REPEATS random ways of dealing the tiles into folds. Distance to open
desert uses each version's own sand; the variant "no desert distance" drops it for all, "block
only" also drops the neighbour rings and terrain, "unsmoothed" skips the footprint smoothing.

Writes results/enmap_vs_s2.json. Run from analysis/: uv run python check_enmap_vs_s2.py
"""

from __future__ import annotations

import json

import numpy as np
import pandas as pd
import xarray as xr
from joblib import Parallel, delayed
from sklearn.decomposition import PCA
from sklearn.metrics import mean_absolute_error

from coolcairo import enmap
from coolcairo import enmap_materials as em
from coolcairo import heat_model_v3 as v3
from coolcairo import library as lib
from coolcairo.blocks import block_mean
from coolcairo.classify import Material
from coolcairo.config import REPO_ROOT, load_config
from coolcairo.model import training_rows
from coolcairo.pipeline import build_blocks, footprint_mask, load_enmap, load_sentinel2

OUT = REPO_ROOT / "results" / "enmap_vs_s2.json"
REPEATS = 10
DRAWS = 2000
SEED = 20261220
BUILDINGS = [*em.BUILDING_FEATURES, v3.SHADOW]
PLAN_S2 = ("s2 classes", "s2 unmixed")


def at_blocks(values: np.ndarray, x: np.ndarray, y: np.ndarray, pool: pd.DataFrame,
              factor: int, smooth: bool) -> np.ndarray:
    """Pixel layer (y, x) -> block means, through the 100 m thermal footprint if `smooth`."""
    size = abs(float(x[1] - x[0]))
    if smooth:
        values = em._nan_blur(values, em.FOOTPRINT_FWHM_M / 2.355 / size)
    da = block_mean(xr.DataArray(values, dims=("y", "x"), coords={"y": y, "x": x}), factor)
    return da.sel(x=xr.DataArray(pool.x), y=xr.DataArray(pool.y), method="nearest",
                  tolerance=1.0).to_numpy()


def predict(x: np.ndarray, y: np.ndarray, cols: list[str], tile: np.ndarray, seed: int,
            folds: int) -> np.ndarray:
    """Held-out predictions with whole tiles dealt at random into folds of similar size."""
    ids, counts = np.unique(tile, return_counts=True)
    order = np.random.default_rng(seed).permutation(len(ids))
    load, fold_of = np.zeros(folds), {}
    for k in order:
        f = int(np.argmin(load))
        fold_of[ids[k]] = f
        load[f] += counts[k]
    fold = np.array([fold_of[t] for t in tile])
    down = (*em.V3_DECREASING, "veg_frac")
    pred = np.empty(len(y))
    for f in range(folds):
        te = fold == f
        pred[te] = v3.make_model(cols, down).fit(x[~te], y[~te]).predict(x[te])
    return pred


def main() -> int:
    cfg = load_config()
    folds = cfg["cv_folds"]
    blocks, material, buildings = build_blocks(cfg)
    train = training_rows(blocks, cfg["min_building_coverage"])
    refl = load_enmap(cfg)
    ends, _, _ = em.city_endmembers(cfg, refl, REPO_ROOT / "docs" / "spectral_library")
    app, pool = em.v3_design(cfg, refl, ends, train, blocks)

    # Pixel layers of every version.
    half = cfg.block_size / 2
    box = dict(x=slice(blocks.x.min() - half, blocks.x.max() + half),
               y=slice(blocks.y.max() + half, blocks.y.min() - half))
    sub = refl.sel(**box)
    names = list(ends.columns)

    def as_bands(ds: xr.Dataset) -> xr.DataArray:
        return ds.to_array("wavelength").transpose("wavelength", "y", "x")

    sim = as_bands(enmap.simulate_sentinel2(sub))
    bands = list(sim.wavelength.values)
    lib_cube = xr.DataArray(ends.to_numpy()[:, :, None], dims=("wavelength", "y", "x"),
                            coords={"wavelength": refl.wavelength.values,
                                    "y": np.arange(len(names)), "x": [0]})
    ends_s2 = pd.DataFrame(as_bands(enmap.simulate_sentinel2(lib_cube)).values[:, :, 0],
                           index=bands, columns=names)
    s2 = load_sentinel2(cfg)
    s2_30 = xr.concat([block_mean(s2[b], 3) for b in bands], "wavelength", join="override")
    s2_30 = s2_30.assign_coords(wavelength=bands).sel(**box)
    print("bands", bands, "| S2 30 m", dict(s2_30.sizes), "| EnMAP", dict(sub.sizes), flush=True)

    f30 = int(round(cfg.block_size / 30))
    layers: dict[str, dict] = {}

    jobs3 = {"enmap fractions": (sub, ends), "enmap as s2": (sim, ends_s2),
             "s2 unmixed": (s2_30, ends_s2)}
    fractions = Parallel(n_jobs=3)(delayed(lib.fcls)(c.load(), e) for c, e in jobs3.values())
    for key, (cube, _), (frac, _rmse) in zip(jobs3, jobs3.values(), fractions, strict=True):
        frac = frac.transpose("endmember", "y", "x").values
        layers[key] = {f"enmap: {n}": (frac[i], cube.x.values, cube.y.values, f30)
                       for i, n in enumerate(names)}
    depths = {k: (lib.band_depth(sub, *v), sub.x.values, sub.y.values, f30)
              for k, v in lib.ABSORPTIONS.items()}
    layers["enmap app"] = {**layers["enmap fractions"], **depths}
    layers["s2 bands"] = {b: (s2_30.sel(wavelength=b).values, s2_30.x.values, s2_30.y.values, f30)
                          for b in bands}
    layers["enmap s2 bands"] = {b: (sim.sel(wavelength=b).values, sim.x.values, sim.y.values, f30)
                                for b in bands}
    # The app's class shares, rebuilt from pixels so they can be smoothed the same way.
    from coolcairo import growth
    from coolcairo.config import geobox_for
    from coolcairo.pipeline import load_presence
    roof10 = footprint_mask(buildings, geobox_for(cfg, "model_aoi", 10)).astype(bool).values
    fill = cfg.raw.get("roof_presence_fill")
    if fill:
        share = growth.built_share_fine(load_presence(cfg, fill["year"]), cfg,
                                        cfg["growth"]["presence_min"])
        roof10 = roof10 | (share.fillna(0).values >= fill["share_min"])
    m10 = material.values
    ok = m10 != Material.NODATA
    masks = {"veg_frac": m10 == Material.VEGETATION,
             "dark_roof_frac": roof10 & (m10 == Material.DARK),
             "dark_ground_frac": ~roof10 & (m10 == Material.DARK),
             "soil_frac": ~roof10 & (m10 == Material.SOIL)}
    layers["s2 classes"] = {k: (np.where(ok, v.astype(float), np.nan), material.x.values,
                                material.y.values, cfg.block_size // 10)
                            for k, v in masks.items()}

    def table(smooth: bool) -> dict[str, pd.DataFrame]:
        out = {k: pd.DataFrame({c: at_blocks(a, gx, gy, pool, f, smooth)
                                for c, (a, gx, gy, f) in v.items()}) for k, v in layers.items()}
        out["s2 everything"] = pd.concat(
            [out["s2 classes"], out["s2 unmixed"].drop(columns=[f"enmap: {lib.SAND}"]),
             out["s2 bands"]], axis=1)
        out["both"] = pd.concat([out["enmap app"], out["s2 classes"]], axis=1)
        cube = np.column_stack([at_blocks(sub.values[i], sub.x.values, sub.y.values, pool, f30,
                                          smooth) for i in range(sub.sizes["wavelength"])])
        good = np.isfinite(cube).all(axis=1)
        pcs = np.full((len(pool), 20), np.nan)
        pcs[good] = PCA(20, random_state=0).fit_transform(cube[good])
        out["enmap spectrum"] = pd.DataFrame(pcs, columns=[f"pc{i + 1}" for i in range(20)])
        out["none"] = pd.DataFrame(index=pool.index)
        return out

    smooth, raw = table(True), table(False)

    # Checks that these are the app's own inputs before anything is compared.
    gap_enmap = max(float(np.nanmax(np.abs(smooth["enmap app"][c] - app.base[c])))
                    for c in app.base.columns if c in smooth["enmap app"])
    gap_s2 = max(float(np.nanmax(np.abs(raw["s2 classes"][c] - pool[c]))) for c in masks)
    print(f"largest gap to the app's inputs: EnMAP {gap_enmap:.2g}, Sentinel-2 {gap_s2:.2g}",
          flush=True)
    assert gap_enmap < 1e-3 and gap_s2 < 1e-3

    xy = pool[["x", "y"]].to_numpy()
    elev = app.context.elevation_m.to_numpy()
    fine = np.ones(len(pool), bool)
    for t in (smooth, raw):
        for d in t.values():
            fine &= d.notna().all(axis=1).to_numpy()
    rows = app.train[fine[app.train]]
    y = pool.lst_c.to_numpy()[rows]
    print(f"{len(rows)} of {len(app.train)} training blocks have every input", flush=True)

    def matrix(name: str, surf: pd.DataFrame, variant: str) -> tuple[np.ndarray, list[str]]:
        sand_of = {"s2 classes": "s2 classes", "s2 bands": "s2 classes",
                   "s2 everything": "s2 unmixed", "enmap s2 bands": "enmap as s2",
                   "enmap spectrum": "enmap app", "both": "enmap app"}.get(name, name)
        base = pd.concat([surf.drop(columns=[f"enmap: {lib.SAND}"], errors="ignore"),
                          app.base[BUILDINGS]], axis=1).fillna(0.0)
        x, cols = base.to_numpy(), list(base.columns)
        if variant == "block only":
            return x[rows], cols
        x, cols = np.hstack([x, app.rings.apply(x)]), cols + v3.ring_columns(cols)
        ctx = ["elevation_m", "rel_elev_m"]
        if name == "none":
            sand, c = np.zeros(len(pool)), app.context
        else:
            t = smooth[sand_of]
            sand = t["soil_frac" if sand_of == "s2 classes" else f"enmap: {lib.SAND}"]
            c = v3.context_features(xy, elev, sand.fillna(0).to_numpy(),
                                    pool.roof_frac.to_numpy())
            if variant != "no desert distance":
                ctx.append("dist_desert_m")
        return np.hstack([x, c[ctx].to_numpy()])[rows], cols + ctx

    order = ["none", "s2 classes", "s2 unmixed", "s2 bands", "s2 everything", "enmap as s2",
             "enmap s2 bands", "enmap fractions", "enmap app", "enmap spectrum", "both"]
    few = ["s2 classes", "s2 unmixed", "enmap as s2", "enmap app"]
    plans = [("main", smooth, order, 1000, REPEATS), ("main", smooth, order, 2000, REPEATS),
             ("main", smooth, order, 3000, REPEATS),
             ("no desert distance", smooth, few, 1000, REPEATS),
             ("block only", smooth, ["none", *few], 1000, REPEATS),
             ("unsmoothed", raw, few, 1000, REPEATS)]
    out, preds = {}, {}
    jobs, tag = [], []
    for variant, tab, who, tile_m, reps in plans:
        tile = np.unique(np.floor(xy[rows] / tile_m).astype(int), axis=0,
                         return_inverse=True)[1].ravel()
        for n in who:
            x, cols = matrix(n, tab[n], variant)
            for r in range(reps):
                jobs.append(delayed(predict)(x, y, cols, tile, SEED + r, folds))
                tag.append((f"{variant} {tile_m} m", n, r))
    print(f"{len(jobs)} cross-validations", flush=True)
    done = Parallel(n_jobs=5, inner_max_num_threads=2, verbose=1)(jobs)
    for (v, n, _r), p in zip(tag, done, strict=True):
        preds.setdefault(v, {}).setdefault(n, []).append(p)

    tiles = np.unique(np.floor(xy[rows] / 1000).astype(int), axis=0, return_inverse=True)[1].ravel()
    nt = tiles.max() + 1
    rng = np.random.default_rng(SEED)
    w = rng.multinomial(nt, np.full(nt, 1 / nt), size=DRAWS)
    cnt, sy, syy = (np.bincount(tiles, z, nt) for z in (np.ones(len(y)), y, y * y))
    tot = (w @ syy) - (w @ sy) ** 2 / (w @ cnt)
    tot_all = float(((y - y.mean()) ** 2).sum())

    def sse(v: str, n: str) -> np.ndarray:
        """Squared error per tile, mean over the repeats."""
        return np.mean([np.bincount(tiles, (y - p) ** 2, nt) for p in preds[v][n]], axis=0)

    def diff(v: str, a: str, b: str) -> dict:
        d = sse(v, b) - sse(v, a)
        q = np.percentile((w @ d) / tot, [2.5, 97.5])
        return {"r2_gain": round(float(d.sum() / tot_all), 4),
                "range95": [round(float(z), 4) for z in q]}

    for v, who in preds.items():
        out[v] = {"scores": {}}
        for n, ps in who.items():
            r2 = [1 - float(((y - p) ** 2).sum()) / tot_all for p in ps]
            out[v]["scores"][n] = {"r2": round(float(np.mean(r2)), 4),
                                   "r2_sd_over_splits": round(float(np.std(r2)), 4),
                                   "mae_c": round(float(np.mean([mean_absolute_error(y, p)
                                                                 for p in ps])), 4)}
        s = out[v]["scores"]
        best = max(PLAN_S2, key=lambda n: s[n]["r2"])
        out[v]["best_s2_for_plans"] = best
        if "enmap spectrum" in who:
            out[v]["enmap_spectrum_minus"] = {b: diff(v, "enmap spectrum", b)
                                              for b in who if b != "enmap spectrum"}
        out[v]["enmap_app_minus"] = {b: diff(v, "enmap app", b) for b in who if b != "enmap app"}
        print("\n##", v)
        for n, z in s.items():
            g = out[v]["enmap_app_minus"].get(n, {})
            print(f"{n:16s} R2 {z['r2']:.3f} (sd {z['r2_sd_over_splits']:.3f}) MAE {z['mae_c']:.3f}"
                  f"  EnMAP gain {g.get('r2_gain', 0):+.3f} {g.get('range95', '')}")
    verdict = {}
    for what, a, b in (
        ("app materials vs best Sentinel-2", "app", out["main 1000 m"]["best_s2_for_plans"]),
        ("app materials vs same scene in Sentinel-2 bands", "app", "enmap as s2"),
        ("full spectrum vs all of Sentinel-2", "spectrum", "s2 everything"),
        ("full spectrum vs same scene in Sentinel-2 bands", "spectrum", "enmap s2 bands"),
    ):
        g = [out[f"main {t} m"][f"enmap_{a}_minus"][b] for t in (1000, 2000, 3000)]
        adds = g[0]["range95"][0] > 0 and all(z["r2_gain"] > 0 for z in g)
        verdict[what] = {"against": b, "adds": bool(adds),
                         "useful": bool(adds and g[0]["r2_gain"] >= 0.02),
                         "gain_1_2_3km": [z["r2_gain"] for z in g],
                         "range95_1_2_3km": [z["range95"] for z in g]}
    print("\n", json.dumps(verdict, indent=1))
    OUT.write_text(json.dumps({"blocks": int(len(y)), "tiles_1km": int(nt), "repeats": REPEATS,
                               "verdict": verdict, "results": out}, indent=1) + "\n",
                   encoding="utf-8")
    print(f"wrote {OUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
