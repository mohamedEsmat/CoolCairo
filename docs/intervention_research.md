# Cooling interventions: research notes (1 Oct 2026)

Web research for extra cooling options and their costs. Since app v1.4 the published unit costs are
in the app (`Resources/unit_costs.json`, low / central / high per measure, capital only); the notes
below are the background for those numbers and for options the app does not model.
Conversions at 51.5 EGP per USD (rate on 29 Sep 2026).

## Options

| Option | Effect (published) | Cost per m² | In app? |
| --- | --- | --- | --- |
| Cool roofs | Model: −4.64 °C (dark) / −3.60 °C (pale) per unit area coated; Wang, Huang & Li 2020 (GRL) sensitivity, ACPA albedo table | Coatings $1.6–27/m² (≈ EGP 80–1,400), US prices; no Egyptian reflective-paint price found (Egyptian foam insulation EGP 200–450/m² is a different product) | Yes |
| Street trees | Model (our regression): vegetation vs dark ground | Egypt 100 Million Trees programme ≈ EGP 26–30 per sapling planted (planting only); established street trees $150–1,500 internationally | Yes |
| Cool pavements | UAE desert field study: albedo 0.24 → 0.70 cut surface 60 → 47 °C (up to −15 °C). Cairo study: 0.12 → 0.50 up to −12.9 °C at peak. Model uses −2.24 °C per unit area (conservative) | $1.70–37.75/m², typical ≈ $7/m² (≈ EGP 360) | Yes (1 Oct) |
| Pocket parks on sandy lots | Vacant lots raise LST; greening cools (US, Tehran studies). Model (our regression): −6.5 °C per unit area | Natural grass EGP 90–160/m² installed; native-plant landscaping EGP 250–400/m²; xeriscape $54–215/m² (US), 50–75% less water | Yes (1 Oct) |
| Green roofs | Up to ~3 °C cooling in dry climates; far cooler roof surfaces | $107–215/m² (≈ EGP 5,500–11,000), needs irrigation and structural capacity | No (report only) |
| Shade sails | Ground under sail up to −16 °C; pedestrian PET −6 to −10 °C | not researched | No: satellites see the sail's hot top surface |

## Sources

- Cool pavement, desert conditions: https://www.sciencedirect.com/science/article/pii/S2214509523001195
- Cool pavement interventions (Bloomberg Philanthropies, 2019): https://www.bbhub.io/dotorg/sites/32/2019/08/20190516_Cool-Pavement-Research-FINAL.pdf
- Cool pavements (LBNL Heat Island Group): https://heatisland.lbl.gov/coolscience/cool-pavements
- Cool pavements meta-analysis: https://www.sciencedirect.com/science/article/pii/S2212095523000640
- Hendel, "Cool Pavements" (2024): https://arxiv.org/pdf/2409.12242
- Heat mitigation in a hot arid city: https://www.sciencedirect.com/science/article/pii/S2210670726005597
- Roof coating costs (HomeGuide 2026): https://homeguide.com/costs/roof-coating-or-sealing-cost
- Egypt 100 Million Trees (SIS): https://sis.gov.eg/en/media-center/initiatives/100-million-tree-initiative
- Tree programme costs (The Media Line): https://themedialine.org/top-stories/efficacy-of-egypts-100-million-trees-initiative-in-question/
- Green roofs, hot-arid climate: https://www.researchgate.net/publication/397453326_The_Impact_of_Green_Roofs_on_Buildings'_Thermal_Performance_in_the_Hot-Arid_Climate
- Green roof cost (HomeGuide): https://homeguide.com/costs/green-roof-cost
- Shading devices and surface temperature: https://www.sciencedirect.com/science/article/abs/pii/S2210670720306788
- Vacant lots and heat resilience (Mesa, AZ): https://doi.org/10.1080/00167428.2025.2587590
- Parks and LST, semi-arid Tehran: https://www.tandfonline.com/doi/full/10.1080/19463138.2021.1872083
- Natural grass prices, Egypt: https://abazasports.com/ar/%D8%B3%D8%B9%D8%B1-%D9%85%D8%AA%D8%B1-%D8%A7%D9%84%D9%86%D8%AC%D9%8A%D9%84%D8%A9-%D8%A7%D9%84%D8%B7%D8%A8%D9%8A%D8%B9%D9%8A/
- Landscape prices, Egypt 2026: https://greengrasseg.com/%D8%B3%D8%B9%D8%B1-%D9%85%D8%AA%D8%B1-%D8%A7%D9%84%D9%84%D8%A7%D9%86%D8%AF-%D8%B3%D9%83%D9%8A%D8%A8-%D9%81%D9%8A-%D9%85%D8%B5%D8%B1/
- Roof insulation prices, Egypt 2026: https://as3arlyoum.com/thermal-insulation/
- USD–EGP 2026: https://www.poundsterlinglive.com/history/USD-EGP-2026

Next step for costs: 2–3 quotes from Egyptian suppliers for reflective roof paint and pavement coating.
