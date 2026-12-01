# Course checks

Four checks from the NSA Space Academy hyperspectral course (November 2026). Each one tests whether a
warning from the course applied to CoolCairo. They need the EnMAP scene and the cached inputs of a
full pipeline run, and only print their results. Run them from `analysis/` with its environment:

    .venv/Scripts/python checks/row7_srf_test.py

The row numbers are the rows of our course findings table.

| Script | Course warning | Result (date run) |
| --- | --- | --- |
| `row4_separability_open_ground.py` | Label quality decides the score | OSM misses buildings, so "open ground" in the PoC included unmapped buildings. With open ground also > 300 m from Open Buildings, building-vs-desert balanced accuracy rises for every feature set (Sentinel-2 6 bands 0.86 → 0.98, EnMAP full 0.82 → 0.97); the conclusion stands: EnMAP adds almost nothing for building vs desert (17 Nov) |
| `row7_srf_test.py` | Simulate Sentinel-2 with real spectral response functions, not box passbands | Gaussian responses change nothing: heat R² 0.331 → 0.334, separability 0.797 → 0.797. The box passbands do not bias the Sentinel-2 control (16 Nov; same conclusion after the footprint fill, 20 Nov) |
| `row9_landsat_mask_desert.py` | Cloud masks flag bright desert as cloud | Landsat's QA mask keeps 99.2 % of open-sand observations vs 99.4 % of roofs over 65 summer scenes; median LST with and without the mask differs by 0.02 °C. Not fooled by Cairo's sand (16 Nov) |
| `row14_band_snr.py` | "No value from hyperspectral" usually means too little noise removal | Per-band SNR on uniform sand: median 291 (VNIR 161, SWIR 382). Dropping the 17 noisiest bands lowers heat R², so all 203 bands are kept: the EnMAP gain is not a noise artefact (16 Nov) |
