# CoolCairo v1.5: overnight report (7 Dec 2026)

All the work is on the branch **`v1.5-features`**, pushed to GitHub, one commit per feature.
`master`, the v1.4 branch, the v1.4 tag/release and `unity/Builds/Windows` are untouched.
Test builds went to `unity/Builds/WindowsDev` (development build).

**Result:** 17 of the 17 planned features are done. The self-test passes
**243 / 243** (it was 202 at the start of the night, all old checks still pass). The default view and the
plan numbers are unchanged: −94% heat exposure, 22,618 residents in cooled blocks, every new
feature is opt-in or adds information only.

## How to try it

```powershell
cd C:\Esmat\Personal\CoolCairo
git switch v1.5-features
```

Then open the dev build: `unity\Builds\WindowsDev\CoolCairo.exe` (already built from the last
commit), or build it yourself from Unity. Screenshots of every new feature are in
[`docs/v15_shots/`](v15_shots/).

## What was done

| # | Feature | Where in the app | Commit | Shot |
|---|---|---|---|---|
| 1 | PDF footer: "for screening, not detailed design" | Plan report PDF/PNG | `9959463` | |
| 2 | Heat-island index: block vs the district's coolest tenth | Block card (hover) | `a0d9b11` | |
| 3 | Risk classes: Smooth / 5 fixed steps / 5 same-count groups | Legend, CLASSES row | `d1baf52` | classes.png |
| 4 | Hottest days (95th percentile) + spread box plot per block | Legend DAYS row; block card | `8c00d88` | hotdays.png |
| 5 | Heat-vulnerable residents (under 5, 65+) | Block card | `8c208da` | |
| 6 | Where to act first: weights (heat, residents, vulnerability, cooling potential) | PLAN RESULTS → BUILD → "Where first: weights" | `f16ac49` | weights.png |
| 7 | Click a result card: formula, histogram, the blocks behind it | Click any of the 3 top cards | `017918b` | drill.png |
| 8 | Lasso selection; the cards count only the selection | TOOLS → Lasso (L) | `bc89922` | lasso.png |
| 9 | Filter blocks with a histogram (°C, exposure, residents, hot days) | TOOLS → Filter blocks | `a582a93` | filter.png |
| 10 | Save / open a plan file (blocks, view, camera, selection) | TOOLS → Plan file | `3debe91` | planfile.png |
| 11 | Export: map PNG and blocks GeoJSON (WGS 84) | TOOLS → Export | `f406252` | |
| 12 | Open space (SDG 11.7.1) before / after the plan | PLAN RESULTS | `ded20d8` | openspace.png |
| 13 | Where street trees can go (OSM kerbs) | Trees on the map; block card; PLAN RESULTS | `7b834da` | trees.png |
| 14 | Tree age 1 / 10 / 20 years | Legend, TREE AGE row | `1c22eb3` | treeage.png |
| 15 | Present mode | F5, or TOOLS → Present | `3e9e8fa` | present3.png, present5.png |
| 16 | Residents as dots, coloured by excess heat | R, or TOOLS → Residents | `b8da128` | residents.png |
| 17 | Walk to the nearest clinic and cool public place (OSM) | Block card; pins with the resident dots | `c75cac3` | residents.png |

## Findings worth knowing (numbers for Nasr City)

