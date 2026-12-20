"""EnMAP material fractions and the EnMAP heat model, for the app.

The confirmed spectral library (docs/spectral_library, checked by eye on 19 Nov 2026) unmixes
each 30 m EnMAP pixel into sand, pale roof, dusty roof, asphalt, vegetation and shade (FCLS);
the fractions are averaged over each 90 m display block. The heat model is the one
make_unmixing.py fitted and tested (docs/spectral_library/unmixing: same 2,538 blocks and
spatial folds as the PoC), read from its published coefficients rather than refitted here, so
the app and the documented result are the same model.

How the four measures use the fractions (all deltas are surface temperature per unit block area):
  cool roofs      footprint roofs coated to albedo 0.70: dTs/d(albedo) x (0.70 - albedo), split
                  into pale and dusty roof by EnMAP, each with its albedo MEASURED from its
                  library spectrum (treatable_areas: footprints say where roofs are)
  cool pavements  asphalt on the ground coated to albedo 0.40, asphalt's measured albedo
  street trees    asphalt -> vegetation, from the fitted model (vegetation minus asphalt)
  pocket parks    sand -> vegetation, from the fitted model (sand is the reference: vegetation)
"""

from __future__ import annotations

from pathlib import Path

import numpy as np
import pandas as pd
import xarray as xr

from coolcairo import enmap
from coolcairo import library as lib
from coolcairo import separability as sep
from coolcairo.config import Config

SHADE = "Shade"
# Library class -> block column in the analysis / array name in district.json.
COLUMNS = {
    lib.SAND: ("enmap_sand", "enmapSand"),
    lib.PALE_ROOF: ("enmap_pale_roof", "enmapPaleRoof"),
    lib.DUSTY_ROOF: ("enmap_dusty_roof", "enmapDustyRoof"),
    lib.ASPHALT: ("enmap_asphalt", "enmapAsphalt"),
    lib.VEGETATION: ("enmap_vegetation", "enmapVegetation"),
    SHADE: ("enmap_shade", "enmapShade"),
}
SUN_K = 5778.0  # Blackbody temperature of the sun: shape of the solar spectrum for weighting.


def broadband_albedo(spectrum: pd.Series) -> float:
    """Solar-weighted mean reflectance over the library's wavelengths (nm).

    An approximation of broadband albedo: the sun's spectrum is taken as a 5778 K blackbody
    (no atmosphere), and the water-vapour windows dropped by preprocessing are left out.
    """
    wl = np.asarray(spectrum.index, dtype=float)
    lam = wl * 1e-9
    h, c, k = 6.626e-34, 2.998e8, 1.381e-23
    weight = 1.0 / (lam**5 * np.expm1(h * c / (lam * k * SUN_K))) * np.gradient(wl)
    return float((spectrum.to_numpy() * weight).sum() / weight.sum())


def confirmed_library(refl: xr.DataArray, library_dir: Path) -> tuple[pd.DataFrame, int]:
    """Library spectra (wavelength x class, plus shade) from the pixels a person confirmed,
    and how many pixels that is."""
    picks = pd.read_csv(library_dir / "candidates.csv", index_col="id")
    checked = lib.read_sheet(library_dir / "candidates.xlsx", picks, column=lib.PERSON_COLUMN)
    if not checked.accepted.any():
        raise ValueError("No confirmed library pixels: column F of candidates.xlsx is empty.")
    return lib.library_from_sheet(refl, checked), int(checked.accepted.sum())


def block_fractions(refl: xr.DataArray, endmembers: pd.DataFrame, blocks: pd.DataFrame,
                    block_size: float) -> pd.DataFrame:
    """Mean FCLS fraction per block (columns from COLUMNS), NaN where the scene has no data.

    Only the pixels under the given blocks are unmixed. Blocks are 3 x 3 EnMAP pixels.
    """
    half = block_size / 2
    sub = refl.sel(x=slice(blocks.x.min() - half, blocks.x.max() + half),
                   y=slice(blocks.y.max() + half, blocks.y.min() - half))
    frac, _ = lib.fcls(sub, endmembers)
    factor = int(round(block_size / abs(float(refl.x[1] - refl.x[0]))))
    values = sep.block_spectra(frac.rename(endmember="feature"), factor, blocks)
    names = list(frac.endmember.values)
    return pd.DataFrame(values, columns=[COLUMNS[n][0] for n in names], index=blocks.index)


# ---- Heat model v2 (app v1.4; tested in course check row 72) --------------------------------
# On top of the fractions and the two building features:
#   band depths  the three SWIR absorptions in library.ABSORPTIONS (1730 / 2310 / 2340 nm), a
#                block's mineral and bitumen signal that the six fractions average away
#   footprint    fraction and depth maps smoothed to Landsat's thermal footprint (Gaussian, FWHM
#                100 m) before the block average: a block's temperature is measured through a
#                ~100 m blur, so its predictors are seen through the same blur
# Both raised the held-out R2 at 1, 2 and 3 km in Cairo and in Algiers, Dubai and Riyadh; a whole-
# pixel EnMAP-to-Sentinel-2 shift (option A) lowered it and is not used (row 72; again in row 73).
# Greening a surface changes its depths too: street trees and pocket parks move the fractions AND
# the depths, from the asphalt (or sand) library spectrum's depths to vegetation's (surface_effects).
# The 1730 nm depth tracks vegetation (r -0.73, course check row 73), so holding the depths fixed
# left the tree effect to the fraction coefficient alone, which swung from -6.1 to -3.1 C with
# small changes to the library or the training blocks. Cool coatings use the published albedo
# effect, not the depths.
FOOTPRINT_FWHM_M = 100.0
DEPTHS = list(lib.ABSORPTIONS)
BUILDING_FEATURES = ["roof_frac", "mean_height_m"]
TILES_M = (1000, 2000, 3000)
# Ranges (app v1.4): each cooling effect gets a weak and a strong value, and the app shows a plan
# from "every effect weak" to "every effect strong".
#   cool roofs, cool pavements  dTs per unit albedo over its published range, -4 to -8 K (Wang,
#                               Huang & Li 2020); the central value is -8, the top of that range
#   street trees, pocket parks  5th and 95th percentile of the fitted effect when the model is
#                               refitted on 1 km tiles resampled with replacement (bootstrap)
DTS_RANGE_DEFAULT = (-4.0, -8.0)  # (weak, strong)
# Published cool-roof sensitivities span about -3 to -19 K per unit albedo, by scale and method
# (research notes, Dec 2026: Menon et al. 2010; a 7-city STOTEN study; Krayenhoff); shown in
# the app and the report as a sensitivity, not used for the plan.
DTS_LITERATURE = (-3.0, -19.0)
BOOTSTRAP_DRAWS = 500
BOOTSTRAP_SEED = 20261206
# Share of the band-depth part counted in the central street-tree and pocket-park effects (app v1.8).
# With the depths moving fully (row 73) trees are -7.7 C; with them held fixed -3.9 C, which is also
# what an independent full-spectrum model gives (check row 63), and Landsat's past changes put the
# model's vegetation effect at about 1.7x what was measured (check row 71c). So the central value
# takes half the depth part, the weak end none of it, the strong end all of it (bootstrap).
DEPTH_SHARE = 0.5


