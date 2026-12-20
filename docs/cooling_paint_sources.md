# Cooling paint (radiative-cooling roof paint): numbers and sources

The app's **ROOF PAINT** choice switches every coated roof between ordinary **white** paint and **cooling paint**, the special
paint in the news from China and Hong Kong. It is a scenario from published studies: we have not measured it in Cairo. The
published plan figures (the targeted plan's −95 %) use ordinary white paint.

## Two temperatures, not one

- **The roof itself:** the painted surface in full sun, which is what news stories report. About 15–18 °C cooler here.
- **The block average:** the whole 90 m block as Landsat sees it (roofs, streets, sand). It falls by a few °C, depending on how
  much of the block is roof.

## Numbers

| Value | Used | Source |
|---|---|---|
| Reflectance when new | 0.95 | PolyU (2024): 95 % effective daytime solar reflectance |
| Reflectance in use | **0.80** | 0.95 − 0.15: aged reflectance can fall by as much as 0.15, mostly in the first year (LBNL, quoted in Synnefa et al. 2007). PolyU lost under 2 % in two years in rainy Hong Kong; Cairo is dusty and dry, so we take the larger loss |
| Roof-surface drop in the trial | 24 °C | PolyU (2024): coated roofs stayed 24 °C cooler than concrete in the sun, Hong Kong |
| Roof-surface drop per unit of reflectance | 34.3 °C | 24 / (0.95 − 0.25); 0.25 = weathered concrete (ACPA 2002). Our calculation |
| Block average per unit of reflectance | **−18.7 °C**, weak end −8 | Smith, Fabian & Hutyra (2023): 0.187 K per 0.01 albedo, Landsat, seven US cities. Taken from a search summary, not the full paper |
| Cost | US$24–40 per m², central 36 | ordinary coating (8.61–16.14) plus about US$24 per m² extra (techno-economic study, Energy for Sustainable Development 76, 2023; search summary of the abstract). Low end = the extra alone |

**White and cooling paint use different evidence.** White keeps the cautious −8 °C per unit of reflectance (Wang et al. 2020, a
*daily mean*). Cooling paint uses the stronger satellite value. So part of the gap between them is the evidence, not the paint:
at −18.7, white paint would also cool more than we show. The weak end of cooling paint uses −8, like white paint.

## Electricity

Synnefa, Santamouris & Akbari (2007), *Energy and Buildings* 39: 1167–1174, simulated a 100 m² single-storey house cooled to
26 °C. Raising roof reflectance from 0.20 to 0.85 cut the yearly cooling load in **Cairo from 104.5 to 72.4 kWh/m²**, 49.4 per
unit of reflectance (the study finds it linear). Riyadh 179.1 → 139.5, Casablanca 43.9 → 20.2, Abu Dhabi 265.4 → 217.0
(used for Dubai). Algiers is not in the study, so the app shows no figure there.

- Cooling load is heat, not electricity: divided by a **COP of 3** (our assumption for split units).
- **Low end:** the study's insulated roof (0.84 W/m²K). **High end:** × 3.4 for a poorly insulated roof (2.7 W/m²K; Abu Dhabi
  160.7 against 47.2 in Table 5).
- It assumes **every top floor under a painted roof is air-conditioned**. Many in Cairo are not, so a real plan would save
  less. Homes without air conditioning get cooler rooms instead.
- Winter heating is not subtracted.

## Water

Paint needs no irrigation, unlike trees and parks. Power stations also use some water per kWh, but we found no figure for Egypt
that we trust, so the app does not claim a number.

## Not used

- "Up to 25 °C cooler walls" (SCMP 2026): no independent check found.
- Nippon Paint's trial (roof 29.5 °C cooler, rooms about 6 °C): the company's own trial; the page could not be read in full.
