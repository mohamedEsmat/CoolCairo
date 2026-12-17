# Can EnMAP tell metal roofs apart? (master list 2.5, 17 Dec 2026)

**Answer: not with this scene at 30 m. A metal-roof class is not added.**

Test: `analysis/checks/metal_roof_test.py`. It uses the 50 ACE sites a person labelled blind on
17 Dec (`docs/ace/ace_review_log.csv`, agreed answers; the detection/control key is not read) and
the EnMAP pixels under each site's squares (22 April 2025 scene).

| Check | Result |
|---|---|
| Sites judged "Metal roof" / "Other roof" / "Mixed" | 22 / 5 / 17 (277 pixels at metal sites) |
| Angle, metal-site mean vs the library's **pale roof** | **0.88°**, its nearest class (dusty roof 2.05°, sand 3.65°, asphalt 3.83°) |
| Angle, metal sites vs other-roof sites | 1.67° |
| Brightness 400-2400 nm, metal vs other roof | 0.335 vs 0.326 |
| Leave one site out, nearest mean by angle | metal 14 of 22, other 3 of 5; **balanced accuracy 0.62** (0.5 = chance) |

![spectra](spectra.png)

What this means:
- Metal roofs that a person can see in the photo look, to EnMAP, like **pale roofs**: under 1°
  apart, closer than any two of the library's own classes. Many of them are coated and pale, and at
  30 m most pixels also hold some street, yard or shadow.
- The separation from other roofs is weak (0.62) and rests on only 5 "Other roof" sites, so it
  cannot be trusted either way.
- Adding a metal class would split the pale-roof class at random and move the heat model's
  pale-roof effect without evidence. The ACE result points the same way: the search finds roofs
  **like its target** (station and hangar roofs), and they are not hotter (`docs/ace/results.md`).

What would change it: a scene with finer pixels (Tanager at 30 m does not help; airborne or
5-10 m hyperspectral would), or confirmed **clean** metal pixels with a 3 x 3 roof
neighbourhood, as for the library's other classes, together with thermal emissivity (bare metal
has a low emissivity, which is the physical difference that matters for heat).
