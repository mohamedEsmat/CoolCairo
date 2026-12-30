# Residual kriging (diagnostic only)

Script: [`analysis/check_residual_kriging.py`](../analysis/check_residual_kriging.py) · numbers: [`results/residual_kriging.json`](../results/residual_kriging.json) · 17 Dec 2026, rerun 30 Dec 2026 with the EnMAP map lined up with Sentinel-2

**Question.** Is there spatial structure left in the app's heat model (EnMAP heat model v3)
errors? And would regression-kriging (the model plus kriged residuals) predict hidden areas
better?

**Method.**
- **Residuals:** taken from the same spatial cross-validation as the report and the app (5 folds, 1 km tiles held out, 14,986 urban blocks).
- **Moran's I:** blocks up to 130 m apart count as neighbours (rook and queen).
- **Semivariogram:** an exponential model fitted to the empirical semivariogram (lags of 90 m to 3 km).
- **Regression-kriging:** run inside the same outer folds:
  - the model is fitted on the training tiles;
  - its training residuals come from an inner tile cross-validation, so they are honest residuals and not in-sample ones;
  - each held-out block gets the simple-kriging estimate from its 40 nearest training blocks.

| | Value |
| --- | --- |
| Held-out R² / mean error, heat model v3 | **0.752** / ±0.67 °C |
| Moran's I of the held-out residuals | **0.70** (z = 159) |
| Variogram (exponential) | nugget 0.03, partial sill 0.66 °C², practical range **≈ 1,020 m** |
| Held-out R² / mean error, v3 + kriged residuals | **0.845** / ±0.52 °C |
| Blocks within 300 m of a training block (9,277) | R² 0.760 → **0.874** |

**What it means.**
- **The errors are strongly clustered.** Neighbouring blocks are wrong in the same direction, over about 1 km.
- **Part of it comes from the thermal sensor.** Landsat's thermal band is a 100 m pixel, resampled to 30 m, so neighbouring 90 m blocks share thermal pixels.
- **The rest is a location effect the inputs do not carry.** Likely candidates are wind exposure, distance to the Nile, terrain beyond the block's own surroundings (v3 already has terrain height and distance to open desert), and neighbourhoods built in the same period.
- **Kriging raises the hidden-area score from 0.75 to 0.85.** The gain is largest near the edge of a held-out tile, where measured neighbours are close.

**Why it is not used in the app.**
- **Kriging adds no cooling.** It interpolates the measured temperatures of nearby blocks. A plan changes surfaces, not location, so the kriged term is the same before and after every measure, and no plan result changes.
- **Plans stay on the heat model alone.** Every cooling number in the app comes from heat model v3's per-input curves.
- **The score is reported, not swapped in.** R² 0.85 is the right number for *mapping today's temperature* where Landsat has gaps, not for *what-if* planning. The app and the report keep 0.75.

**Follow-up worth doing.** The ~1 km range suggests one or two more neighbourhood-scale inputs,
for example wind exposure, a wider terrain context or building age. A modest
version of this gain could then come into the heat model itself, where plans can use it.
