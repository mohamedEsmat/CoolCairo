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
| PDF footer scope line: "for screening, not detailed design" | Boston, WRI | `9959463` (v1.5) |
| Heat-island index in the block card | Boston | `a0d9b11` (v1.5) |
| Risk classes: smooth, 5 fixed steps, or 5 same-count groups | NOAA HeatRisk, Kepler | `d1baf52` (v1.5) |
| Hottest days (95th percentile) and a spread box plot per block | WRI, AppEEARS | `8c00d88` (v1.5) |
| Heat-vulnerable residents (under 5, 65+) as counts; no 1–5 score (age share is flat, see v1.5 report) | NYC HVI, WorldPop | `8c208da` (v1.5) |
| Where to act first: weights that re-rank blocks | i-Tree Landscape, WRI Cool Cities Lab | `f16ac49` (v1.5) |
| Click a result card to see what drives it | ArcGIS Urban | `017918b` (v1.5) |
| Lasso a group of blocks; cards count only the selection | ArcGIS Urban, AppEEARS | `bc89922` (v1.5) |
| Filter blocks with a histogram | Kepler | `a582a93` (v1.5) |
| Save / open a plan file | Global Forest Watch | `3debe91` (v1.5) |
| Export: map PNG and blocks GeoJSON | — | `f406252` (v1.5) |
| Open space indicator (SDG 11.7.1) before / after | UN-Habitat | `ded20d8` (v1.5) |
| Where street trees can go (OSM kerbs) | WRI Cool Cities Lab | `7b834da` (v1.5) |
| Tree age 1 / 10 / 20 years | i-Tree Planting | `1c22eb3` (v1.5) |
| Present mode (F5) | StoryMaps | `3e9e8fa` (v1.5) |
| Residents as dots, coloured by excess heat (R) | deck.gl | `b8da128` (v1.5) |
| Walk to the nearest clinic and cool public place (OSM) | — | `c75cac3` (v1.5) |
| Short block card (6 lines) and a DETAILS window with everything about the block | ArcGIS Urban | `216266f` (v1.6) |
| Clean map: slim left dock (VIEW, PAINT, TOOLS, ASK, PLAN), one panel at a time; colour-key options fold away | Kepler, deck.gl | `6cf1cbb`, `2078531` (v1.6) |
| Satellite photo ground under the blocks, and photo vs layer drag-compare in the analysis maps | NASA Earth Observatory | `36cd861`, `d327bcc` (v1.6) |
| Camera presets: 3D, TOP (north up) and LOW, keys 1 / 2 / 3 | Google Earth | `6c03bcc` (v1.6) |
| Plan safeguards: effect cap, Cairo's value for thin cities, area-of-applicability check | Meyer & Pebesma 2021 | `f23f700` (v1.10) |

## Left from the top 8 (the rest are done in v1.5)

| # | Feature | Type | Borrowed from | Effort |
|---|---|---|---|---|
| 7 | **Night heat**: evening/night surface-heat view from ECOSTRESS (70 m), filling the "daytime only" gap | Data | ECOSTRESS, Boston | L |

## Logic

- [x] **Heat-island index**: how much hotter a block is than the district's coolest blocks (Boston). **S**
- [x] **Hottest-days option**: also show the 95th-percentile surface temperature, not only the median (WRI). **S**
- [x] **Open space indicator (UN SDG 11.7.1)** before and after a plan, using pocket parks (UN-Habitat). **S**
- [x] **Tree benefits over time**: years slider (1 / 10 / 20) plus tree loss %, because trees grow and roofs don't (i-Tree Planting). **M**
- [x] **Where trees can actually go**: stop painting trees where they can't fit, e.g. away from buildings and intersections (WRI Cool Cities Lab rules). **M**
- [x] **Confidence from agreement**: a block is more trusted where EnMAP, Sentinel-2 and Landsat agree (Global Forest Watch). **M** *(Done in v1.12: Data confidence → CHECK → 3 satellites agree?, vegetation and sand shares; 14 % agree, 67 % partly, 19 % disagree.)*
- [x] **Spot-check mode**: classify ~100 random points by eye against the EnMAP materials, giving an accuracy number for the TESTED badge (i-Tree Canopy). **M** *(Done in v1.12: MENU → spot-check 20 random blocks on the Sentinel-2 photo; the tally shows next to the trust badge, with the 150-point blind check for Cairo.)*
- [x] **2050 hot-day toggle** from climate projections (Boston, World Bank climate portal). **L** *(Done in v1.12: SUMMERS → ~2045, +1.5 °C from 7 CMIP6 HighResMIP models via Open-Meteo; hot days 9 → 23 per summer.)*