def _nan_blur(a: np.ndarray, sigma_px: float) -> np.ndarray:
    """Gaussian smoothing that ignores NaN pixels; NaN stays NaN."""
    from scipy import ndimage

    ok = np.isfinite(a)
    num = ndimage.gaussian_filter(np.where(ok, a, 0.0), sigma_px, mode="nearest")
    den = ndimage.gaussian_filter(ok.astype(float), sigma_px, mode="nearest")
    return np.where(ok, num / np.maximum(den, 1e-9), np.nan)


def depth_contrast(endmembers: pd.DataFrame, to_cls: str, from_cls: str) -> dict[str, float]:
    """Band depths (library.ABSORPTIONS) of the `to_cls` library spectrum minus `from_cls`'s."""
    spec = xr.DataArray(endmembers.to_numpy(), dims=("wavelength", "endmember"),
                        coords={"wavelength": endmembers.index.to_numpy(float),
                                "endmember": list(endmembers.columns)})
    i, j = list(endmembers.columns).index(to_cls), list(endmembers.columns).index(from_cls)
    out = {}
    for k, v in lib.ABSORPTIONS.items():
        d = np.asarray(lib.band_depth(spec, *v), dtype=float)
        out[k] = float(d[i] - d[j])
    return out


def surface_effects(coef: dict[str, float], endmembers: pd.DataFrame) -> dict[str, float]:
    """Street trees (asphalt -> vegetation) and pocket parks (sand -> vegetation), deg C per unit
    block area: the fraction coefficients plus DEPTH_SHARE of the change in the three band depths
    ("trees", "parks"); "*_full" counts all of it, "*_fractions_only" none. Sand is the model's
    reference class, so its fraction coefficient is 0."""
    def effect(frm: str) -> tuple[float, float]:
        frac = coef[lib.VEGETATION] - (0.0 if frm == lib.SAND else coef[frm])
        dd = depth_contrast(endmembers, lib.VEGETATION, frm)
        return frac, sum(coef[k] * dd[k] for k in DEPTHS)
    tf, td = effect(lib.ASPHALT)
    pf, pd_ = effect(lib.SAND)
    return {"trees": tf + DEPTH_SHARE * td, "trees_full": tf + td, "trees_fractions_only": tf,
            "trees_depth_part": td,
            "parks": pf + DEPTH_SHARE * pd_, "parks_full": pf + pd_, "parks_fractions_only": pf,
            "parks_depth_part": pd_}


def model_features(refl: xr.DataArray, endmembers: pd.DataFrame, blocks: pd.DataFrame,
                   block_size: float) -> pd.DataFrame:
    """Per block: FCLS fractions ("enmap: <class>") and band depths, both seen through the thermal
    footprint, for the heat model. Only the pixels under the blocks are unmixed."""
    half = block_size / 2
    sub = refl.sel(x=slice(blocks.x.min() - half, blocks.x.max() + half),
                   y=slice(blocks.y.max() + half, blocks.y.min() - half))
    frac, _ = lib.fcls(sub, endmembers)
    maps = {f"enmap: {n}": frac.sel(endmember=n).values for n in frac.endmember.values}
    maps |= {k: lib.band_depth(sub, *v) for k, v in lib.ABSORPTIONS.items()}
    res = abs(float(refl.x[1] - refl.x[0]))
    sigma = FOOTPRINT_FWHM_M / 2.355 / res
    names = list(maps)
    stack = xr.DataArray(np.stack([_nan_blur(maps[n], sigma) for n in names]),
                         dims=("feature", "y", "x"), coords={"y": sub.y, "x": sub.x})
    factor = int(round(block_size / res))
    return pd.DataFrame(sep.block_spectra(stack, factor, blocks), columns=names,
                        index=blocks.index)


def _ols_cv(x: np.ndarray, y: np.ndarray, groups: np.ndarray, folds: int) -> tuple[float, float]:
    from sklearn.linear_model import LinearRegression
    from sklearn.metrics import mean_absolute_error, r2_score
    from sklearn.model_selection import GroupKFold

    pred = np.empty_like(y)
    for tr, te in GroupKFold(n_splits=folds).split(x, y, groups):
        pred[te] = LinearRegression().fit(x[tr], y[tr]).predict(x[te])
    return float(r2_score(y, pred)), float(mean_absolute_error(y, pred))


def footprint_spectra(refl: xr.DataArray, pool: pd.DataFrame, block_size: float) -> np.ndarray:
    """Mean spectrum per block (blocks x bands) through the 100 m thermal footprint."""
    half, res = block_size / 2, abs(float(refl.x[1] - refl.x[0]))
    sub = refl.sel(x=slice(pool.x.min() - half, pool.x.max() + half),
                   y=slice(pool.y.max() + half, pool.y.min() - half))
    smooth = np.stack([_nan_blur(b, FOOTPRINT_FWHM_M / 2.355 / res) for b in sub.values])
    return np.asarray(sep.block_spectra(xr.DataArray(smooth, dims=sub.dims, coords=sub.coords),
                                        int(round(block_size / res)), pool), dtype=float)


