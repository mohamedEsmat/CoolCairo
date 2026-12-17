# Water use per measure: sources and method

The app shows the **summer irrigation water** a plan needs, in m³ per day, as a low–high range
(`unity/Assets/CoolCairo/Resources/water_use.json`, computed in `PlanSummary.cs`).

**Water (litres/day) = ET0 (mm/day) × plant factor × planted area (m²)**

Only planted measures need water. Cool roofs and cool pavements need none, so a roofs + pavements
plan shows "none".

## Reference evapotranspiration (ET0), summer

FAO-56 Penman-Monteith ET0 from the ERA5 reanalysis, taken from the Open-Meteo historical weather
API (`et0_fao_evapotranspiration`, daily), at each district's centre. The value is the mean of
June–August 2023–2025, the same summers as the Landsat temperatures.

| City | ET0, mm/day | Lowest–highest month |
|---|---|---|
| Cairo (Nasr City) | 8.15 | 7.19–9.30 |
| Algiers | 5.53 | 4.89–6.13 |
| Casablanca | 4.98 | 4.54–5.27 |
| Dubai | 7.48 | 6.80–7.80 |
| Riyadh | 9.60 | 7.94–10.99 |

Cross-check for Cairo: Noreldin, Ouda & Amer (2016), *Agro-climatic zoning in Egypt to improve
irrigation water management*, Journal of Water and Land Development 31: 113–117, give Giza a
**yearly** mean PET of 5.37 mm/day (FAO-56 Penman-Monteith, 1985–2014). Summer is well above the
yearly mean, so 8.15 mm/day for June–August is consistent with it.

## Plant factors

| Measure | Low | High | Per | Source |
|---|---|---|---|---|
| Street trees | 0.5 | 0.7 | m² of planted canopy | Low: UC ANR, *Estimating Water Requirements of Landscape Trees* (plant factor 0.5 for established trees, × canopy area). High: California Model Water Efficient Landscape Ordinance (MWELO), ET adjustment factor 0.7, a landscape allowance that includes irrigation losses |
| Pocket parks | 0.55 | 0.7 | m² of greened park | MWELO ET adjustment factors 0.55 (non-residential) and 0.7 (residential). UC Davis CCUH ETAF project: landscapes that are all lawn use more than 0.7 |

The low end is roughly the water the plants use. The high end is what a well-run landscape is
allowed, including losses. A park that is all lawn needs more than the high end. Trees with drip
irrigation and mulch move toward the low end.

## Nasr City, app v1.10.1 + water use

| Plan | Summer water |
|---|---|
| Targeted plan (roofs + trees + pavements, 192 blocks; ≈ 5,139 trees of 6 m crowns) | **590–830 m³/day**, about 115–160 litres per tree per day |
| Lean plan (82 blocks) | about 240–330 m³/day |
| Roofs + pavements only (−88 % of heat exposure) | none |

## Limits

- An estimate for planning, not an irrigation design. Species, soil, tree age, wind and irrigation
  method all change it.
- Summer days only. The rest of the year needs less (Cairo's yearly mean ET0 is about 5.4 mm/day).
- The plant factors come from California guidance. No Egyptian landscape plant factors were found.
  WUCOLS, the usual source for species factors, says its numbers are not measured per species.
- ET0 comes from a reanalysis (ERA5), not a local weather station.

## Links

- UC ANR, Estimating Water Requirements of Landscape Trees:
  https://ucanr.edu/sites/UrbanHort/Water_Use_of_Turfgrass_and_Landscape_Plant_Materials/Estimating_Water_Requirements_of_Landscape_Trees
- UC Davis CCUH, Evapotranspiration Adjustment Factor project (MWELO 0.7 and 0.55):
  https://turfgrass.ucr.edu/media/259/download
- FAO-56, Penman-Monteith: https://www.fao.org/4/X0490E/x0490e08.htm
- Open-Meteo historical weather API: https://open-meteo.com/en/docs/historical-weather-api
- Noreldin et al. 2016: https://www.czasopisma.pan.pl/Content/100946/PDF/Noreldin.pdf
