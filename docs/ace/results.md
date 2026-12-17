# ACE blind check: results (17 Dec 2026)

50 sites (38 ACE detections, 12 hidden control roofs of the same brightness) judged blind in
Esri (Apr 2025, one week after the EnMAP scene) and Google satellite imagery. One person answered
first; a second review (Claude, on full-resolution Esri tiles) checked each site; every
disagreement was settled by the first rater. The key was opened only after all 50 were agreed.
Per-site answers, the second view and notes: `ace_review_log.csv`; answers also in `ace_check.xlsx`.

Rule: the answer names what covers **most** of the red 30 m squares; under ~50 % for every
surface means "Mixed".

| Answer       | Detections | Controls |
|--------------|-----------:|---------:|
| Metal roof   | 16 (42 %)  | 6 (50 %) |
| Mixed        | 14 (37 %)  | 3 (25 %) |
| Not a roof   | 5 (13 %)   | 1 (8 %)  |
| Other roof   | 3 (8 %)    | 2 (17 %) |
| Total        | 38         | 12       |

Findings
- ACE finds metal roofs, but not more often than bright roofs it did not flag: metal roof
  16/38 detections vs 6/12 controls (Fisher p = 0.74); metal roof or mixed 30/38 vs 9/12 (p = 1.0).
  With 12 controls the test can only show a large difference, and there is none.
- What ACE picks is roofs like its target (a pale coated metal roof at the Egypt International
  Exhibition Center, library candidate #14): all 7 elevated rail stations in the sample, 7 of 9
  airport hangar/terminal sites and the two exhibition halls next to the target are detections.
  Metal roofs it left out are mostly older factory sheds (multi-bay, barrel vault, railway
  workshop), a conference hall and an airport terminal.
- Detections sit on narrow or partial targets: on average 43 % of their pixels are on building
  footprints (controls 92 %), so 14 of 38 are "Mixed" at 30 m.
- Heat: detections 48.3 °C vs controls 48.7 °C (Landsat summer LST). Sites judged metal roof
  49.0 °C vs the rest 47.9 °C (Mann-Whitney p = 0.14). No clear evidence that these metal roofs
  are hotter than other bright roofs; the earlier 50.1 vs 46.0 °C compares detected roofs with
  all roofs, not with roofs of the same brightness.

Limits: one rater plus one AI check, not two independent people; metal vs concrete judged from
shape and clutter (no ground visits); 12 controls only.

Imagery note: the second review looked at Esri World Imagery basemap tiles that a script fetched
from the public tile server, for viewing only. Esri's terms do not cover automated download or
AI analysis of the basemap, so that review is not a licensed automated check and is not reused
(the tiles were deleted on 17 Dec). The final answers are the rater's, made in the browser viewer.