V3_DECREASING = (f"enmap: {lib.VEGETATION}", f"enmap: {SHADE}")


def landsat_sun(cfg: Config) -> tuple[float, float]:
    """Median sun elevation and azimuth of the city's summer Landsat scenes (STAC metadata),
    cached in the data folder as landsat_sun.json."""
    import json

    from coolcairo import stac
    from coolcairo.config import DATA_DIR

    cache = DATA_DIR / "landsat_sun.json"
    if cache.exists():
        d = json.loads(cache.read_text(encoding="utf-8"))
        return d["sun_elevation_deg"], d["sun_azimuth_deg"]
    items = stac.search(cfg, stac.LANDSAT_COLLECTION, cfg["model_aoi"]["bbox_wgs84"],
                        stac.LANDSAT_QUERY)
    elev = float(np.median([i.properties["view:sun_elevation"] for i in items]))
    azim = float(np.median([i.properties["view:sun_azimuth"] for i in items]))
    cache.write_text(json.dumps({"sun_elevation_deg": elev, "sun_azimuth_deg": azim,
                                 "scenes": len(items)}, indent=1), encoding="utf-8")
    return elev, azim


def block_shadow(cfg: Config, pool: pd.DataFrame) -> np.ndarray:
    """Heat model v3's shadow input: share of each block in cast shadow at the Landsat overpass
    (Open Buildings 2.5D heights, 4 m). 0 everywhere when the city has no Open Buildings heights
    (`open_buildings: false`). Cached in the data folder as shadow_blocks.csv."""
    from coolcairo import heat_model_v3 as v3
    from coolcairo.config import DATA_DIR
    from coolcairo.pipeline import load_open_buildings_heights

    if not cfg.raw.get("open_buildings", True):
        return np.zeros(len(pool))
    cache = DATA_DIR / "shadow_blocks.csv"
    if cache.exists():
        m = pool[["x", "y"]].merge(pd.read_csv(cache), on=["x", "y"], how="left")
        if m[v3.SHADOW].notna().all():
            return m[v3.SHADOW].to_numpy()
    elev, azim = landsat_sun(cfg)
    s = v3.shadow_share(load_open_buildings_heights(cfg), elev, azim, pool.x.to_numpy(),
                        pool.y.to_numpy(), cfg.block_size)
    pd.DataFrame({"x": pool.x, "y": pool.y, v3.SHADOW: s}).to_csv(cache, index=False)
    return s


def v3_design(cfg: Config, refl: xr.DataArray, endmembers: pd.DataFrame, train: pd.DataFrame,
              all_blocks: pd.DataFrame, spectrum: int = 0):
    """Heat model v3 design (heat_model_v3.Design) on every block with a temperature and inputs,
    and that block table. Training blocks = `train`'s blocks among them. Elevations are cached in
    the data folder (dem_blocks.csv). `spectrum` > 0 (heat model v4): that many principal components
    of the block's whole spectrum join the own inputs, as "spectrum 1", "spectrum 2" ..."""
    from coolcairo import heat_model_v3 as v3
    from coolcairo.config import DATA_DIR

    classes = [n for n in endmembers.columns if n != lib.SAND]
    base_cols = [f"enmap: {n}" for n in classes] + BUILDING_FEATURES + DEPTHS
    pool = all_blocks[all_blocks.lst_c.notna()].reset_index(drop=True)
    pool = pd.concat([pool, model_features(refl, endmembers, pool, cfg.block_size)], axis=1)
    pool = pool[pool[base_cols].notna().all(axis=1)].reset_index(drop=True)
    pool[v3.SHADOW] = block_shadow(cfg, pool)
    base_cols = base_cols + [v3.SHADOW]
    moves = {k: depth_contrast(endmembers, lib.VEGETATION, frm)
             for k, frm in (("trees", lib.ASPHALT), ("parks", lib.SAND))}
    if spectrum:
        from sklearn.decomposition import PCA

        pca = PCA(spectrum, svd_solver="full")
        names = [f"spectrum {i + 1}" for i in range(spectrum)]
        pool[names] = pca.fit_transform(footprint_spectra(refl, pool, cfg.block_size))
        base_cols = base_cols + names
        for k, frm in (("trees", lib.ASPHALT), ("parks", lib.SAND)):
            step = (endmembers[lib.VEGETATION] - endmembers[frm]).to_numpy() @ pca.components_.T
            moves[k] |= dict(zip(names, map(float, step), strict=True))
    cache = DATA_DIR / "dem_blocks.csv"
    elev = None
    if cache.exists():
        m = pool[["x", "y"]].merge(pd.read_csv(cache), on=["x", "y"], how="left")
        if m.elevation_m.notna().all():
            elev = m.elevation_m.to_numpy()
    if elev is None:
        elev = v3.dem_at_points(cfg.crs, pool.x.to_numpy(), pool.y.to_numpy(), cfg.block_size)
        pd.DataFrame({"x": pool.x, "y": pool.y, "elevation_m": elev}).to_csv(cache, index=False)
    xy = pool[["x", "y"]].to_numpy()
    ctx = v3.context_features(xy, elev, pool[f"enmap: {lib.SAND}"].to_numpy(),
                              pool.roof_frac.to_numpy())
    keys = set(map(tuple, train[["x", "y"]].to_numpy()))
    is_train = np.array([k in keys for k in map(tuple, xy)]) & ctx.notna().all(axis=1).to_numpy()
    idx = np.flatnonzero(is_train)
    design = v3.Design(base=pool[base_cols].reset_index(drop=True), context=ctx,
                       rings=v3.Rings.from_xy(xy), train=idx, y=pool.lst_c.to_numpy()[idx],
                       moves=moves)
    return design, pool