- **Vulnerability (#5): no 1–5 score.** WorldPop's age data spreads one regional age mix over
  its residents layer, so inside the district the share of under-5s + 65+ is almost constant
  (11.4–11.7%; 90th / 10th percentile = 1.025). Ranking blocks on it would rank noise, so the
  app shows the counts only (6,770 under 5, 4,226 aged 65+ of 95,141), says why, and the
  Vulnerable weight in #6 is switched off. A real score needs census-tract age data (CAPMAS).
- **Hottest days (#4):** 32 of 43 summer scenes are clear over the district; the median matches
  the map to +0.02 °C; the hottest 5% of days are on average **+3.4 °C** above the median.
- **Open space (#12):** OSM public open space is **6.2%** of the land (UN-Habitat's guide: 15–20%).
  Small OSM "garden" strips are everywhere (99.7% of residents within 400 m of one), so the access
  figure is WHO Europe's: residents within 300 m of a space of **1 ha or more: 58%**. Roofs + pocket
  parks on the riskiest third take this to 7.2% and 74%.
- **Street trees (#13):** 13,462 kerb spots (8 m apart, off crossings, carriageways and
  buildings), median 24 per block. For the targeted plan the model's canopy needs more trees than
  the kerbs of those blocks hold; the panel says so in amber (the rest would have to go in
  yards, car parks or squares). This is a useful honesty check for the pitch.
- **Tree age (#14):** at 10 years trees give 36% of the mature cooling, at 1 year 6% (crown
  1.2 m → 6 m over 20 years, an assumption stated in the app). Mature stays the default.
- **Help nearby (#17):** OSM has 39 clinics / hospitals / doctors and 57 cool public places
  (malls, libraries, community centres, mosques and churches) around the district. On the OSM
  footpath network the median walk is **497 m** to a clinic (84% of residents within 800 m)
  and **453 m** to a cool place (96% within 800 m). OSM misses some places, so these walks are
  upper bounds; opening hours and whether a mosque is open to all for cooling are not known.

## Choices I made (easy to change)

- **Everything new is opt-in.** Nothing changes the default map or the plan numbers unless you
  switch it on (classes, hot days, weights, tree age, filter, dots).
- **Tools panel:** one new panel (button left of ASK) holds lasso, filter, plan files, exports,
  residents and present. It takes the same place as PLAN RESULTS / ASK, one at a time.
- **Plan files** are JSON in `Documents\CoolCairo\plans`; a plan only opens in the district it
  was made for. Exports go to `Documents\CoolCairo\exports` like the v1.4 exports.
- **GeoJSON** is converted from UTM in the app (checked against pyproj to 1 cm). GeoTIFF and the
  flythrough video were not done.
- **Present mode** has 6 steps with this district's numbers. It does not include the globe fly-in
  (it starts at the district).
- **Residents as dots** are placed on the roofs of each block's buildings; the place inside a
  block is symbolic (the data is per block). The top colour band starts at 2 °C because no block
  is more than 2.3 °C above typical today.

## New data in `district.json` (additive)

Each script checks that every existing key and value is unchanged before writing, and writes
both `export/district.json` and the Unity copy. None of them reruns the analysis pipeline.

| Script | Adds | Source |
|---|---|---|
| `analysis/make_hot_days.py` | p95/p75/p25/min/max per block, scene count | Landsat scenes already on disk |
| `analysis/make_vulnerability.py` | under-5 and 65+ per block, share, (unused) score | WorldPop R2025A age, 100 m |
| `analysis/make_open_space.py` | open space m² per block, distances | OSM (Overpass) |
| `analysis/make_tree_spots.py` | kerb tree spots per block | OSM drive network + app footprints |
| `analysis/make_help_places.py` | walks to clinic / cool place, pins | OSM walk network |

`district.json` grew from 0.48 MB to 0.66 MB.

## Not done, and why

- **From the plan's "not doing" list:** local AI agent, ECOSTRESS night heat, ERA5 air
  temperature, 2050 toggle, spot-check mode, shade slider, flythrough video, Yale/GHSL/Meta canopy.
- **Vulnerability score:** see above (the data cannot support it here).
- **Known small thing:** the selected TREE button's sub-label is cut to "STREET TRE…" (also in v1.4).

## Tests

- Self-test: **243 / 243** on the last commit (`-selftest`, dev build). Each feature added its own
  checks in `Scripts/Intro/SelfTest.V15.cs`, e.g. the default weights reproduce the riskiest
  third exactly, a plan file round-trips every share, the GeoJSON has one polygon per block,
  present mode puts everything back, tree age 20 gives exactly the published effect.
- Every commit on the branch compiles on its own: **yes**. Each of the 16 commits after `9959463` was checked out in a separate worktree and compiled in Unity batch mode (0 `error CS`); the last one was also built and self-tested.

## Next steps for you

1. Try the dev build and look at the shots; anything you don't want, say so and I'll drop it.
2. If you are happy: merge `v1.5-features` into `master`, build the release build, tag v1.5.
3. For the pitch: the street-tree honesty check (#13) and open space (#12) are new, concrete
   numbers.
