"""Night surface heat from ECOSTRESS (70 m), summers 2023-2025, on the 90 m blocks.

Landsat sees east Cairo at about 10:30. ECOSTRESS (on the Space Station) passes at any hour, so its
night passes show which blocks stay warm after dark. Input: ECO_L2T_LSTE v002 tiles (36RUU), layers
LST, QC and cloud, in data/ecostress_night (NASA Earthdata login needed to download; not in git).

Steps: keep passes that see >= 70 % of the model area, are cloud-free and physically plausible;
align every night to the others (the station's pointing is off by up to a few hundred metres) and the
set to the city's fixed layers; subtract each night's median; take the median over the nights.

Every number is SURFACE temperature. It shows where heat stays at night; it does not show what a
plan does at night (the app's cooling effects are for the 10:30 pass).

Usage (from /analysis):  uv run python make_night_heat.py
Writes results/night_heat.json, results/night_heat_blocks.csv, results/night_heat_map.png and, for the
app's Night view, blocks.nightC and nightHeat in export/district.json (and the copy in unity/).
No other key or value changes (checked before writing).
"""

from __future__ import annotations

import csv
import datetime as dt
import itertools
import json

import numpy as np
import rasterio
import xarray as xr
from rasterio.transform import from_origin
from rasterio.warp import Resampling, reproject
from scipy.ndimage import gaussian_filter
from scipy.stats import rankdata

from coolcairo.config import DATA_DIR, EXPORT_DIR, REPO_ROOT

SRC = DATA_DIR / "ecostress_night"
UNITY_COPY = REPO_ROOT / "unity" / "Assets" / "CoolCairo" / "Data" / "district.json"
PX, F = 30, 3               # grid pixel (m), pixels per block edge
PAD = 45                    # margin (pixels) so a shifted night keeps its edges
MAX_SHIFT = 40              # +-1.2 km search
MIN_COVER, MIN_MATCH = 0.70, 0.35
PLAUSIBLE_C = (18.0, 40.0)  # 5th and 95th percentile of a summer night in Cairo


def read(path, transform, shape, how, fill):
    out = np.full(shape, fill, "float32")
    with rasterio.open(path) as s:
        reproject(rasterio.band(s, 1), out, dst_transform=transform, dst_crs="EPSG:32636",
                  resampling=how, dst_nodata=fill)
    return out


def detail(a, wide=12, fine=1.2):
    """Local contrast (band-pass), so alignment follows streets and parks, not regional trends."""
    m = np.isfinite(a)
    f = np.where(m, a, 0.0)

    def smooth(s):
        return gaussian_filter(f, s) / np.maximum(gaussian_filter(m.astype(float), s), 1e-3)

    out = np.clip(smooth(fine) - smooth(wide), -3, 3)
    out[~m] = np.nan
    return out


def move(a, dy, dx):
    """Shift by whole pixels, NaN where nothing is known."""
    out = np.full_like(a, np.nan)
    ny, nx = a.shape
    out[max(dy, 0):ny + min(dy, 0), max(dx, 0):nx + min(dx, 0)] = (
        a[max(-dy, 0):ny + min(-dy, 0), max(-dx, 0):nx + min(-dx, 0)])
    return out


def best_shift(a, ref, r=MAX_SHIFT):
    """(dy, dx, correlation, second-best correlation > 300 m away) of a moved onto ref."""
    def score(dy, dx, step):
        x, y = move(a, dy, dx)[::step, ::step], ref[::step, ::step]
        m = np.isfinite(x) & np.isfinite(y)
        return np.corrcoef(x[m], y[m])[0, 1] if m.sum() > 2000 else -1.0
    grid = {(i, j): score(i, j, 3) for i in range(-r, r + 1, 2) for j in range(-r, r + 1, 2)}
    (ci, cj) = max(grid, key=grid.get)
    rival = max(v for (i, j), v in grid.items() if max(abs(i - ci), abs(j - cj)) > 10)
    fine = {(i, j): score(i, j, 1) for i in range(ci - 2, ci + 3) for j in range(cj - 2, cj + 3)}
    k = max(fine, key=fine.get)
    return k[0], k[1], fine[k], rival