def fit_v3(cfg: Config, design, pool: pd.DataFrame) -> dict:
    """Heat model v3: held-out scores, street-tree and pocket-park effects (weak / central /
    strong, heat_model_v3 docstring)."""
    from coolcairo import heat_model_v3 as v3

    xy = pool[["x", "y"]].to_numpy()[design.train]
    scores, _ = v3.cv_scores(design, V3_DECREASING, cfg["cv_folds"], TILES_M, xy)
    X = design.matrix()[design.train]
    veg = f"enmap: {lib.VEGETATION}"
    lst_all = pool.lst_c.to_numpy()
    conversions = {
        "trees": (f"enmap: {lib.ASPHALT}", pool[f"enmap: {lib.ASPHALT}"].to_numpy(),
                  design.moves["trees"]),
        "parks": (None, pool[f"enmap: {lib.SAND}"].to_numpy(), design.moves["parks"]),
    }

    def effects(model) -> dict:
        return {k: v3.conversion_effects(model, design, frm, lvl, veg, list(dd), dd, lst_all)
                for k, (frm, lvl, dd) in conversions.items()}

    central = effects(v3.make_model(design.cols, V3_DECREASING).fit(X, design.y))
    rng = np.random.default_rng(v3.BOOTSTRAP_SEED)
    tile = (np.floor(xy[:, 0] / 1000).astype(int) * 100_000 + np.floor(xy[:, 1] / 1000).astype(int))
    tiles = np.unique(tile)
    rows_of = {t: np.flatnonzero(tile == t) for t in tiles}
    draws = {k: {"direct": [], "adjacent": [], "full": []} for k in conversions}
    for _ in range(v3.BOOTSTRAP_DRAWS):
        idx = np.concatenate([rows_of[t] for t in rng.choice(tiles, len(tiles))])
        e = effects(v3.make_model(design.cols, V3_DECREASING).fit(X[idx], design.y[idx]))
        for k in conversions:
            for part in draws[k]:
                draws[k][part].append(e[k][part])
    pct = lambda v: [float(np.percentile(v, 5)), float(np.percentile(v, 95))]  # noqa: E731
    return {"scores": scores, "blocks": int(len(design.train)), "pool_blocks": int(len(pool)),
            "inputs": design.cols, "rings_m": [list(r) for r in v3.RINGS_M],
            "effects": central,
            "bootstrap": {"draws": v3.BOOTSTRAP_DRAWS, "tile_m": 1000, "tiles": int(len(tiles)),
                          **{f"{k}_{part}_p5_p95": pct(v) for k, d in draws.items()
                             for part, v in d.items()},
                          # Raw draws of the central effects, for the refinement Monte Carlo.
                          "trees_adjacent_draws": [round(v, 4) for v in draws["trees"]["adjacent"]],
                          "parks_adjacent_draws": [round(v, 4) for v in draws["parks"]["adjacent"]]}}


def fit_heat_model(cfg: Config, refl: xr.DataArray, endmembers: pd.DataFrame,
                   train: pd.DataFrame, all_blocks: pd.DataFrame | None = None) -> dict:
    """Heat model v2 on the training blocks: coefficients and held-out scores.

    Scores are spatial CV (GroupKFold on 1, 2 and 3 km tiles), all on the same blocks: v2, the
    v1 model it replaces (fractions + buildings, no footprint, no depths) and the Sentinel-2 PoC
    model. Coefficients: fractions vs sand (deg C per unit block fraction), buildings, depths.
    """
    from sklearn.linear_model import LinearRegression

    from coolcairo.model import FEATURES, spatial_groups

    train = train.reset_index(drop=True)
    v2 = model_features(refl, endmembers, train, cfg.block_size)
    v1 = block_fractions(refl, endmembers, train, cfg.block_size).add_prefix("v1 ")
    feats = pd.concat([train, v2, v1], axis=1)
    classes = [n for n in endmembers.columns if n != lib.SAND]
    sets = {
        "v2": [f"enmap: {n}" for n in classes] + BUILDING_FEATURES + DEPTHS,
        "v1": [f"v1 {COLUMNS[n][0]}" for n in classes] + BUILDING_FEATURES,
        "sentinel2": FEATURES,
    }
    ok = feats[[c for cols in sets.values() for c in cols] + ["lst_c"]].notna().all(axis=1)
    feats = feats[ok].reset_index(drop=True)
    y = feats.lst_c.to_numpy()
    scores = {name: {t: _ols_cv(feats[cols].to_numpy(), y, spatial_groups(feats, t),
                                cfg["cv_folds"]) for t in TILES_M}
              for name, cols in sets.items()}
    x = feats[sets["v2"]].to_numpy()
    model = LinearRegression().fit(x, y)
    names = [c.removeprefix("enmap: ") for c in sets["v2"]]
    coef = {n: float(v) for n, v in zip(names, model.coef_, strict=True)}
    # Spatial bootstrap: refit on 1 km tiles drawn with replacement.
    rng = np.random.default_rng(BOOTSTRAP_SEED)
    groups = spatial_groups(feats, 1000)
    tiles = np.unique(groups)
    rows_of = {t: np.flatnonzero(groups == t) for t in tiles}
    trees, parks, trees_full, parks_full = [], [], [], []
    for _ in range(BOOTSTRAP_DRAWS):
        idx = np.concatenate([rows_of[t] for t in rng.choice(tiles, len(tiles))])
        c = LinearRegression().fit(x[idx], y[idx]).coef_
        e = surface_effects(dict(zip(names, c, strict=True)), endmembers)
        trees.append(e["trees"])
        parks.append(e["parks"])
        trees_full.append(e["trees_full"])
        parks_full.append(e["parks_full"])
    pct = lambda v: [float(np.percentile(v, 5)), float(np.percentile(v, 95))]  # noqa: E731
    v3_record, v3_parts = None, None
    if all_blocks is not None:
        # The app's model: v4 (with the spectrum) where the config asks for it, else v3. The record
        # keeps the key "v3"; "version" says which, "v3_scores" keeps v3's score beside v4's.
        spectrum = int(cfg.raw.get("enmap_spectrum", 0))
        v3_parts = v3_design(cfg, refl, endmembers, train, all_blocks, spectrum)
        v3_record = {"version": 4 if spectrum else 3, **fit_v3(cfg, *v3_parts)}
        if spectrum:
            from coolcairo import heat_model_v3

            plain, pool = v3_design(cfg, refl, endmembers, train, all_blocks)
            v3_record["v3_scores"], _ = heat_model_v3.cv_scores(
                plain, V3_DECREASING, cfg["cv_folds"], TILES_M,
                pool[["x", "y"]].to_numpy()[plain.train])
    return {"coefficients": coef, "effects": surface_effects(coef, endmembers),
            "intercept": float(model.intercept_), "blocks": int(len(feats)),
            "footprint_fwhm_m": FOOTPRINT_FWHM_M,
            "bootstrap": {"draws": BOOTSTRAP_DRAWS, "tile_m": 1000, "tiles": int(len(tiles)),
                          "trees_delta_p5_p95": pct(trees), "parks_delta_p5_p95": pct(parks),
                          "trees_full_delta_p5_p95": pct(trees_full),
                          "parks_full_delta_p5_p95": pct(parks_full)},
            "scores": {n: {str(t): {"r2": round(r, 4), "mae_c": round(m, 4)}
                           for t, (r, m) in s.items()} for n, s in scores.items()},
            "v3": v3_record,
            # (design, block table) of heat model v3, for plan_applicability; not saved.
            "_v3_design": v3_parts}


