# Cool Cairo — feature ideas

Collected from a review of 20 heat, planning and map platforms (Dec 2026). Effort is a rough
guess: **S** about a day, **M** a few days, **L** a week or more.

## Done

| Feature | Borrowed from | Commit |
|---|---|---|
| Block vs district median in each block card, with a caveat line | NYC Heat Vulnerability Index | `a42a822` |
| (i) button on every layer: source, dates, resolution, known error; same strip in the PDF | Global Forest Watch, NASA, Resource Watch | `f7faa9b` |
| "Today" as a locked baseline column in COMPARE | ArcGIS Urban | `c06057b` |
| Before/after swipe (Swipe / Flip / 2-Up): Today vs plan, or plan A vs B | NASA Earth Observatory, StoryMaps swipe, Kepler split map | `2b7d1ee` |

## Left from the top 8

| # | Feature | Type | Borrowed from | Effort |
|---|---|---|---|---|
| 2 | **"Where to act first" sliders** replacing the fixed riskiest third: weight heat, residents, vulnerability and roof/tree opportunity; blocks re-rank live | Logic + UI | i-Tree Landscape, WRI Cool Cities Lab | M |
| 3 | **Vulnerability score 1–5**: share of under-5s and over-65s (WorldPop age data) on top of residents × °C | Logic + Data | NYC HVI, Boston, WRI | M |
| 5 | **Click a result card to see what drives it**: a histogram of blocks; hovering a bar lights those blocks in 3D; the formula is shown | UI/UX | ArcGIS Urban | M |
| 7 | **Night heat**: evening/night surface-heat view from ECOSTRESS (70 m), filling the "daytime only" gap | Data | ECOSTRESS, Boston | L |
| 8 | **Lasso a group of blocks** so the cards recompute for just that selection | UI/UX | ArcGIS Urban, AppEEARS | M |

## Logic

- [ ] **Heat-island index**: how much hotter a block is than the district's coolest blocks (Boston). **S**
- [ ] **Hottest-days option**: also show the 95th-percentile surface temperature, not only the median (WRI). **S**
- [ ] **Open space indicator (UN SDG 11.7.1)** before and after a plan, using pocket parks (UN-Habitat). **S**
- [ ] **Tree benefits over time**: years slider (1 / 10 / 20) plus tree loss %, because trees grow and roofs don't (i-Tree Planting). **M**
- [ ] **Where trees can actually go**: stop painting trees where they can't fit, e.g. away from buildings and intersections (WRI Cool Cities Lab rules). **M**
- [ ] **Confidence from agreement**: a block is more trusted where EnMAP, Sentinel-2 and Landsat agree (Global Forest Watch). **M**
- [ ] **Spot-check mode**: classify ~100 random points by eye against the EnMAP materials, giving an accuracy number for the TESTED badge (i-Tree Canopy). **M**
- [ ] **2050 hot-day toggle** from climate projections (Boston, World Bank climate portal). **L**

## Data (all free)

- [ ] **ECOSTRESS** night surface temperature (70 m) and water-stress maps (where trees would need the most water).
- [ ] **ERA5-Land** hourly air temperature (~9 km), for an honest "surface vs air" side panel.
- [ ] **WorldPop age/sex** (100 m), for the vulnerability score (#3).
- [ ] **Meta/WRI tree canopy height** (1 m) and **ESA WorldCover** (10 m), to separate street trees from parks.
- [ ] **Yale Global Surface UHI** (day/night, 10,000+ cities), for a city comparison card.
- [ ] **GHSL** building height, building age and urban centres, for a context card on any searched city.
- [ ] **OpenStreetMap** clinics and cooling places, with walking distance from the riskiest blocks.

## UI/UX

- [ ] **Scope line in the PDF footer**, e.g. "for screening, not detailed design" (Boston, WRI). **S**
- [ ] **Fixed 5-step risk colours** (green / yellow / orange / red / magenta) with plain words (NOAA HeatRisk). **S**
- [ ] **Equal-count colour bins** as an option, so a few extreme blocks don't wash out the map (Kepler). **S**
- [ ] **Spread per block**: a box plot of all summer scenes in the block card, not only the median (AppEEARS). **S**
- [ ] **Present mode**: step through globe → district → hottest blocks → plan → result, with a caption at each stop (StoryMaps). **M**
- [ ] **Filter blocks**, e.g. above 47 °C and more than 200 residents, with a histogram (Kepler). **M**
- [ ] **Scene playback**: animate surface temperature across all 2023–25 summer scenes (Kepler, Copernicus Climate Pulse). **M**
- [ ] **Residents as dots** that turn from red to blue when cooled (deck.gl). **M**
- [ ] **Save or share a plan file** that restores camera, view and painted blocks (Global Forest Watch). **M**
- [ ] **More export formats**: PNG snapshot, flythrough video, GeoJSON/GeoTIFF. **M**
- [ ] **Shade slider** by hour of day over the 3D blocks (deck.gl Radiance). **L**

## Later: local AI agent (offline, no API)

A chat in the app that answers questions about the district and the plan, and can act on request
("analyse this place", "plant trees on the 20 hottest blocks"). Runs on the PC, offline, no cloud
API. Until then the app has a rule-based assistant (ASK) that answers from the same live numbers.

- **Engine:** llama.cpp through LLMUnity (MIT), GGUF models, CPU or CUDA.
- **Grounded answers:** the model calls the app's own functions (block stats, plan summary, model
  accuracy, apply a measure) and words their results; it never makes up numbers.
- **Limit:** the chat works offline, but running a new analysis still needs internet (Landsat,
  Sentinel-2, OSM, WorldPop downloads).
- **Open decisions:**
  - [ ] Model size: ~3B (~2 GB, recommended), 1.5B (faster, weaker) or 7B (better, needs a GPU).
  - [ ] Shipping: one-time download on first use, bundled with the app, or both.
  - [ ] Powers: answer and act, answer only, or answer and suggest buttons the user clicks.

## Suggested order

1. **Small, no new data:** PDF scope line, heat-island index, hottest-days (p95) option, spread box
   plot. The last two need the per-scene values in the export; check that first.
2. **Bigger step:** #3 vulnerability score (WorldPop age), then #2 "where to act first" sliders on top
   of it. These two change the pitch the most.

## Worth knowing

- **WRI Cool Cities Lab** (coolcities.wri.org) is the closest thing to Cool Cairo: composite
  priority indices, tree-placement rules, a "feels-like" index from shade modelling. Study it; a
  possible competitor or partner for the pitch.
- **Resource Watch is being archived**: don't use its data.
- **Global Forest Watch now redirects to globalnaturewatch.org.**
- Some details were not checked on the live sites (JavaScript-only or blocked pages). None of the
  top 8 depends on them.
