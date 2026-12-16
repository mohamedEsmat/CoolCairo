# CoolCairo

[![Open the quick example in Colab](https://colab.research.google.com/assets/colab-badge.svg)](https://colab.research.google.com/github/mohamedEsmat/CoolCairo/blob/master/analysis/notebooks/00_quick_example.ipynb)

**Block-level urban heat decision support for MENA cities, starting with Nasr City, Cairo.**
Arab Youth Space Hackathon 2026 (UAE Space Agency / Space42), 813 Challenge. **Theme:** Urban Expansion, Land Use Change & Heat Risk. **Team 46**, Egypt.

CoolCairo maps summer heat risk block by block from free satellite data (how hot each 90 m block's surfaces get, what they are made of, and how many people live there) and gives city planners a 3D desktop app in which they paint cool roofs, street trees, cool pavements and pocket parks onto blocks and see the predicted effect live.

[![CoolCairo app v1.4: the targeted plan painted on Nasr City, −94 % heat exposure, 22,618 residents in cooled blocks](docs/demo/CoolCairo_demo_v1.4.jpg)](docs/demo/CoolCairo_demo_v1.4.mp4)
*Recorded on app v1.4, 30 s, no sound ([MP4](docs/demo/CoolCairo_demo_v1.4.mp4)): the fly-in to Nasr City, the heat and heat-risk views, the targeted plan (cool roofs, street trees, cool pavements on the riskiest third of blocks) painted block by block, and the result: 45.9 → 44.1 °C on the treated blocks, −94 % heat exposure, 22,618 residents in cooled blocks. App v1.8 (roofs filled from Google Open Buildings, street trees counting half their band-depth change) gives 45.9 → 43.9 °C and −94 % (−80 to −96 %) for the same plan.*

**Quick links:** [30 s demo clip, app v1.4 (MP4)](docs/demo/CoolCairo_demo_v1.4.mp4) · [full demo video (YouTube, earlier app version)](https://youtu.be/jkDC3HfMiQc) · [quick example notebook (runs in seconds, offline)](analysis/notebooks/00_quick_example.ipynb) · [upgrade results notebook (EnMAP plan, −94 %; Colab)](analysis/notebooks/07_upgrade_results.ipynb) · [slides, Dec 2026, app v1.4 numbers (PDF)](docs/CoolCairo_Slides.pdf) · [methodology report (PDF)](docs/CoolCairo_Methodology_Report.pdf) · [heat model worked by hand (PDF)](docs/CoolCairo_Heat_Model_Workbook.pdf) · [course methods notebook](analysis/notebooks/08_course_methods.ipynb) · [example results](results/summary.md)

**Download the app (Windows 10/11, 64-bit):** [CoolCairo-Windows-v1.8.zip (latest release)](https://github.com/mohamedEsmat/CoolCairo/releases/latest). Unzip, run `CoolCairo.exe`; no install or Unity needed. Windows may warn about an unknown publisher (the app is not code-signed): **More info › Run anyway**. Internet is optional (the start-up archive check falls back to the prepared data).

## 1. Business use case

- **User:** city and district planners: governorate planning departments, new-city developers, and climate-adaptation programmes that fund cooling.
- **Decision:** where to cool first, and with which measure in each block (cool roofs, street trees, cool pavements or pocket parks), so surface temperatures fall where people live, for their health and for the city's environment.
- **What they have today:** at best city-wide heat maps or individual site studies. Nothing shows, block by block, where heat, the surfaces causing it and the people exposed to it overlap, or what a measure would change before money is spent.
- **What CoolCairo gives them:** a ranked, block-level picture of heat risk and a tool to test plans. In Nasr City, treating only the riskiest third of blocks removes most of the district's heat exposure: **83%** with cool roofs + pocket parks in the Sentinel-2 proof of concept, and **94%** (80–95% from the weak to the strong end of the evidence) with cool roofs + street trees + cool pavements, the plan for the EnMAP hyperspectral materials (asphalt, not sand, is the large open hot surface). Cooling goes where it helps people most.
- **Business model:** heat-risk planning as a service, city by city: a setup fee per city and a yearly licence for updates, paid pilots, and plan reports for funded cooling programmes; input data is free, so costs are mainly team time and light cloud compute. First step: a pilot with one Cairo district authority or new-city developer.
- **SDG fit:** SDG 11 (sustainable cities), SDG 13 (climate action), SDG 3 (good health).

The app: at start-up it checks the real satellite archives for the scenes the analysis used, shows a MENA globe, flies into Nasr City and shows the district in 3D (about 3,700 buildings: OpenStreetMap, with Google / Microsoft outlines filling its gaps) with five views (surface materials from EnMAP hyperspectral data or Sentinel-2, switchable; surface heat, heat risk, urban growth 2016–2023; data confidence per block), the matching analysis maps, and four cooling tools with live result cards (average block temperature before → after, heat exposure, residents in cooled blocks).

## 2. The problem

> We want to **map** summer heat risk (land surface temperature, the surface materials driving it, and the residents exposed to it) in **fast-growing cities across the Middle East and North Africa**, starting with **Nasr City, Cairo** (June–August 2023–2025) as the first example, so that **city planners** can **decide which blocks to prioritise for cool roofs, street trees, cool pavements and pocket parks**.

- **What is wrong now:** cities across the region share desert climate, dark roofs and asphalt, sandy lots and fast growth onto the desert. A typical east-Cairo block reaches **45.7 °C** at the surface in summer, open desert 48.6 °C.
- **Scale:** the 13 × 13 km east-Cairo model area has 23,103 blocks and about 3.9 million residents; the Nasr City district shown in the app (2.2 × 2.2 km) has 95,141 residents and 4,738 person·°C of heat exposure. Building footprint grew 5.7% from 2016 to 2023, and the new blocks run about 1 °C hotter than established neighbourhoods.
- **Who is affected:** residents of dense blocks on hot surfaces, old and new; heat hits older people, young children and outdoor workers hardest.
- **Why satellite data:** only satellites measure surface temperature and surface materials for every block of a city, repeatedly and for free, and the same data covers every MENA city. A few weather stations cannot show block-to-block differences; a hyperspectral sensor (EnMAP) adds detail about which surfaces drive heat.

## 3. Data used

| Product | Provider and access | Dates | Processing level | Used for | Licence / attribution |
| --- | --- | --- | --- | --- | --- |
| Landsat 8/9 Collection 2, band ST_B10 | USGS, via Microsoft Planetary Computer | Jun–Aug 2023–2025, 65 scenes, scene cloud cover < 10% | Level-2 surface temperature (atmospherically corrected) | Summer surface temperature | Public domain (USGS) |
| Sentinel-2 MSI, bands B02 B03 B04 B08 B11 B12 + SCL | ESA Copernicus, via Microsoft Planetary Computer | Jun–Aug 2023–2025, 70 granules from 58 acquisition days, cloud cover < 10% | Level-2A surface reflectance | Surface materials, vegetation, app fly-in image | Contains modified Copernicus Sentinel data [2023–2025] |
| EnMAP hyperspectral | DLR EOC Geoservice (free account) | 22 Apr 2025, 1 scene | Level-2A surface reflectance, 30 m | Testing whether hyperspectral explains heat better | Contains modified EnMAP data © DLR [2025]; raw data may not be redistributed and is **not** in this repository |
| OpenStreetMap buildings | OpenStreetMap, via osmnx | extract of 23 Sep 2026, committed in [`data/osm/`](data/osm) (15,129 buildings) so results reproduce | Vector footprints, `height` / `building:levels` tags | Roofs vs ground, 3D buildings | © OpenStreetMap contributors, ODbL |
| Overture Maps buildings (Google Open Buildings, Microsoft ML Buildings outlines) | Overture Maps Foundation, public Parquet on S3 (`analysis/fetch_footprints.py`) | release 2026-11-18, committed in [`data/footprints/`](data/footprints) | Machine-learned building outlines | Footprints where OSM has none (Cairo) | ODbL |
| Google Open Buildings 2.5D Temporal | Google, public tiles | annual, 2016–2023 | 4 m building presence and height rasters | Building heights, urban growth | CC BY 4.0 |
| WorldPop Global2 R2025A | WorldPop | 2024 | 100 m constrained population | Residents per block | CC BY 4.0 |
| GHSL R2023A (GHS-BUILT-H 2018, GHS-BUILT-S 2020, GHS-POP 2025) | European Commission JRC, public tiles | 2018–2025 | 100 m global building height, built-up surface, population | Fallbacks: heights where OSM and Open Buildings have none, footprint check where Open Buildings is missing, residents where WorldPop is missing | CC BY 4.0 |
| NOAA Integrated Surface Database (Global Hourly), station 623660 Cairo International Airport | NOAA NCEI, public files on the NOAA Open Data bucket (`analysis/air_check.py`) | Jun–Aug 2023–2025, hourly | Station reports (METAR), whole °C | Air-temperature check only | Public (U.S. Government) |
| NASA Blue Marble | NASA Earth Observatory | July 2004 | True-colour mosaic | App globe only | Public domain |

**Why EnMAP and not Satellite 813:** 813 hyperspectral imagery of a team's own study area is available only in the incubation phase (organizers' answer to our question, 1 Oct 2026), so the PoC uses EnMAP, the closest freely available hyperspectral data; 813 data for Cairo is our first incubation step.

No account or API key is needed except for EnMAP (optional, see [Installation](#5-installation)). Intervention effects, costs researched for later and all literature sources: [`docs/intervention_research.md`](docs/intervention_research.md); every parameter below is in [`analysis/config/aoi.yaml`](analysis/config/aoi.yaml) with its source.

## 4. Technical approach

In execution order (code in `analysis/src/coolcairo`, run by `analysis/run_pipeline.py` or notebooks 01–06):

1. **Areas and grid.** Model area: east Cairo (31.26–31.40° E, 30.00–30.12° N; Heliopolis, Nasr City, Abbassia), where the model learns. Display district: Nasr City (24 × 24 blocks). All data on one grid in UTM 36N (EPSG:32636); **90 m blocks** = 3 × 3 Landsat pixels = 9 × 9 Sentinel-2 pixels, matching the thermal band's resolution.
2. **Surface temperature (Landsat).** Every summer scene 2023–2025 with < 10% cloud; clouds removed per pixel with the QA_PIXEL band (fill, dilated cloud, cirrus, cloud, cloud shadow); value × 0.00341802 + 149.0 − 273.15 = °C; **median per pixel** across the 65 scenes.
3. **Surface materials (Sentinel-2).** Same window; per-pixel mask from the scene classification layer (no data, saturated, shadow, cloud, cirrus); median composite at 10 m. Rules: **NDVI > 0.30** → vegetation; brightness (mean of B02, B03, B04) **≤ 0.14** → dark (asphalt, dark roofs); bright pixels with Bare Soil Index ((B11 + B04) − (B08 + B02)) / ((B11 + B04) + (B08 + B02)) **> 0.137** → sand (the cut-off that best separates roofs from open ground, 75% balanced accuracy); the rest → pale surfaces.
4. **Buildings.** OpenStreetMap footprints (the committed 23 Sep 2026 extract; `osm_refresh: true` in the config downloads live OSM instead) split each block into roof and ground, so dark and pale pixels become dark/pale roofs vs dark ground; sand counts only outside footprints. Heights: OSM `height` → `building:levels` × 3.2 m → Google Open Buildings 2.5D (median of at least 3 pixels in the footprint) → GHSL GHS-BUILT-H 100 m average height at the footprint's centre (`ghsl_heights`; off for Cairo so the published numbers stay, on for the other cities) → default 5 storeys. Each building keeps its height source. **Roof fill** (`roof_presence_fill`, Dec 2026): a block's roof area also counts the 4 m cells Google Open Buildings 2023 sees as built (presence ≥ 0.5) where no footprint lies, because footprints still miss dense housing; a blind check of 150 points against high-resolution imagery matched this roof cover at r 0.83 (footprints alone 0.64). Heights stay footprint-based.
5. **Block table.** Per block: share of area of each surface, building cover, mean height, mean NDVI, median surface temperature, and residents (WorldPop resampled by area, totals kept within 0.3%; GHSL GHS-POP 2025 when a country has no WorldPop file).
   **Data confidence** (`quality.py`): every display block gets high / medium / low from its weakest input. Footprints: OSM footprint area vs the built-up area seen from space (Google Open Buildings 2023 presence, else GHSL built-up surface, which reads about 40% higher in Nasr City); under 40% mapped = low, under 70% = medium. Heights: at least 70% of footprint area with a measured height = high, at least 70% once GHSL is added = medium, else low. Residents: WorldPop = high, GHS-POP = medium. Blocks with almost nothing built count as complete. The label is about inputs; the heat model's own error is reported separately.
6. **Heat model.** Linear regression: surface temperature ~ vegetation + dark roof + dark ground + sand + building cover + mean height, on the **14,986 urban blocks** (≥ 10% building cover). Tested with **spatial cross-validation**: 5 folds of whole 1 km tiles, because neighbouring blocks share heat. Linear on purpose: the app computes every effect as a weighted sum.
7. **Heat risk.** Heat exposure = residents × max(0, block temperature − **45.8 °C**), the median of the urban blocks (person·°C).
8. **Cooling measures** (°C per unit of block area converted):
   - **Cool roofs:** −8 °C per unit of albedo (Wang, Huang & Li 2020, *GRL* 47) × albedo 0.12 → 0.70 for dark roofs (**−4.64**) and 0.25 → 0.70 for pale roofs (**−3.60**). Published values: the fitted dark-roof coefficient was implausible (shadow read as dark roof) until the roof fill, and dark roofs are only about 1% of the district.
   - **In practice:** reflective coatings are proven and entering mass production. A radiative-cooling coating kept roofs about 24 °C cooler at the surface than concrete in a 2.5-year Hong Kong field trial and cut air-conditioning energy by 10% ([PolyU 2024](https://www.polyu.edu.hk/rio/news/2024/20240924---polyu-researchers-unveil-novel-carbon-dots-driven-green-radiative-cooling-coating/)); a similar paint entered mass production in China in 2026, reported as up to 25 °C cooler on surfaces ([SCMP 2026](https://www.scmp.com/news/china/science/article/3367812/chinese-paint-cuts-wall-temperature-25-degrees-celsius-summer-test-report), not yet independently verified). These are peak temperatures of the coated surface itself, not comparable with our block-average summer medians; such coatings are stronger than the white paint we model, so our cool-roof effects are conservative.
   - **Cool pavements:** same physics, asphalt albedo 0.12 → 0.40 (**−2.24**).
   - **Street trees:** our model, vegetation minus dark ground (**−3.50**), on up to 25% of dark ground.
   - **Pocket parks:** our model, vegetation minus sand (**−6.29**), on up to 50% of sand.
9. **Urban growth.** Google Open Buildings presence ≥ 0.5 per 4 m pixel = built; a block is built-up at ≥ 10% cover; classes 2016 → 2023: newly built, denser (+5 points), built before, still open.
10. **Hyperspectral test.** EnMAP block spectra vs Sentinel-2 bands vs EnMAP reduced to Sentinel-2's bands, same blocks and same spatial cross-validation (notebook 05).
11. **EnMAP materials and heat model** ([`docs/spectral_library/`](docs/spectral_library/README.md)). A spectral library of **47 EnMAP pixels, each confirmed by eye** against high-resolution imagery: sand / bare ground, pale roof, dusty roof, asphalt / paved, vegetation, plus a flat shade spectrum. Each 30 m pixel is unmixed into these six fractions (fully constrained least squares) and averaged per 90 m block. The heat model fitted on the fractions plus buildings scored spatial-CV **R² 0.42** (MAE 1.06 °C) vs **0.39** (1.08 °C) for the Sentinel-2 shares, on the same blocks and held-out 1 km tiles. **Heat model v2** (app v1.4) smooths the fractions to Landsat's ~100 m thermal footprint (Gaussian, FWHM 100 m: the 30 m fractions are sharper than the temperatures they explain) and adds three SWIR absorption depths (1730, 2310, 2340 nm): **R² 0.52** (MAE 0.97 °C), 0.52 with 2 km and 3 km test tiles too. It still takes a plan as input, one coefficient per material. In the app (Cairo's default; Sentinel-2 one click away), footprints still say where roofs are and EnMAP says what they are made of; asphalt and sand are capped at the ground share of the block. Albedos are measured from the library spectra (solar-weighted): pale roof 0.35, dusty roof 0.27, asphalt 0.18. Effects per unit of block area, strong end of the evidence (weak end in brackets): cool roofs −8 °C per unit of albedo to 0.70 (−4) (dusty **−3.41** (−1.71), pale **−2.79** (−1.39)), cool pavements to 0.40 (**−1.76** (−0.88)), street trees vegetation minus asphalt (**−5.79**, range −3.92 to −8.34), pocket parks vegetation minus sand (**−9.94**, −8.88 to −11.93). Greening also changes the three absorption depths, from the asphalt (or sand) library spectrum to vegetation's, because the 1730 nm depth tracks vegetation. Since app v1.8 the central value counts half of that change and the range runs from none (−3.92) to all of it (−7.66, widened by the model's uncertainty to −8.34): a model on the whole EnMAP spectrum gives −3.9 °C for the same change, and Landsat's past greening (2016–18 to 2023–25) cooled about 1.7 times less per unit of vegetation than heat model v2 predicts. Every plan in the app is shown with this range.
12. **Sub-pixel roof detection (ACE)** (`detect.py`, `make_ace_map.py`, course notebook 14). Four detectors (spectral angle, matched filter, CEM, ACE) with the background covariance shrunk towards the identity (λ = 0.001). Target: one large bright roof from the library (3 × 3 pixels): a signature from 4 of its pixels, the other 5 mixed into real background pixels at 2–30% of a pixel to benchmark the detectors (implantation). ACE then maps the whole scene (threshold: 99.8th percentile of background scores), and the sites go to a blind check sheet with hidden control roofs in [`docs/ace/`](docs/ace/).
13. **Robustness checks** (`robustness.py`, `make_robustness.py`, course week 3 session 1). The heat models are re-scored with a buffer between training and test tiles (training blocks within 100–500 m of a held-out tile dropped), next to a random forest on the same features, and the Cairo model is applied unchanged to the four test cities (domain shift). Outputs in [`docs/robustness/`](docs/robustness/).
14. **Export and app.** Nasr City's 576 blocks, 3,688 buildings, the model coefficients and data sources go to `export/district.json`; the Unity 6 app reads it and evaluates the same model live.

## 5. Installation

Requires **Python 3.12**. With [uv](https://docs.astral.sh/uv/) (recommended; installs Python 3.12 and the exact locked versions):

```bash
git clone https://github.com/mohamedEsmat/CoolCairo.git
cd CoolCairo/analysis
uv sync
```

With pip (versions pinned in `requirements.txt`):

```bash
git clone https://github.com/mohamedEsmat/CoolCairo.git
cd CoolCairo
python3.12 -m venv .venv
.venv\Scripts\activate                 # macOS / Linux: source .venv/bin/activate
pip install -r requirements.txt
pip install --no-deps -e ./analysis
```

With conda or mamba: `conda env create -f environment.yml`, then `conda activate coolcairo` (same pinned versions). In Google Colab: click the badge at the top; the notebook's first cell installs everything.

No environment variables or API keys are needed. **EnMAP is optional:** it needs a free DLR EOC Geoservice account subscribed to the "EnMAP Access Service"; download the files for the scene in `analysis/config/enmap_scenes.txt` into `analysis/data/enmap/`. Without them the pipeline, notebooks 01–04 and 06 and the example run, and skip the hyperspectral results; only notebook 05 and the report script need them.

**The app** needs no installation: [download it](https://github.com/mohamedEsmat/CoolCairo/releases/latest) as above. To build it yourself: open `unity/` in Unity 6000.0.83f1, run **CoolCairo → Setup project and scene**, then **CoolCairo → Build Windows desktop app** (output `unity/Builds/Windows/CoolCairo.exe`).

## 6. How to run

**Start here: the quick example** (nothing to edit, offline, about **10 seconds**):

```bash
cd analysis
uv run jupyter lab notebooks/00_quick_example.ipynb
```

Run all cells (Kernel › Restart Kernel and Run All Cells). It reads `data/sample_input/blocks_east_cairo.csv`, fits the heat model, computes the cooling effects, Nasr City's heat risk and urban growth, and writes [`results/`](results/summary.md): `model_fit.json`, `heat_risk_nasr_city.json`, two CSV tables, three maps and `summary.md`; the maps also appear in the notebook. The same steps as a script: `uv run python run_example.py`. Without uv, run the same commands without `uv run` inside the activated environment.

**The full pipeline from satellite archives** (notebooks 01–06 in order, or headless):

```bash
uv run python run_pipeline.py          # stream data, fit model, write export/district.json
uv run pytest                          # unit tests (40), including the example's numbers
uv run python air_check.py             # surface vs air temperature check, results/air_temperature_check.*
uv run python make_ace_map.py          # ACE benchmark and blind check sheet in docs/ace/ (needs the EnMAP files)
uv run python make_robustness.py       # buffer, random forest and domain-shift checks in docs/robustness/ (needs all five cities)
uv run python report/build_report.py   # methodology report PDF in docs/ (needs the EnMAP files)
```

The first run streams about 1 GB from the public archives into `analysis/data/` (a cache, git-ignored); later runs read the cache. **Tested on a second, clean Windows machine** (8 Oct 2026, fresh clone, `uv sync`, each notebook run from a restarted kernel): all six ran without errors in about **29 minutes** in total (01: 18 min, mostly downloads; 06: 7.5 min; 04: 2.3 min; 02, 03 and 05 under a minute). No GPU needed.

**The app:** run `CoolCairo.exe` and choose a live city on the globe: Cairo (Nasr City) or one of four test cities, or type a city name or coordinates in **SEARCH** (it flies to the place, and to its district if we have analysed one; place names from OpenStreetMap Nominatim). The trust badge under each city's name says **TESTED** (Cairo: library checked by eye, model tested) or **CHECKS PENDING** (the other cities). Its loading screen checks the satellite scenes against the archive live and lists which data the city has; **Space** skips the loading screen and the fly-in. Then switch views on the left, paint with the tools at the bottom (left-drag paint, right-drag erase, Alt-drag or middle-drag orbit, scroll zoom), read the result cards at the top right (with a plan, the temperature card shows the treated blocks), and close the app with **EXIT** (top right next to GLOBE, bottom right on the globe; a second click within 3 s confirms). Press **P** (or **PLAN RESULTS** under the cards) for the plan panel: heat exposure removed so far and residents in above-typical heat, a one-click targeted plan on the riskiest third of blocks (with EnMAP materials: cool roofs + street trees + cool pavements, −94%, −80 to −96% from weak to strong evidence; with Sentinel-2: the proof of concept's cool roofs + pocket parks, −89%; switch with **DATA** in the Materials view; **Build plan** defaults to the same plan), each measure's share of the removal, one measure everywhere vs your plan; **Build plan** to choose measures, ranking (heat risk, temperature, residents or cooling potential), share of blocks and adoption with a live preview; and the ten riskiest blocks (click one to fly there: the block stays outlined and its info card stays open until Esc). Every plan shows its capital cost (low–high, from published unit costs: [`docs/unit_costs_sources.md`](docs/unit_costs_sources.md); USD at each source's price year, capital only). **COMPARE** saves two plans as A and B side by side and loads either back; **EXPORT** writes a summary CSV, a per-block CSV and a one-page report (PNG + PDF) to `Documents/CoolCairo/exports`. The analysis maps (**Analysis maps for this view** in the sidebar) follow the materials button: EnMAP model fit and measure charts with EnMAP, the Sentinel-2 ones otherwise. **C** (or the ROOF COAT row) switches cool roofs between standard white paint (albedo 0.70) and a high-performance radiative-cooling coating (0.90), a sensitivity test since Cairo dust lowers both. `CoolCairo.exe -selftest -logFile selftest.log` runs 264 automated checks and exits with code 0 when all pass; `-screenshots <folder>` takes the screenshots used in the report; `-demoshot <file.png>` saves the plan view used on the slides; `-record <folder>` plays a scripted tour and saves every frame at 30 fps (the demo clip above is cut from it; `-recordPlan A3=7.5,A4=9,...` sets scene lengths); `-autotest` drives the whole flow in a loop.

**More cities (pipeline test, not validated):** the same pipeline and settings run for Casablanca (Hay Mohammadi), Algiers (Bab El Oued), Dubai (Al Karama) and Riyadh (Al Malaz): configs `analysis/config/aoi_<city>.yaml` (written by `make_city_configs.py`), run with `COOLCAIRO_CONFIG=config/aoi_<city>.yaml COOLCAIRO_DATA_DIR=data/<city> COOLCAIRO_EXPORT_DIR=../export/<city> python run_pipeline.py`, analysis maps by `report/city_figures.py`, the app's globe images by `report/app_images.py`. Spatial-CV R²: Casablanca 0.21, Algiers 0.16, Dubai 0.17, Riyadh 0.24 (Cairo 0.39). Google Open Buildings covers Algiers (71% of heights) but not Casablanca, Dubai or Riyadh, which have no growth view; their heights now come from GHSL 100 m (96–100% of buildings, was the 5-storey default; R² moved by at most 0.01). Data confidence (share of blocks high / medium / low): Cairo 66 / 34 / 0%, Algiers 81 / 15 / 4%, Casablanca 9 / 21 / 70%, Dubai 11 / 74 / 15%, Riyadh 2 / 42 / 57%; the low blocks are almost all missing OpenStreetMap footprints (only Cairo has the Overture fill so far). Algiers has growth 2016–2023 (sea blocks, NDVI < 0, are left out of the growth classes: `growth.exclude_water`). EnMAP (one daytime scene each, `config/enmap_scenes_<city>.txt`): R² with our features + spectra, Sentinel-2 vs EnMAP, Algiers 0.26 → 0.49 (30 May 2024), Dubai 0.31 → 0.63 (5 Aug 2022), Riyadh 0.37 → 0.52 (29 Mar 2023); Casablanca's only daytime scene (17 Jan 2024) has cloud over the district and is not used.

**Where things are:**

| Path | What |
| --- | --- |
| `analysis/notebooks` | 00 quick example (offline, with outputs) · 01 data · 02 classification and M2 spot check · 03 model and heat risk · 04 export · 05 hyperspectral value · 06 urban growth · 07 upgrade results (EnMAP plan) · 08 course methods (hyperspectral course, Nov 2026) |
| `analysis/checks` | Four checks of the course's warnings against our pipeline (spectral response, cloud mask on desert, band noise, label quality); results in its README |
| `analysis/src/coolcairo` | Pipeline modules; notebooks are thin drivers |
| `analysis/config/aoi.yaml` | Areas, dates, thresholds and every literature value, with sources |
| `data/sample_input` | Example input; `analysis/make_sample.py` recreates it |
| `data/osm` | The OpenStreetMap building extract behind the published results (ODbL) |
| `results` | Example output, written by notebook 00 / `analysis/run_example.py` |
| `export/district.json` | Handoff from the analysis to the app |
| `unity/Assets/CoolCairo` | The app: globe intro, 3D district, cooling tools, UI |
| `docs` | Slides, methodology report and hand-worked heat model workbook (PDF), research notes, M2 spot-check sheet, ACE blind check sheet (`docs/ace/`), robustness checks (`docs/robustness/`), EnMAP licence |

## 7. Example input and output

**Input:** [`data/sample_input/`](data/sample_input/README.md), real data clipped to our area: `blocks_east_cairo.csv` (every 90 m block of the east-Cairo model area: surface shares, building height, summer surface temperature, residents, building cover 2016/2023; 2.7 MB), plus Landsat surface temperature, a 6-band Sentinel-2 composite and building footprints for Nasr City (`nasr_city/`). No EnMAP data (licence).

**Output:** [`results/`](results/summary.md), written by notebook 00. The numbers match the report and the app; `uv run pytest` checks that.

| Result (from the example data) | Value |
| --- | --- |
| Heat model, spatial cross-validated R² | 0.34 (±1.2 °C, 12,451 blocks) |
| Nasr City heat exposure today | 4,738 person·°C (95,141 residents) |
| One measure in every block | cool roofs −68%, street trees −26%, cool pavements −55%, pocket parks −54% |
| Cool roofs + pocket parks on the riskiest third of blocks | −89% (4,738 → 530 person·°C, 22,618 residents in cooled blocks) |
| Same, with EnMAP materials and heat model v2 (R² 0.52 vs 0.39) | one measure everywhere: cool roofs −63%, street trees −57%, cool pavements −65%, pocket parks −33%; targeted plan, cool roofs + street trees + cool pavements on the riskiest third: **−94%** (−80 to −96% weak to strong evidence; 4,738 → 292 person·°C, 22,618 residents in cooled blocks); the PoC's roofs + parks would give −76% |
| Urban growth 2016–2023 | +5.7% building footprint, 988 newly built blocks at 46.9 °C vs 46.0 °C established |

![Nasr City heat exposure per 90 m block, today](results/nasr_city_heat_exposure.png)

## 8. Results and limitations

**What we measured:**

- **Heat model, step by step:** the same linear model, scored the same way (1 km tiles held out), with better inputs each time: **0.25** in the proof of concept (Sentinel-2 materials, OpenStreetMap buildings only, 2,538 urban blocks) → **0.34** with Google / Microsoft outlines filling OSM's gaps (12,451 blocks) → **0.39** with roofs the outlines still miss filled from Open Buildings presence (14,986 blocks, Dec 2026) → **0.42** with EnMAP unmixing fractions instead of Sentinel-2 classes (the app's model in v1.3) → **0.52** (MAE 0.97 °C) with heat model v2: fractions smoothed to Landsat's 100 m thermal footprint plus three SWIR absorption depths (the app's model since v1.4). The full EnMAP spectrum reaches 0.67 (±2.1 °C) but cannot take a plan as input. The other cities with EnMAP, on Cairo's library: Algiers 0.48, Dubai 0.37, Riyadh 0.47 (Sentinel-2: 0.16, 0.16, 0.24). Details: methodology report Section 4.6 and the [workbook](docs/CoolCairo_Heat_Model_Workbook.pdf).
- **Heat model (Sentinel-2 step):** spatial cross-validated R² **0.39**, mean error ±1.1 °C (14,986 urban blocks, 1 km tiles held out). Vegetation cools (−3.5 °C for a fully green block vs pale ground), sand heats (+2.7 °C).
- **Hyperspectral adds value for heat:** with our features, EnMAP block spectra explain block surface temperature at R² **0.67** vs **0.42** with Sentinel-2. Spectra alone: **0.61** for EnMAP's full spectrum vs **0.29** for the same scene reduced to Sentinel-2's bands, so the gain comes from spectral detail, not the sensor or date. The advantage holds with 2–3 km held-out tiles, and it does not depend on how the spectra are compressed: with Minimum Noise Fraction (MNF, the course's noise-aware method) or standardised PCA, 20 components give 0.56–0.57 and 48 give 0.63–0.64 with our features, both below ridge regression on all bands (`separability.compression_check`, report Table 4). For separating buildings from desert, EnMAP adds nothing beyond the Sentinel-2 summer composite (MNF 0.83 vs PCA 0.82, within the spread between folds). See notebook 05.
- **Sub-pixel roofs (ACE):** a roof that fills a tenth of a pixel is found **73%** of the time by ACE, against **3%** by the spectral angle (24% matched filter, 5% CEM), with 1% false alarms; at 20% fill ACE finds 99%. This is the course's ranking on our own scene, and an upper bound (linear mixing, targets from the same roof). On the map ACE flags 440 pixels in 82 sites, 47% of them on building footprints. Whether these are metal roofs, and whether metal roofs explain why pale roofs are no cooler than dusty ones, is not known yet: 38 sites plus 12 hidden control roofs are being checked blind ([`docs/ace/implantation.csv`](docs/ace/implantation.csv), report Table 5).
- **Robustness (report 6.2, on the v1.3 models):** with a 200 m buffer between training and test tiles, so they never share a Landsat thermal pixel, every heat-model R² drops by at most **0.01** (0.39 → 0.39; EnMAP fractions 0.42 → 0.41; full spectra 0.67 → 0.66). A random forest on the same features scores higher (**0.50** Sentinel-2, **0.53** EnMAP fractions, vs 0.39 and 0.41 linear), so part of the effect is not linear; on the full spectra ridge stays ahead (0.66 vs 0.57). The app keeps the linear model because each measure is one visible coefficient. **Domain shift:** the Cairo model applied unchanged to Algiers, Casablanca, Dubai and Riyadh is 3.9–5.2 °C off and, even with that offset removed, explains almost none of the block pattern (R² −0.31 to 0.10); each city's own model trained on just 300 blocks gets 0.13–0.22 (full: 0.16–0.24). So the pipeline refits per city. Vegetation (−2.3 to −3.5 °C) and sand (+2.7 to +5.1 °C) act the same in all five cities; the dark-roof coefficient changes sign ([`docs/robustness/`](docs/robustness/), report Table 8).
- **Heat risk in Nasr City:** 95,141 residents, 4,738 person·°C today. One measure in every block (within its limits): −68% (cool roofs), −26% (street trees), −55% (cool pavements), −54% (pocket parks). Cool roofs and pocket parks on only the riskiest third of blocks: **−89%** (4,738 → 530 person·°C, 22,618 residents in cooled blocks).
- **With EnMAP materials** (the app's default for Cairo): EnMAP sees less sand (8% vs 13% of the district) and more asphalt (34% vs 18%) than the Sentinel-2 rules, and measures the roofs as already fairly bright (albedo 0.27–0.35, not the assumed 0.12–0.25). So with heat model v2 pocket parks matter less across the district (−33%, little sand to green), cool pavements and street trees more (−65%, −57%), and white roofs a little less (−63%). The PoC's roofs + parks plan would remove 76%. The app's targeted plan with EnMAP therefore adds both street measures on the asphalt to cool roofs: **cool roofs + street trees + cool pavements** on the riskiest third (**−94%**, −80 to −96% from weak to strong evidence, 4,738 → 292 person·°C, 22,618 residents in cooled blocks, about 108 ha coated or planted; pavements cover the asphalt the trees leave). For comparison, of all 15 combinations on the same blocks, pocket parks remove the most per hectare (−33% with about 5 ha) and street trees next (−57% with about 15 ha); cool roofs + street trees + pocket parks matches the targeted plan on less area (−93.8% either way, 69 vs 108 ha, but parks need land and water), cool roofs + cool pavements without trees −88% (108 ha, no irrigation), and all four measures −98% (about 112 ha). Riyadh is the exception: its riskiest blocks hold open sand, so its targeted plan adds pocket parks (−42%, −37 to −44%), and parks everywhere (−51%) beat it. The tree effect comes from the fitted model (vegetation vs asphalt blocks), not from measured street trees, and trees in Cairo need water: it is the least certain of the four effects.
- **Urban growth 2016–2023:** building footprint in east Cairo +5.7% (37.1 → 39.2 km²); 988 blocks turned from open land to built-up and now house about 61,000 residents. They average 46.9 °C, about 1 °C hotter than established neighbourhoods (46.0 °C) and cooler than open desert (48.6 °C). See notebook 06.

**How we validated it:**

- **Heat model:** spatial cross-validation (above), so the score reflects areas the model never saw.
- **Materials:** a spot check of 20 random points (fixed seed) against Google Maps satellite imagery (milestone M2) agrees at 16 of 18 judgeable points (89%); the misses are dusty asphalt and a dusty roof read as sand. The check was not blind (done by an AI assistant that could see the labels); details per point in [`docs/m2_spot_check.xlsx`](docs/m2_spot_check.xlsx).
- **Surface vs air temperature:** on 38 clear summer mornings (2023–2025), Nasr City's median Landsat surface was **13.1 °C hotter than the air** at Cairo Airport at the same time (± 1.7 °C), and hotter-surface mornings were hotter-air mornings (**r = 0.75** with air temperature at the overpass, 0.66 with the day's highest). One station cannot test block-to-block air differences. [`results/air_temperature_check.csv`](results/air_temperature_check.csv), report Section 6.1.
- **Building heights:** Google Open Buildings 2.5D vs 165 OSM-tagged heights: bias −1.4 m, mean error 6.2 m, r = 0.60.
- **App:** 264 automated checks run inside the built app (11 of them check that the EnMAP view reproduces the analysis figures); the example's numbers are checked by unit tests against the report.

**Where it breaks:**

- **Surface, not air, temperature.** Satellites measure how hot surfaces get, about 13 °C above the air in Nasr City on summer mornings; the only station with hourly data (Cairo Airport, about 10 km away) confirms the day-to-day link but cannot check block-to-block air differences. Studies suggest city-wide cool roofs lower air temperature by about 0.1–0.33 °C per +0.1 roof albedo; the effect on air is smaller and spreads beyond the district.
- **Block level only (90 m).** Landsat's thermal band is 100 m, so no per-building temperatures are claimed.
- **Modest model fit** (R² 0.39 with Sentinel-2; 0.52 with EnMAP and heat model v2). Fine for comparing measures, not for predicting one block exactly; cool roofs and cool pavements therefore use published values. The score also depends on which blocks are mapped: with OpenStreetMap footprints alone the model had 2,538 urban blocks and R² 0.25 (v1 results and the first edition of the methodology report), and live OSM on 8 Oct 2026 gave R² 0.30, which is why the results use committed extracts (OSM 23 Sep, Overture 18 Nov 2026).
- **Dusty roofs vs sand, shadows as dark roofs.** The single-index material rules confuse them (the spot-check misses; the dark-roof coefficient was implausible until the Open Buildings roof fill).
- **OpenStreetMap gaps in Cairo, filled.** OSM alone maps only 3.4% of east Cairo as roof (2,538 urban blocks); in Nasr City 157 of 576 blocks had no footprint, with about 25,000 residents. Machine-learned outlines (Google Open Buildings, Microsoft ML Buildings, via an Overture Maps snapshot, `footprint_fill`) now fill those gaps: 15.6% of east Cairo is roof, 12,451 urban blocks, 48% of Nasr City's 3,688 buildings. Since December 2026 roofs the outlines still miss are filled from Open Buildings presence (`roof_presence_fill`): 14,986 urban blocks. They are detections, not surveys, so a block that relies on them for most of its footprint area is at best medium confidence: 66% of the district's blocks are high, 34% medium, none low. The methodology report was rebuilt with these numbers on 20 Nov 2026; its first edition used OSM only (−74%; remove `footprint_fill` from the config to reproduce it).
- **Heat risk is a screening indicator** (heat × residents, WorldPop is modelled). No vulnerability yet: age, housing, access to cooling.
- **One EnMAP scene** (April) and a 47-pixel library checked by eye: the EnMAP materials model rests on a spring scene, and its roof fractions follow building footprints only loosely (pale paving and dusty ground look like roofs), which is why the app keeps footprints for roof location. Summer scenes and Satellite 813 data would firm it up.
- **Costs are not yet in the app;** researched ranges are in `docs/intervention_research.md`.

What we cannot claim yet and how we would fix it is on slide 9 of [the slides](docs/CoolCairo_Slides.pdf) (December 2026 mentoring deck with the app v1.4 numbers; backup slides 11–20 have the methods and checks).

## 9. Team, licence and attribution

**Team 46, Egypt:** Dr. Liquaa Mahmoud (team lead), Eng. Mohamed Esmat (technical lead), Eng. Mahmoud Mostafa (data & hyperspectral analyst).

**Licence:** code under [MIT](LICENSE). The data keep their own licences and attributions (see [Data used](#3-data-used)); raw EnMAP data is not included.

**Attribution:** Landsat (USGS) · Contains modified Copernicus Sentinel data [2023–2025] · Contains modified EnMAP data © DLR [2025] · © OpenStreetMap contributors (ODbL; the extract in `data/osm/` is shared under the same licence) · Google Open Buildings 2.5D Temporal (CC BY 4.0) · WorldPop 2024 (CC BY 4.0) · GHSL R2023A, European Commission JRC (CC BY 4.0) · NOAA NCEI Integrated Surface Database · NASA Blue Marble · data access via Microsoft Planetary Computer and DLR EOC Geoservice. Cool-roof and cool-pavement effects: Wang, Huang & Li (2020), *Geophysical Research Letters* 47, e2020GL087853, and the sources in `docs/intervention_research.md`. Built with Python (xarray, rioxarray, odc-stac, geopandas, osmnx, scikit-learn) and Unity 6.