def cairo_library() -> tuple[pd.DataFrame, int]:
    """Cairo's confirmed library spectra, for a city without a library of its own."""
    from coolcairo.config import ANALYSIS_ROOT, REPO_ROOT

    refl = xr.load_dataarray(ANALYSIS_ROOT / "data" / "enmap_30m.nc", engine="scipy")
    return confirmed_library(refl, REPO_ROOT / "docs" / "spectral_library")


def city_endmembers(cfg: Config, refl: xr.DataArray,
                    library_dir: Path) -> tuple[pd.DataFrame, int, bool]:
    """The library a city's EnMAP model uses: its own confirmed one (`enmap_library: true`) or
    Cairo's, interpolated to the scene's wavelengths. Returns (endmembers, pixels, local)."""
    local = cfg.raw.get("enmap_library") is True
    if local:
        endmembers, n_pixels = confirmed_library(refl, library_dir)
    else:
        cairo, n_pixels = cairo_library()
        wl = refl.wavelength.values.astype(float)
        endmembers = pd.DataFrame(
            {c: np.interp(wl, cairo.index.to_numpy(float), cairo[c].to_numpy())
             for c in cairo.columns}, index=wl)
    return endmembers, n_pixels, local


def heat_model_cv(cfg: Config, refl: xr.DataArray, endmembers: pd.DataFrame,
                  train: pd.DataFrame, tile_m: int = 1000,
                  all_blocks: pd.DataFrame | None = None) -> tuple[np.ndarray, np.ndarray]:
    """Observed and held-out predicted block temperature (spatial CV on `tile_m` tiles), on the
    same blocks fit_heat_model scores; for the model-fit figure. With `all_blocks`: heat model
    v3 (the app's), else v2."""
    if all_blocks is not None:
        from coolcairo import heat_model_v3 as v3

        design, pool = v3_design(cfg, refl, endmembers, train, all_blocks,
                                 int(cfg.raw.get("enmap_spectrum", 0)))
        xy = pool[["x", "y"]].to_numpy()[design.train]
        _, pred = v3.cv_scores(design, V3_DECREASING, cfg["cv_folds"], (tile_m,), xy)
        return design.y, pred
    from sklearn.linear_model import LinearRegression
    from sklearn.model_selection import GroupKFold

    from coolcairo.model import FEATURES, spatial_groups

    train = train.reset_index(drop=True)
    v2 = model_features(refl, endmembers, train, cfg.block_size)
    v1 = block_fractions(refl, endmembers, train, cfg.block_size).add_prefix("v1 ")
    feats = pd.concat([train, v2, v1], axis=1)
    classes = [n for n in endmembers.columns if n != lib.SAND]
    cols = [f"enmap: {n}" for n in classes] + BUILDING_FEATURES + DEPTHS
    every = cols + [f"v1 {COLUMNS[n][0]}" for n in classes] + FEATURES + ["lst_c"]
    feats = feats[feats[every].notna().all(axis=1)].reset_index(drop=True)
    x, y = feats[cols].to_numpy(), feats.lst_c.to_numpy()
    pred = np.empty_like(y)
    groups = spatial_groups(feats, tile_m)
    for tr, te in GroupKFold(n_splits=cfg["cv_folds"]).split(x, y, groups):
        pred[te] = LinearRegression().fit(x[tr], y[tr]).predict(x[te])
    return y, pred


from coolcairo.heat_model_v3 import EFFECT_CAP_C, MIN_ELIGIBLE  # noqa: E402


