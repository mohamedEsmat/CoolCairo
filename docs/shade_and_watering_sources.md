# Shade canopies, street watering and Maximum cooling: sources

These are **scenarios**, not results for Cairo. The app marks them "SCENARIO". No published CoolCairo
figure and no standard plan uses them.

## Shade canopies

| What the app uses | Value | Where it comes from |
|---|---|---|
| Ground under a canopy, hottest hours | 16-26 °C cooler | Golden et al. (2007), Solar Energy 81, 872-883, Table 2, Phoenix parking lot: asphalt 63.5 °C in the sun, 37.0 °C under a solar-panel canopy, 37.7 °C under an ordinary one. Dzyuban et al. (2021), Phoenix bus stops, Table 3: concrete 57.4 against 41.3 °C in the afternoon |
| Same, in the morning | 5-8 °C cooler (not shown) | Dzyuban et al. (2021), Table 3: concrete 38.3 against 32.9 °C, gravel 39.4 against 31.1 °C |
| Canopy top reflectance | 0.60 | Our assumption: light fabric with some dust |
| Share of a block's dark ground | up to 30 % | Our assumption, like the 25 % cap for trees |
| Price | US$194 / 323 / 538 per m² | One US installer's price guide (ArchiFab, 2015): US$18-50 per square foot, about US$30 average. Not a study, and probably high for Egypt |

**Why the block average moves so little.** A satellite looks down and sees the top of the canopy, not the
cool ground below. So the app lowers the block average only by the lighter colour of the top, with the same
cautious -8 °C per unit of reflectance as white roofs. The large effect on people in the shade is written
separately and is never added to the heat-exposure figure.

## Street watering

| What the app uses | Value | Where it comes from |
|---|---|---|
| Wet asphalt, central | 7 °C cooler | Paris field test of 2012: up to 7 °C (from a search summary, not the full paper) |
| Range | 4 to 13 °C | Hendel et al. (2014), arXiv:1412.2165, read in full: up to 4 °C in shade and 13 °C in sun |
| Water, low | 3.2 litres per m² a day | Same paper: under 3.2 mm a day when sprinkled from 06:30 to 18:30 |
| Water, high | the city's ET0 (Cairo 8.15) | Our assumption: dry air empties a wet street faster than in Paris |
| Cost | not priced | No source found |

All three temperatures are the largest drops reported, not averages. The cooling ends when the street
dries, so the app calls it a measure for heatwave days and leaves it out of Maximum cooling.

## Maximum cooling

One button: cooling paint, street trees, shade canopies, cool pavements and pocket parks on the same
riskiest third of blocks as the targeted plan. Each square metre of street counts once: trees first, then
canopies, then pavement coating on what is left, then watering.

## Cool pavement: a warning

City of Phoenix and Arizona State University, Cool Pavement Phase 2 (October 2024): the coated road was
10.5-12 °F (about 6-7 °C) cooler at noon and in the afternoon, but the heat people felt on it was 5.5 °F (about 3 °C)
higher, because it reflects sunlight onto them. The app now says so on the ROAD tool.
(From a search summary of the report, not read in full.)

## Looked at and left out

- **Reflective walls:** up to 25 °C, but only in computer models of streets, and a satellite hardly sees walls.
- **Green roofs and green walls:** results vary widely between studies and both need water; no figure we trust for Cairo.
- **Solar panels:** useful for power, but studies find they can warm the air around them by day.
- **"Sweating" roof tiles (PNIPAM hydrogel, ETH Zurich, Rotzetter et al. 2012, Advanced Materials):** the gel soaks up water and
  releases it above about 32 °C. In lab tests under simulated sun it was 15 °C cooler than another gel (not than a normal roof) and
  25 °C cooler than bare ground. It must be refilled, by rain in the original idea, and Cairo has very little. We found no price, no
  product and no long-term test on a real roof in a hot, dry city. Cooling paint needs no irrigation. (From search summaries and
  Chemistry World, not the full paper.)