## Data (all free)

- [ ] **ECOSTRESS** night surface temperature (70 m; *done for Nasr City, TIME → Night*) and water-stress maps (where trees would need the most water).
- [ ] **ERA5-Land** hourly air temperature (~9 km), for an honest "surface vs air" side panel.
- [x] **WorldPop age/sex** (100 m), for the vulnerability score (#3).
- [x] **Meta/WRI tree canopy height** (1 m) and **ESA WorldCover** (10 m), to separate street trees from parks. *(Done in v1.12: Materials → LAYER → Land cover / Tree canopy.)*
- [ ] **Yale Global Surface UHI** (day/night, 10,000+ cities), for a city comparison card. *(Partly, v1.12: a heat-island line by Yale's method on our own Landsat, −4.0 °C by day; no city comparison yet.)*
- [ ] **GHSL** building height, building age and urban centres, for a context card on any searched city. *(Partly, v1.12: built-up 1975–2020 and degree of urbanisation for Cairo; heights were already used; not yet for any searched city.)*
- [x] **OpenStreetMap** clinics and cooling places, with walking distance from the riskiest blocks.

## UI/UX

- [x] **Scope line in the PDF footer**, e.g. "for screening, not detailed design" (Boston, WRI). **S**
- [x] **Fixed 5-step risk colours** (green / yellow / orange / red / magenta) with plain words (NOAA HeatRisk). **S**
- [x] **Equal-count colour bins** as an option, so a few extreme blocks don't wash out the map (Kepler). **S**
- [x] **Spread per block**: a box plot of all summer scenes in the block card, not only the median (AppEEARS). **S**
- [x] **Present mode**: step through globe → district → hottest blocks → plan → result, with a caption at each stop (StoryMaps). **M**
- [x] **Filter blocks**, e.g. above 47 °C and more than 200 residents, with a histogram (Kepler). **M**
- [x] **Scene playback**: animate surface temperature across all 2023–25 summer scenes (Kepler, Copernicus Climate Pulse). **M** *(Done in v1.12: Surface heat → DAYS → Each scene, 32 scenes, ◀ ▶ and Play.)*
- [x] **Residents as dots** that turn from red to blue when cooled (deck.gl). **M**
- [x] **Save or share a plan file** that restores camera, view and painted blocks (Global Forest Watch). **M**
- [x] **More export formats**: PNG snapshot, flythrough video, GeoJSON/GeoTIFF. *(PNG and GeoJSON done in v1.5; video and GeoTIFF left.)* **M** *(Done in v1.12: Grid GeoTIFF and a flythrough video, Motion-JPEG AVI.)*
- [x] **Shade slider** by hour of day over the 3D blocks (deck.gl Radiance). **L** *(Done in v1.12: Materials → LAYER → Shade, 07:00–18:00 on 15 July; the scene's sun follows.)*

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

The first order (scope line, heat-island index, p95, box plot, then vulnerability and "where to act
first") was all built in v1.5. What is left is tracked on the master list
(`CoolCairo_pitch/ALL_REMAINING_POINTS.md`, section 5), where night heat (ECOSTRESS) comes first.

## Worth knowing

- **WRI Cool Cities Lab** (coolcities.wri.org) is the closest thing to Cool Cairo: composite
  priority indices, tree-placement rules, a "feels-like" index from shade modelling. Study it; a
  possible competitor or partner for the pitch.
- **Resource Watch is being archived**: don't use its data.
- **Global Forest Watch now redirects to globalnaturewatch.org.**
- Some details were not checked on the live sites (JavaScript-only or blocked pages). None of the
  top 8 depends on them.