def app_materials(cfg: Config, refl: xr.DataArray, display: pd.DataFrame, train: pd.DataFrame,
                  library_dir: Path, all_blocks: pd.DataFrame | None = None
                  ) -> tuple[pd.DataFrame, dict, dict]:
    """EnMAP block fractions for the display blocks, the `enmap` object of district.json and the
    full model record (fit_heat_model).

    `enmap_library: true` uses the city's own confirmed library (Cairo); `enmap_library: cairo`
    borrows Cairo's, interpolated to the scene's wavelengths: not checked by eye in that city.
    """
    endmembers, n_pixels, local = city_endmembers(cfg, refl, library_dir)
    fractions = block_fractions(refl, endmembers, display, cfg.block_size)
    model = fit_heat_model(cfg, refl, endmembers, train, all_blocks)
    coef, sc = model["coefficients"], model["scores"]
    v3 = model.get("v3")
    albedo = {name: broadband_albedo(endmembers[name]) for name in endmembers.columns}
    cr, cp = cfg["cool_roof"], cfg["cool_pavement"]
    per_albedo = cr["dts_per_albedo"]
    scene = refl.attrs.get("scene") or enmap.scene_ids()[0]
    eff = model["effects"]  # Fractions and band depths move together (surface_effects).
    trees, parks = eff["trees"], eff["parks"]
    warnings = []
    source = {"trees": "city", "parks": "city"}
    if v3:  # Heat model v3 (heat_model_v3): treated blocks + adjacent ring, hottest third.
        v3 = borrow_thin_effects(v3, source, warnings)
        trees, parks = v3["effects"]["trees"]["adjacent"], v3["effects"]["parks"]["adjacent"]
    if trees >= 0:  # Sign checks, as interventions.plausibility_warnings: no cooling then.
        warnings.append("Vegetation is not cooler than asphalt: street-tree effect set to 0.")
        trees = 0.0
    if parks >= 0:
        warnings.append("Vegetation is not cooler than sand: pocket-park effect set to 0.")
        parks = 0.0

    def bounds(central: float, p5_p95: list[float]) -> tuple[float, float]:
        """(weak, strong) of a cooling effect: never above 0, and 0 when the effect is off."""
        if central == 0.0:
            return 0.0, 0.0
        vals = [min(v, 0.0) for v in p5_p95]
        return max(vals), min(vals)

    boot = model["bootstrap"]
    # Range (DEPTH_SHARE): from the weakest to the strongest of the band depths held fixed and the
    # depths moving fully (its bootstrap 5th-95th percentiles). In Cairo the depths add cooling, so
    # the weak end is "held fixed"; where they take cooling away, it is the other way round. Both
    # 0 when the effect is switched off by the sign check.
    trees_weak, trees_strong = bounds(trees, [eff["trees_fractions_only"],
                                              *boot["trees_full_delta_p5_p95"]])
    parks_weak, parks_strong = bounds(parks, [eff["parks_fractions_only"],
                                              *boot["parks_full_delta_p5_p95"]])
    if v3:
        # v3 range: the widest ends of the bootstrap draws of the three ways of counting the
        # effect (treated block only, + adjacent ring, full spread; 5th-95th percentiles). In Cairo
        # the weak end is the treated block only and the strong end the full spread; where the
        # wider rings take cooling away (Algiers parks) the ends still hold the central value.
        # 0 when switched off.
        vb = v3["bootstrap"]

        def v3_ends(k: str, central: float) -> list[float]:
            lo = min(vb[f"{k}_{p}_p5_p95"][0] for p in ("direct", "adjacent", "full"))
            hi = max(vb[f"{k}_{p}_p5_p95"][1] for p in ("direct", "adjacent", "full"))
            return [min(lo, central), max(hi, central)]

        trees_weak, trees_strong = bounds(trees, v3_ends("trees", trees))
        parks_weak, parks_strong = bounds(parks, v3_ends("parks", parks))
    capped = {}
    for k, vals in (("trees", [trees, trees_weak, trees_strong]),
                    ("parks", [parks, parks_weak, parks_strong])):
        capped[k] = int(min(vals) < EFFECT_CAP_C)
        if capped[k]:
            warnings.append(f"{'Street-tree' if k == 'trees' else 'Pocket-park'} effect capped at "
                            f"{EFFECT_CAP_C:.0f} C per unit area (was {min(vals):.1f}).")
    trees, trees_weak, trees_strong = (max(v, EFFECT_CAP_C) for v in (trees, trees_weak, trees_strong))
    parks, parks_weak, parks_strong = (max(v, EFFECT_CAP_C) for v in (parks, parks_weak, parks_strong))
    lit = cr.get("dts_per_albedo_literature", DTS_LITERATURE)
    dts_weak, dts_strong = cr.get("dts_per_albedo_range", DTS_RANGE_DEFAULT)
    info = {
        "available": 1,
        "sceneId": scene,
        "acquired": enmap.acquisition_date(scene),
        "libraryPixels": n_pixels,
        "libraryLocal": int(local),
        "library": (f"{n_pixels} library pixels, each confirmed by eye (19 Nov 2026)" if local
                    else f"Cairo's library ({n_pixels} pixels checked by eye in Cairo), "
                         "not yet checked in this city"),
        # Held-out 1 km tiles, same blocks for all three models (fit_heat_model).
        "modelVersion": v3["version"] if v3 else 2,
        "spectrumComponents": int(cfg.raw.get("enmap_spectrum", 0)) if v3 else 0,
        "footprintFwhmM": FOOTPRINT_FWHM_M,
        "modelBlocks": v3["blocks"] if v3 else model["blocks"],
        "r2Sentinel2": sc["sentinel2"]["1000"]["r2"],
        "maeSentinel2": sc["sentinel2"]["1000"]["mae_c"],
        "r2EnmapV1": sc["v1"]["1000"]["r2"], "maeEnmapV1": sc["v1"]["1000"]["mae_c"],
        "r2EnmapV2": sc["v2"]["1000"]["r2"], "maeEnmapV2": sc["v2"]["1000"]["mae_c"],
        **({"r2EnmapV3": v3.get("v3_scores", v3["scores"])["1000"]["r2"],
            "r2Enmap": v3["scores"]["1000"]["r2"], "maeEnmap": v3["scores"]["1000"]["mae_c"],
            "r2Enmap2km": v3["scores"]["2000"]["r2"], "r2Enmap3km": v3["scores"]["3000"]["r2"],
            "treesDeltaCDirect": v3["effects"]["trees"]["direct"],
            "treesDeltaCFullSpread": v3["effects"]["trees"]["full"],
            "pocketParkDeltaCDirect": v3["effects"]["parks"]["direct"],
            "pocketParkDeltaCFullSpread": v3["effects"]["parks"]["full"]} if v3 else
           {"r2Enmap": sc["v2"]["1000"]["r2"], "maeEnmap": sc["v2"]["1000"]["mae_c"],
            "r2Enmap2km": sc["v2"]["2000"]["r2"], "r2Enmap3km": sc["v2"]["3000"]["r2"]}),
        "warnings": warnings,
        # v1.10: where each effect comes from ("city" or "cairo": too few eligible blocks here),
        # whether it hit the cap, and the published span of cool-roof sensitivities.
        "treesSource": source["trees"], "pocketParkSource": source["parks"],
        "treesCapped": capped["trees"], "pocketParkCapped": capped["parks"],
        "effectCapC": EFFECT_CAP_C, "minEligibleBlocks": MIN_ELIGIBLE,
        "treesEligibleBlocks": v3["effects"]["trees"]["eligible"] if v3 else 0,
        "pocketParkEligibleBlocks": v3["effects"]["parks"]["eligible"] if v3 else 0,
        "dtsPerAlbedoLiteratureWeak": lit[0], "dtsPerAlbedoLiteratureStrong": lit[1],
        # Broadband albedo measured from each library spectrum.
        "albedoPaleRoof": albedo[lib.PALE_ROOF],
        "albedoDustyRoof": albedo[lib.DUSTY_ROOF],
        "albedoAsphalt": albedo[lib.ASPHALT],
        "albedoSand": albedo[lib.SAND],
        # Surface temperature change per unit block area treated.
        "coolRoofPaleDeltaC": per_albedo * (cr["albedo_after"] - albedo[lib.PALE_ROOF]),
        "coolRoofDustyDeltaC": per_albedo * (cr["albedo_after"] - albedo[lib.DUSTY_ROOF]),
        "coolPavementDeltaC": per_albedo * (cp["albedo_after"] - albedo[lib.ASPHALT]),
        "treesDeltaC": trees,
        "pocketParkDeltaC": parks,
        # The same two effects with the band depths held fixed (heat model v2 before row 73), and
        # with them moving fully (app v1.5-v1.7 central value).
        "treesDeltaCFractionsOnly": eff["trees_fractions_only"],
        "pocketParkDeltaCFractionsOnly": eff["parks_fractions_only"],
        "treesDeltaCFullDepths": eff["trees_full"],
        "pocketParkDeltaCFullDepths": eff["parks_full"],
        "depthShare": DEPTH_SHARE,
        # Weak and strong ends of each effect (DTS_RANGE_DEFAULT and the spatial bootstrap).
        "dtsPerAlbedoWeak": dts_weak, "dtsPerAlbedoStrong": dts_strong,
        "coolRoofPaleDeltaCWeak": dts_weak * (cr["albedo_after"] - albedo[lib.PALE_ROOF]),
        "coolRoofPaleDeltaCStrong": dts_strong * (cr["albedo_after"] - albedo[lib.PALE_ROOF]),
        "coolRoofDustyDeltaCWeak": dts_weak * (cr["albedo_after"] - albedo[lib.DUSTY_ROOF]),
        "coolRoofDustyDeltaCStrong": dts_strong * (cr["albedo_after"] - albedo[lib.DUSTY_ROOF]),
        "coolPavementDeltaCWeak": dts_weak * (cp["albedo_after"] - albedo[lib.ASPHALT]),
        "coolPavementDeltaCStrong": dts_strong * (cp["albedo_after"] - albedo[lib.ASPHALT]),
        "treesDeltaCWeak": trees_weak, "treesDeltaCStrong": trees_strong,
        "pocketParkDeltaCWeak": parks_weak, "pocketParkDeltaCStrong": parks_strong,
        # Fitted coefficients vs sand (deg C per unit block fraction), shown in the app.
        "coefPaleRoof": coef[lib.PALE_ROOF],
        "coefDustyRoof": coef[lib.DUSTY_ROOF],
        "coefAsphalt": coef[lib.ASPHALT],
        "coefVegetation": coef[lib.VEGETATION],
        "coefShade": coef[SHADE],
        "coefDepth1730": coef["depth_1730"],
        "coefDepth2310": coef["depth_2310"],
        "coefDepth2340": coef["depth_2340"],
        "attribution": enmap.attribution(scene),
    }
    parts = model["_v3_design"]
    model["_tree_depth_delta"] = parts[0].moves["trees"] if parts else {}
    return fractions, info, model