def blocks(a):
    """Mean of 3 x 3 pixels; a block needs 5 of its 9."""
    ny, nx = a.shape[0] // F * F, a.shape[1] // F * F
    b = a[:ny, :nx].reshape(ny // F, F, nx // F, F)
    n = np.isfinite(b).sum(axis=(1, 3))
    return np.where(n >= 5, np.nansum(b, axis=(1, 3)) / np.maximum(n, 1), np.nan)


def corr(a, b, rank=False):
    m = np.isfinite(a) & np.isfinite(b)
    x, y = a[m], b[m]
    if rank:
        x, y = rankdata(x), rankdata(y)
    return float(np.corrcoef(x, y)[0, 1])


def med(stack):
    """Median over nights where at least half of them see the pixel."""
    stack = np.asarray(stack)
    enough = np.isfinite(stack).sum(0) >= max(1, len(stack) // 2)
    out = np.full(stack.shape[1:], np.nan)
    out[enough] = np.nanmedian(stack[:, enough], axis=0)
    return out


def fixed_layers(day):
    """The city's fixed layers on the 30 m grid: greenness, brightness, building cover and height."""
    s2 = xr.open_dataset(DATA_DIR / "s2_10m_ds.nc").coarsen(x=3, y=3).mean()
    ndvi = ((s2.B08 - s2.B04) / (s2.B08 + s2.B04)).values
    bright = ((s2.B02 + s2.B03 + s2.B04) / 3).values
    out = {"greenness": ndvi, "brightness": bright}
    for name, f in (("building_cover", "ob_presence_2023_4m"), ("height", "ob_height_m")):
        d = xr.open_dataset(DATA_DIR / f"{f}.nc")
        d = d[list(d.data_vars)[0]].fillna(0)
        k = int(round(PX / abs(float(d.x[1] - d.x[0]))))
        d = d.rolling(x=k, y=k, center=True, min_periods=1).mean()
        out[name] = d.interp(x=day.x, y=day.y, method="nearest").values
    return out


def main() -> None:
    day = xr.open_dataset(DATA_DIR / "lst_30m.nc").lst_c
    ny, nx = day.shape
    west, north = float(day.x[0]) - PX / 2, float(day.y[0]) + PX / 2
    tr = from_origin(west - PAD * PX, north + PAD * PX, PX, PX)
    big = (ny + 2 * PAD, nx + 2 * PAD)
    core = (slice(PAD, PAD + ny), slice(PAD, PAD + nx))

    nights, log = [], []
    for path in sorted(SRC.glob("*_LST.tif")):
        base = path.name[:-8]
        when = dt.datetime.strptime(base.split("_")[6], "%Y%m%dT%H%M%S") + dt.timedelta(hours=3)
        lst = read(path, tr, big, Resampling.bilinear, np.nan) - 273.15
        qc = read(SRC / f"{base}_QC.tif", tr, big, Resampling.nearest, 65535).astype(int)
        cloud = read(SRC / f"{base}_cloud.tif", tr, big, Resampling.nearest, 1)
        lst[((qc & 3) > 1) | (cloud == 1)] = np.nan
        rec = {"local_time": when.strftime("%Y-%m-%d %H:%M"), "granule": base}
        log.append(rec)
        cover = np.isfinite(lst[core]).mean()
        rec["cover"] = round(float(cover), 2)
        if cover < MIN_COVER:
            rec["used"] = "no: does not cover the area"
            continue
        lo, hi = np.nanpercentile(lst[core], [5, 95])
        if lo < PLAUSIBLE_C[0] or hi > PLAUSIBLE_C[1]:
            rec["used"] = f"no: faulty values ({lo:.0f} to {hi:.0f} C)"
            continue
        nights.append([rec, lst, detail(lst)])

    # Align: start from the night that matches the rest best, then each night to the others' median.
    start = [np.nanmean([corr(a[2], b[2]) for b in nights if b is not a]) for a in nights]
    ref = nights[int(np.argmax(start))][2]
    shifts = [best_shift(n[2], ref) for n in nights]
    for _ in range(2):
        good = [s[2] >= MIN_MATCH for s in shifts]
        moved = [move(n[2], s[0], s[1]) for n, s in zip(nights, shifts, strict=True)]
        new = []
        for i, n in enumerate(nights):
            others = med([m for j, m in enumerate(moved) if j != i and good[j]])
            new.append(best_shift(n[2], others))
        shifts = new
    keep = []
    for n, s in zip(nights, shifts, strict=True):
        n[0].update(shift_south_m=s[0] * PX, shift_east_m=s[1] * PX, match=round(s[2], 2),
                    rival_match=round(s[3], 2))
        ok = s[2] >= MIN_MATCH and s[2] > s[3] + 0.1
        n[0]["used"] = "yes" if ok else "no: cannot be lined up"
        if ok:
            keep.append((n[0], move(n[1], s[0], s[1])))

    # Anchor the set to the ground: the shift where the fixed layers explain the night detail best.
    layers = fixed_layers(day)
    X = np.stack([detail(v) for v in layers.values()], -1)
    stack_d = med([detail(k[1]) for k in keep])
    r2 = {}
    for i in range(-12, 13):
        for j in range(-12, 13):
            y = move(stack_d, i, j)[core]
            m = np.isfinite(y) & np.isfinite(X).all(-1)
            A = np.c_[X[m], np.ones(m.sum())]
            c, *_ = np.linalg.lstsq(A, y[m], rcond=None)
            r2[i, j] = 1 - np.var(y[m] - A @ c) / np.var(y[m])
    ay, ax = max(r2, key=r2.get)

    cubes, medians = [], []
    for rec, lst in keep:
        a = move(lst, ay, ax)[core]
        rec["median_c"] = round(float(np.nanmedian(a)), 1)
        medians.append(float(np.nanmedian(a)))
        cubes.append(blocks(a - np.nanmedian(a)))
    cubes = np.array(cubes)
    night = med(cubes)                                   # deg C above / below the area's night median
    dayb = blocks(day.values.astype(float))
    built = blocks(layers["building_cover"].astype(float)) >= 0.10
    ok = np.isfinite(night) & np.isfinite(dayb)

    # Reliability: how well two halves of the nights agree (then corrected to the full set).
    half, n = [], len(cubes)
    for s in itertools.combinations(range(n), n // 2):
        a = med(cubes[list(s)])
        b = med(cubes[[i for i in range(n) if i not in s]])
        half.append(corr(np.where(built, a, np.nan), np.where(built, b, np.nan)))
    r = float(np.mean(half))
    reliab = 2 * r / (1 + r)

    d = json.loads((EXPORT_DIR / "district.json").read_text(encoding="utf-8"))
    col0 = int(round((d["originX"] - west) / 90))
    bottom = int(round((north - d["originY"]) / 90))
    dist = np.s_[bottom - d["rows"]:bottom, col0:col0 + d["cols"]]
    lst_app = np.array(d["blocks"]["lstC"], float).reshape(d["rows"], d["cols"])[::-1]
    valid = np.array(d["blocks"]["valid"]).reshape(d["rows"], d["cols"])[::-1] == 1
    people = np.array(d["blocks"]["population"], float).reshape(d["rows"], d["cols"])[::-1]

    sub = cubes[:, dist[0], dist[1]]
    r_d = float(np.mean([corr(med(sub[list(s)]), med(sub[[i for i in range(n) if i not in s]]))
                         for s in itertools.combinations(range(n), n // 2)]))

    def compare(x, y, m):
        x, y = np.where(m, x, np.nan), np.where(m, y, np.nan)
        hx, hy = x >= np.nanpercentile(x, 66.7), y >= np.nanpercentile(y, 66.7)
        return {"blocks": int(m.sum()), "r": round(corr(x, y), 2),
                "rank_r": round(corr(x, y, True), 2),
                "hottest_third_shared": round(float((hx & hy).sum() / hy.sum()), 2),
                "night_spread_p5_p95_c": round(float(np.diff(np.nanpercentile(y, [5, 95]))[0]), 1),
                "day_spread_p5_p95_c": round(float(np.diff(np.nanpercentile(x, [5, 95]))[0]), 1)}

    mb = built & ok
    lay_b = {k: blocks(np.asarray(v, float)) for k, v in layers.items()}
    out = {
        "what": "Summer night surface temperature, ECOSTRESS L2T LSTE v002 (70 m), 2023-2025",
        "nights_used": len(keep), "passes_listed": len(log),
        "typical_night_c": round(float(np.median(medians)), 1),
        "anchor_shift_m": [ay * PX, ax * PX], "anchor_r2": round(r2[ay, ax], 3),
        "anchor_r2_unshifted": round(r2[0, 0], 3),
        "split_half_r": round(r, 2), "reliability": round(reliab, 2),
        "nasr_city_split_half_r": round(r_d, 2),
        "nasr_city_reliability": round(2 * r_d / (1 + r_d), 2),
        "east_cairo_built": compare(dayb, night, mb),
        "nasr_city": compare(lst_app, night[dist], valid & np.isfinite(night[dist])),
        "what_goes_with_warm_nights_rank_r": {
            k: {"night": round(corr(np.where(mb, v, np.nan), night, True), 2),
                "day": round(corr(np.where(mb, v, np.nan), dayb, True), 2)} for k, v in lay_b.items()},
        "app_lst_check_max_diff_c": round(float(np.nanmax(np.abs(lst_app - dayb[dist])[valid])), 2),
        "passes": log,
    }
    res = REPO_ROOT / "results"
    (res / "night_heat.json").write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    with open(res / "night_heat_blocks.csv", "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["row_from_south", "col", "day_surface_c", "night_surface_vs_area_c", "residents"])
        for i in range(d["rows"]):
            for j in range(d["cols"]):
                q = d["rows"] - 1 - i
                w.writerow([i, j, round(lst_app[q, j], 2), round(night[dist][q, j], 2),
                            round(people[q, j], 1)])
    np.savez_compressed(DATA_DIR / "night_heat_90m.npz", night=night, day=dayb, built=built)
    export(d, night[dist][::-1], valid[::-1], lst_app[::-1], people[::-1], keep, out)
    draw(res / "night_heat_map.png", lst_app, night, dist, valid, out)
    print(json.dumps(out, indent=1))


def export(d, night, valid, day, people, keep, out) -> None:
    """Add the app's Night view to district.json. Arrays have row 0 = south, like every block array."""
    path = EXPORT_DIR / "district.json"
    text = path.read_text(encoding="utf-8")
    if json.dumps(d, separators=(",", ":")) != text:
        raise SystemExit("district.json does not round-trip byte for byte; refusing to rewrite it.")
    ok = valid & np.isfinite(night)
    c = out["typical_night_c"] + night
    warm_night = ok & (c >= np.percentile(c[ok], 66.7))
    warm_day = ok & (day >= np.percentile(day[ok], 66.7))
    only = warm_night & ~warm_day
    times = sorted(k[0]["local_time"] for k in keep)
    d["blocks"]["nightC"] = [round(float(v), 3) if o else -999.0
                             for v, o in zip(c.ravel(), ok.ravel(), strict=True)]
    d["nightHeat"] = {
        "available": 1, "nights": len(keep), "dates": [t[:10] for t in times],
        "typicalC": round(float(np.median(c[ok])), 2),
        "typicalDayC": round(float(np.median(day[ok])), 2),
        "spreadC": out["nasr_city"]["night_spread_p5_p95_c"],
        "reliability": out["nasr_city_reliability"],
        "sharedHottest": round(float((warm_night & warm_day).sum() / warm_night.sum()), 3),
        "nightOnlyBlocks": int(only.sum()), "nightOnlyResidents": round(float(people[only].sum()), 1),
        "source": "ECOSTRESS L2T LSTE v002 (NASA/JPL, LP DAAC), 70 m",
    }
    after = json.loads(json.dumps(d))
    for k, v in json.loads(text).items():
        if k == "blocks":
            assert all(after["blocks"][b] == a for b, a in v.items() if b != "nightC"), "a block array changed"
        elif k != "nightHeat":
            assert after[k] == v, f"{k} changed"
    new = json.dumps(d, separators=(",", ":"))
    path.write_text(new, encoding="utf-8")
    UNITY_COPY.write_text(new, encoding="utf-8")


def draw(path, day_d, night, dist, valid, out) -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib.patches import Rectangle

    fig, ax = plt.subplots(1, 3, figsize=(16, 5.6))
    nd = np.where(valid, night[dist], np.nan)
    dd = np.where(valid, day_d, np.nan)
    dd = dd - np.nanmedian(dd)
    for a, img, title in ((ax[0], dd, "Nasr City by day (10:30)"),
                          (ax[1], nd - np.nanmedian(nd), "Nasr City at night"),
                          (ax[2], night, "East Cairo at night (box: Nasr City)")):
        v = np.nanpercentile(np.abs(img - np.nanmedian(img)), 97)
        im = a.imshow(img, cmap="inferno", vmin=-v, vmax=v)
        a.set_title(title, fontsize=13)
        a.set_xticks([])
        a.set_yticks([])
        fig.colorbar(im, ax=a, shrink=0.8, label="°C above or below the typical block")
    r, c = dist
    ax[2].add_patch(Rectangle((c.start - .5, r.start - .5), 24, 24, fill=False, ec="cyan", lw=1.8))
    fig.suptitle(f"Surface temperature, summers 2023–2025. Night: {out['nights_used']} clear ECOSTRESS "
                 "passes (NASA/JPL, 70 m). Day: Landsat (USGS). Each map has its own colour scale.",
                 fontsize=10, y=0.04)
    fig.tight_layout(rect=(0, 0.05, 1, 1))
    fig.savefig(path, dpi=110)


if __name__ == "__main__":
    main()