def borrow_thin_effects(v3: dict, source: dict, warnings: list) -> dict:
    """A copy of the v3 record in which an effect that rests on fewer than MIN_ELIGIBLE blocks is
    replaced by Cairo's (export/heat_model.json): with so few blocks the bootstrap swings widely
    (Dubai v1.9: 23 blocks, trees -14.6, range -6 to -18). Marks `source` and adds a warning."""
    import copy
    import json

    from coolcairo.config import REPO_ROOT

    out = copy.deepcopy(v3)
    for k, label in (("trees", "Street trees"), ("parks", "Pocket parks")):
        n = out["effects"][k]["eligible"]
        if n >= MIN_ELIGIBLE:
            continue
        cairo = json.loads((REPO_ROOT / "export" / "heat_model.json").read_text(encoding="utf-8"))
        cv3 = cairo.get("v3")
        if not cv3:
            continue
        out["effects"][k] = dict(cv3["effects"][k], eligible=n)
        for p in ("direct", "adjacent", "full"):
            out["bootstrap"][f"{k}_{p}_p5_p95"] = cv3["bootstrap"][f"{k}_{p}_p5_p95"]
        source[k] = "cairo"
        warnings.append(f"{label}: only {n} blocks here have enough of the surface to convert "
                        f"(minimum {MIN_ELIGIBLE}); Cairo's value is used.")
    return out


def plan_applicability(cfg: Config, design, pool: pd.DataFrame, display: pd.DataFrame,
                       tree_depth_delta: dict[str, float], reference_c: float) -> dict:
    """Area of applicability (heat_model_v3.dissimilarity) of the display district today and of
    the targeted plan's treated blocks after it: street trees move asphalt to vegetation in the
    model's inputs (cool roofs and pavements use published physics, not the model). A block
    beyond the threshold has inputs unlike any block the model learned from."""
    from coolcairo import heat_model_v3 as v3
    from coolcairo.refinement import _ranking

    cols = design.base_cols
    X_train = design.base.to_numpy()[design.train]
    xy_train = pool[["x", "y"]].to_numpy()[design.train]
    d = display.dropna(subset=["lst_c"])
    m = d[["x", "y"]].reset_index().merge(pool[["x", "y"]].reset_index(names="row"),
                                          on=["x", "y"], how="inner")
    rows, idx = m.row.to_numpy(), m["index"].to_numpy()
    today = design.base.to_numpy()[rows]
    chosen = set(_ranking(d, d.lst_c, reference_c)[: len(d) // 3])
    treated = np.array([i in chosen for i in idx])
    planted = (cfg["interventions"]["tree_max_share_of_dark_ground"]
               * treatable_areas(d.loc[idx]).asphalt.to_numpy())
    after = today.copy()
    ai, vi = cols.index(f"enmap: {lib.ASPHALT}"), cols.index(f"enmap: {lib.VEGETATION}")
    after[:, ai] -= planted
    after[:, vi] += planted
    for dname, delta in tree_depth_delta.items():
        after[:, cols.index(dname)] += planted * delta
    thr, di = v3.dissimilarity(X_train, xy_train, np.vstack([today, after[treated]]),
                               cfg["cv_folds"])
    di_today, di_after = di[: len(today)], di[len(today):]
    return {"aoaThreshold": round(thr, 3),
            "aoaBlocks": int(len(today)),
            "aoaOutsideToday": int((di_today > thr).sum()),
            "aoaPlanTreated": int(treated.sum()),
            "aoaPlanOutside": int((di_after > thr).sum()),
            "aoaPlanOutsideBefore": int((di_today[treated] > thr).sum())}


def treatable_areas(blocks: pd.DataFrame) -> pd.DataFrame:
    """Block-area shares the measures can treat, with the EnMAP model.

    Footprints say WHERE the roofs are, EnMAP says WHAT they are made of: spectrally, pale
    paving and dusty ground look like roofs (EnMAP's roof fractions follow the footprints only
    loosely), so cool roofs coat the footprint area, split into pale and dusty roof in EnMAP's
    proportions (half and half where EnMAP sees neither). Asphalt and sand are capped at the
    ground (non-footprint) share of the block.
    """
    pale, dusty = blocks.enmap_pale_roof, blocks.enmap_dusty_roof
    both = pale + dusty
    pale_share = (pale / both.where(both > 0)).fillna(0.5)
    ground = (1 - blocks.roof_frac).clip(lower=0)
    return pd.DataFrame({
        "roof_pale": blocks.roof_frac * pale_share,
        "roof_dusty": blocks.roof_frac * (1 - pale_share),
        "asphalt": np.minimum(blocks.enmap_asphalt, ground),
        "sand": np.minimum(blocks.enmap_sand, ground),
    }, index=blocks.index)


def measure_deltas(cfg: Config, blocks: pd.DataFrame, info: dict) -> pd.DataFrame:
    """Delta LST per block for each measure at full adoption, on its own, with the EnMAP model.

    The app's InterventionModel (EnMAP source) does the same arithmetic; keep the two in sync.
    """
    caps = cfg["interventions"]
    area = treatable_areas(blocks)
    return pd.DataFrame({
        "cool_roofs": info["coolRoofDustyDeltaC"] * area.roof_dusty
        + info["coolRoofPaleDeltaC"] * area.roof_pale,
        "street_trees": info["treesDeltaC"] * caps["tree_max_share_of_dark_ground"] * area.asphalt,
        "cool_pavements": info["coolPavementDeltaC"] * area.asphalt,
        "pocket_parks": info["pocketParkDeltaC"] * caps["park_max_share_of_sand"] * area.sand,
    }, index=blocks.index)


def plan_figures(cfg: Config, display: pd.DataFrame, info: dict, reference_c: float) -> dict:
    """The app's headline figures with the EnMAP model: one measure in every block, and the
    targeted plan on the riskiest third of blocks (ranked by today's heat exposure, ties by
    temperature, as interventions.targeted_plan_delta).

    With EnMAP the targeted plan is cool roofs + street trees + cool pavements, not the PoC's cool
    roofs + pocket parks: EnMAP sees asphalt (34 %), not sand, as the large open hot surface, so
    both street measures go on the asphalt; pocket parks would have little sand to work with.
    Cool pavements cover the asphalt the trees leave, as in the app (MeasureDeltaWith).
    """
    from coolcairo.population import heat_exposure

    d = display.dropna(subset=["lst_c"])
    people = d.population.clip(lower=0)
    base = heat_exposure(d.lst_c, people, reference_c)
    deltas = measure_deltas(cfg, d, info)
    everywhere = {name: float(100 * (heat_exposure(d.lst_c + deltas[name], people,
                                                    reference_c).sum() - base.sum()) / base.sum())
                  for name in deltas}
    ranked = pd.DataFrame({"exposure": base, "lst": d.lst_c}).sort_values(
        ["exposure", "lst"], ascending=False, kind="stable")
    chosen = ranked.index[: len(d) // 3]
    # `targeted_plan_parks: true` (Riyadh): pocket parks join the plan, on the sand, where open
    # desert inside the district is a large hot surface the street measures do not reach.
    parks = bool(cfg.raw.get("targeted_plan_parks", False))
    planted = cfg["interventions"]["tree_max_share_of_dark_ground"] * treatable_areas(d).asphalt

    def targeted(effects: dict) -> pd.Series:
        """Per-block delta of the targeted plan with these per-unit effects."""
        dl = measure_deltas(cfg, d, effects)
        block = dl.cool_roofs + dl.street_trees + effects["coolPavementDeltaC"] * (
            treatable_areas(d).asphalt - planted)
        if parks:
            block = block + dl.pocket_parks
        plan = pd.Series(0.0, index=d.index)
        plan[chosen] = block[chosen]
        return plan

    def pct(plan: pd.Series) -> float:
        return float(100 * (heat_exposure(d.lst_c + plan, people, reference_c).sum()
                            - base.sum()) / base.sum())

    plan = targeted(info)
    after = heat_exposure(d.lst_c + plan, people, reference_c)
    keys = ["coolRoofPaleDeltaC", "coolRoofDustyDeltaC", "coolPavementDeltaC", "treesDeltaC",
            "pocketParkDeltaC"]
    ends = {end: pct(targeted({**info, **{k: info[k + end] for k in keys}}))
            for end in ("Weak", "Strong") if all(k + end in info for k in keys)}
    return {
        "exposureBefore": float(base.sum()),
        "pctCoolRoofs": everywhere["cool_roofs"],
        "pctStreetTrees": everywhere["street_trees"],
        "pctCoolPavements": everywhere["cool_pavements"],
        "pctPocketParks": everywhere["pocket_parks"],
        "targetedMeasures": "cool roofs + street trees + cool pavements"
                            + (" + pocket parks" if parks else ""),
        "targetedParks": int(parks),
        "targetedBlocks": len(chosen),
        "targetedExposureAfter": float(after.sum()),
        "targetedPct": float(100 * (after.sum() - base.sum()) / base.sum()),
        # Range: every effect at its weak end / at its strong end (app_materials).
        **({"targetedPctWeak": ends["Weak"], "targetedPctStrong": ends["Strong"]} if ends else {}),
        "targetedResidentsCooled": float(people[plan < -0.01].sum()),
    }
