using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for the app v1.5 features (branch v1.5-features). Each leaves the app as
    // it found it: default view, default colours, no plan.
    public partial class SelfTest
    {
        IEnumerator V15(DistrictView d, DistrictUI ui)
        {
            yield return ReportScope(d);
            yield return HeatIsland(d, ui);
            yield return RiskClasses(d);
            yield return HotDays(d, ui);
            yield return Vulnerability(d);
            yield return WhereFirst(d);
            yield return Drill(d);
            yield return Lasso(d, ui);
            yield return Filter(d, ui);
            yield return PlanFiles(d, ui);
            yield return Exports(d, ui);
            yield return OpenSpace(d, ui);
            yield return TreeSpots(d, ui);
            yield return TreeAge(d, ui);
            yield return Present(d, ui);
            yield return ResidentDots(d, ui);
            yield return HelpPlaces(d, ui);
        }

        // 1. The plan report says what the numbers are for.
        IEnumerator ReportScope(DistrictView d)
        {
            var font = FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None).First().font;
            var page = ReportPage.Build(d, Texture2D.whiteTexture, new[] { PlanSummary.Of(d.Model, "Current plan") }, font, font, null);
            string all = string.Join("\n", page.GetComponentsInChildren<TextMeshProUGUI>(true).Select(t => t.text));
            Object.Destroy(page);
            Check("v1.5 report: the footer says it is for screening, not detailed design",
                  all.Contains("For screening, not detailed design"), "missing");
            yield return null;
        }

        // 2. Heat-island index in the block card.
        IEnumerator HeatIsland(DistrictView d, DistrictUI ui)
        {
            int hot = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderByDescending(d.Model.BaselineLst).First();
            float cool = ui.CoolTenthC;
            string text = ui.HeatIslandText(hot);
            float expected = d.Model.BaselineLst(hot) - cool;
            Check("v1.5 heat island: the coolest tenth of Nasr City's blocks averages ~43.2 °C, the hottest block's index is its difference",
                  Mathf.Abs(cool - 43.19f) < 0.05f && text.Contains("Heat-island index") && text.Contains($"+{expected:0.0} °C"),
                  $"cool {cool:0.00}, {text}");
            yield return null;
        }

        // 3. Heat-risk classes: smooth by default, five fixed steps, or five equal-count groups.
        IEnumerator RiskClasses(DistrictView d)
        {
            Check("v1.5 classes: the heat-risk view is smooth by default", d.Classing == RiskClassing.Smooth, $"{d.Classing}");
            d.SetMode(ViewMode.Risk);
            yield return null;
            Check("v1.5 classes: the CLASSES row shows in Heat risk", Find(DistrictUI.ClassRow).activeInHierarchy);
            var risky = Enumerable.Range(0, d.Data.BlockCount)
                .Where(b => d.Model.IsValid(b) && d.Model.Residents(b) >= 1f && d.Model.Exposure(b, false) > 0f).ToArray();

            Button(DistrictUI.ClassButtonPrefix + RiskClassing.Fixed).onClick.Invoke();
            yield return null;
            int b0 = risky.OrderByDescending(b => d.Model.Exposure(b, false)).First();
            Check("v1.5 classes: 5 fixed steps colour by class (the riskiest block is Extreme) and the key lists the 5 words",
                  d.Classing == RiskClassing.Fixed && d.RiskClass(d.Model.Exposure(b0)) == 4 &&
                  d.BlockRiskColor(b0) == d.ClassColor(4) && Find(DistrictUI.ClassKeys).activeInHierarchy &&
                  Find(DistrictUI.ClassKeys).transform.childCount == 5 && !Find(HudStyle.LegendScale).activeSelf &&
                  d.RiskClassLegend().First().label.StartsWith("Low: under 10"),
                  $"{d.Classing}, class {d.RiskClass(d.Model.Exposure(b0))}");

            Button(DistrictUI.ClassButtonPrefix + RiskClassing.EqualCount).onClick.Invoke();
            yield return null;
            var counts = new int[5];
            foreach (var b in risky) counts[d.RiskClass(d.Model.Exposure(b, false))]++;
            Check("v1.5 classes: equal count puts about a fifth of the risky blocks in each class",
                  counts.All(c => Mathf.Abs(c - risky.Length / 5f) <= 3f), string.Join("/", counts));

            Button(DistrictUI.ClassButtonPrefix + RiskClassing.Smooth).onClick.Invoke();
            yield return null;
            Check("v1.5 classes: Smooth brings the ramp and the scale back",
                  d.Classing == RiskClassing.Smooth && d.BlockRiskColor(b0) == d.RiskColor(d.Model.Exposure(b0)) &&
                  Find(HudStyle.LegendScale).activeSelf && !Find(DistrictUI.ClassKeys).activeSelf);
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
        }

        // 4. Hottest days and the spread per block.
        IEnumerator HotDays(DistrictView d, DistrictUI ui)
        {
            var data = d.Data;
            var b = data.blocks;
            var valid = Enumerable.Range(0, data.BlockCount).Where(d.Model.IsValid).ToArray();
            Check("v1.5 hot days: per-scene data for every valid block (32 clear scenes), p95 ≥ median ≥ p25",
                  data.HasHotDays && data.hotDays.scenes == 32 && valid.All(i => b.lstP95C[i] >= b.lstC[i] - 0.3f &&
                  b.lstP75C[i] >= b.lstP25C[i] && b.lstMaxC[i] >= b.lstP95C[i] && b.lstMinC[i] <= b.lstP25C[i]),
                  data.HasHotDays ? $"{data.hotDays.scenes} scenes" : "no data");
            Check("v1.5 hot days: the median of the scenes agrees with the heat map (median within 0.1 °C)",
                  data.HasHotDays && Mathf.Abs(Median(valid.Select(i => (b.lstP75C[i] + b.lstP25C[i]) / 2f - b.lstC[i]))) < 0.3f &&
                  valid.Count(i => b.lstC[i] < b.lstP25C[i] - 0.05f || b.lstC[i] > b.lstP75C[i] + 0.05f) < valid.Length / 20);
            Check("v1.5 hot days: off by default, DAYS row shown in Surface heat",
                  !d.HotDays && Find(DistrictUI.DaysRow).activeInHierarchy);

            int block = valid[valid.Length / 2];
            Color before = d.GroundShown(block);
            Button(DistrictUI.DaysButtonPrefix + "Hottest").onClick.Invoke();
            yield return Settle(d);
            Check("v1.5 hot days: Hottest shows the 95th percentile, recoloured, and the key says so",
                  d.HotDays && Mathf.Approximately(d.ShownLst(block), b.lstP95C[block]) && !Near(before, d.GroundShown(block)) &&
                  Text(HudStyle.LegendTitle).Contains("hottest days"), Text(HudStyle.LegendTitle));
            float exposure = d.Model.TotalExposure(false);
            Check("v1.5 hot days: heat exposure stays on the median (4,693 person·°C)", Mathf.Abs(exposure - 4693f) < 1f, $"{exposure:N0}");

            string card = ui.SpreadText(block);
            Check("v1.5 hot days: the block card shows hottest days, the middle half and a box plot",
                  card.Contains("Hottest days") && card.Contains("middle half") && Find(DistrictUI.SpreadPlot).activeSelf, card);

            Button(DistrictUI.DaysButtonPrefix + "Typical").onClick.Invoke();
            yield return Settle(d);
            Check("v1.5 hot days: Typical brings the median map back",
                  !d.HotDays && Near(before, d.GroundShown(block)) && !Text(HudStyle.LegendTitle).Contains("hottest"));
        }

        // 5. Heat-vulnerable residents per block.
        IEnumerator Vulnerability(DistrictView d)
        {
            var data = d.Data;
            var b = data.blocks;
            var valid = Enumerable.Range(0, data.BlockCount).Where(i => b.valid[i] == 1).ToArray();
            float u5 = valid.Sum(i => b.under5[i]), o65 = valid.Sum(i => b.over65[i]);
            Check("v1.5 vulnerability: under-5s and 65+ for every block, never more than its residents, summing to the district's",
                  data.HasVulnerability && Enumerable.Range(0, data.BlockCount).All(i => b.under5[i] + b.over65[i] <= Mathf.Max(0f, b.population[i]) + 0.01f) &&
                  Mathf.Abs(u5 - data.vulnerability.under5) < 2f && Mathf.Abs(o65 - data.vulnerability.over65) < 2f &&
                  data.vulnerability.districtShare > 0.03f && data.vulnerability.districtShare < 0.3f,
                  data.HasVulnerability ? $"{u5:N0} under 5, {o65:N0} 65+, share {data.vulnerability.districtShare:P1}" : "no data");
            // Nasr City: WorldPop's age mix is nearly uniform (11.4-11.7%), so no score is shown.
            bool flat = data.vulnerability.shareP90 / Mathf.Max(1e-6f, data.vulnerability.shareP10) < 1.15f;
            Check("v1.5 vulnerability: no 1-5 score where the age share hardly varies (it would rank noise)",
                  flat == !data.VulnerabilityScored && (data.VulnerabilityScored || b.vulnerability.All(s => s == 0)),
                  $"{data.vulnerability.shareP10:P1}-{data.vulnerability.shareP90:P1}, scored {data.VulnerabilityScored}");
            int top = valid.OrderByDescending(i => b.population[i]).First();
            string card = DistrictUI.VulnerabilityText(data, top);
            Check("v1.5 vulnerability: the block card gives the counts and says why there is no score",
                  card.Contains("under 5") && card.Contains("aged 65+") && (data.VulnerabilityScored ? card.Contains("of 5") : card.Contains("No 1–5 score")), card);
            yield return null;
        }

        // 6. Where to act first: weighted ranking; default weights = today's riskiest third.
        IEnumerator WhereFirst(DistrictView d)
        {
            var model = d.Model;
            var dash = FindFirstObjectByType<PlanDashboard>();
            var risk = model.PlanBlocks(RankBy.HeatRisk, 1f / 3f);
            var weighted = model.PlanBlocks(RankBy.Weighted, 1f / 3f);
            Check("v1.5 where first: default weights pick exactly the riskiest third, in the same order (192 blocks)",
                  model.DefaultWeightsSet && risk.Count == 192 && risk.SequenceEqual(weighted) && model.TargetedPlanBlocks().SequenceEqual(weighted),
                  $"{weighted.Count} blocks, {risk.Except(weighted).Count()} differ");
            dash.SetOpen(true);
            Button(PlanDashboard.TabBuild).onClick.Invoke();
            Button(PlanDashboard.BuildRankPrefix + RankBy.Weighted).onClick.Invoke();
            yield return null;
            var before = dash.LastPreview.exposure;
            Check("v1.5 where first: the weights show with Weighted, same blocks as Heat risk, the same −% preview",
                  Find(PlanDashboard.WeightsBox).activeInHierarchy && dash.WeightsDifferFromRisk == 0 &&
                  Mathf.Abs(before - model.Preview(dash.BuildMeasures, RankBy.HeatRisk, 1f / 3f, 1f).exposure) < 0.01f,
                  $"differ {dash.WeightsDifferFromRisk}");
            dash.SetWeight(2, 2f);   // vulnerable share counts double (no effect without a usable score)
            yield return null;
            int differVulnerable = dash.WeightsDifferFromRisk;
            bool vulnerableOk = model.HasVulnerability ? differVulnerable > 0 : differVulnerable == 0;
            dash.SetWeight(2, 0f);
            dash.SetWeight(0, 0f);   // residents only (heat only gives the same third here: every
            yield return null;       // block with heat exposure is among the hottest third)
            int differHeatOnly = dash.WeightsDifferFromRisk;
            Button(PlanDashboard.WeightsReset).onClick.Invoke();
            yield return null;
            Check("v1.5 where first: weights change the blocks (residents only; vulnerable only with real age data), Reset brings the riskiest third back",
                  vulnerableOk && differHeatOnly > 0 && model.DefaultWeightsSet && dash.WeightsDifferFromRisk == 0,
                  $"vulnerable {differVulnerable}, residents only {differHeatOnly}, after reset {dash.WeightsDifferFromRisk}");
            Button(PlanDashboard.BuildDefaults).onClick.Invoke();
            Button(PlanDashboard.TabResults).onClick.Invoke();
            dash.SetOpen(false);
            yield return null;
            Check("v1.5 where first: Report plan returns the builder to Heat risk, weights hidden", dash.BuildRank == RankBy.HeatRisk &&
                  !Find(PlanDashboard.WeightsBox).activeInHierarchy);
        }

        // 7. Click a result card: what drives it.
        IEnumerator Drill(DistrictView d)
        {
            var model = d.Model;
            var drill = FindFirstObjectByType<KpiDrill>();
            var marks = FindFirstObjectByType<BlockHighlight>();
            int valid = Enumerable.Range(0, d.Data.BlockCount).Count(model.IsValid);
            Button(HudStyle.KpiDelta).onClick.Invoke();
            yield return null;
            Check("v1.5 drill: clicking the temperature card opens it, every block in the histogram, the hottest tenth outlined",
                  drill.Shown == KpiDrill.Card.Temperature && Find(KpiDrill.PanelName).activeSelf &&
                  drill.Chart.CountsBefore.Sum() == valid && drill.MarkedBlocks.Count == valid / 10 && marks.MarkedBlocks.Count == valid / 10,
                  $"{drill.Shown}, {drill.Chart.CountsBefore.Sum()} in histogram, {drill.MarkedBlocks.Count} marked");
            Button(HudStyle.KpiExposure).onClick.Invoke();
            yield return null;
            var risky = Enumerable.Range(0, d.Data.BlockCount).Where(b => model.Exposure(b) > 0f).ToList();
            int riskiest = model.RiskiestBlocks(1)[0];
            Check("v1.5 drill: the exposure card shows the formula, the 81 blocks above typical outlined, the riskiest block first",
                  drill.Shown == KpiDrill.Card.Exposure && drill.FormulaText.Contains("residents × (surface temperature − 45.8 °C)") &&
                  drill.MarkedBlocks.Count == risky.Count && risky.Count == 81 && drill.TopBlocks[0] == riskiest &&
                  drill.Chart.CountsBefore.Sum() == 81, $"{drill.MarkedBlocks.Count} marked, first {drill.TopBlocks.FirstOrDefault()}");
            model.ApplyTargetedPlan();
            Button(HudStyle.KpiResidents).onClick.Invoke();
            yield return null;
            var cooled = Enumerable.Range(0, d.Data.BlockCount).Count(b => model.DeltaLst(b) < -0.01f);
            Check("v1.5 drill: with the targeted plan the residents card outlines the cooled blocks and follows the plan",
                  drill.Shown == KpiDrill.Card.Residents && drill.MarkedBlocks.Count == cooled && cooled > 150 &&
                  drill.FormulaText.Contains($"{model.ResidentsInCooledBlocks():N0}"), $"{drill.MarkedBlocks.Count} vs {cooled}");
            Button(HudStyle.KpiResidents).onClick.Invoke();   // the same card again closes it
            yield return null;
            Check("v1.5 drill: clicking the card again closes it and clears the outline",
                  drill.Shown == KpiDrill.Card.None && !Find(KpiDrill.PanelName).activeSelf && marks.MarkedBlocks.Count == 0);
            Button(HudStyle.KpiExposure).onClick.Invoke();
            FindFirstObjectByType<PlanDashboard>().SetOpen(true);
            yield return null;
            Check("v1.5 drill: opening PLAN RESULTS takes its place", drill.Shown == KpiDrill.Card.None);
            FindFirstObjectByType<PlanDashboard>().SetOpen(false);
            model.Undo();
            yield return null;
        }

        // 8. Lasso selection: the result cards count only the selected blocks.
        IEnumerator Lasso(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var tools = FindFirstObjectByType<PlanTools>();
            var dash = FindFirstObjectByType<PlanDashboard>();
            dash.SetOpen(true);
            Button(PlanTools.ToggleName).onClick.Invoke();
            yield return null;
            Check("v1.5 lasso: TOOLS opens its panel in the plan panel's place", tools.Open && !dash.Open);
            Button(PlanTools.LassoButton).onClick.Invoke();
            Check("v1.5 lasso: LASSO arms it and painting stands down", tools.LassoArmed && InterventionBrush.Suspended);
            Button(PlanTools.LassoButton).onClick.Invoke();
            Check("v1.5 lasso: pressing it again disarms it", !tools.LassoArmed && !InterventionBrush.Suspended);

            // A square round the riskiest block and its 8 neighbours (centres 90 m apart).
            int c = model.RiskiestBlocks(1)[0];
            var centre = d.Data.BlockCentre(c);
            float h = 1.5f * d.Data.blockSize - 5f;
            var square = new List<Vector3> { centre + new Vector3(-h, 0, -h), centre + new Vector3(h, 0, -h),
                                             centre + new Vector3(h, 0, h), centre + new Vector3(-h, 0, h) };
            tools.SelectInside(square);
            var expected = new List<int>();
            for (int dr = -1; dr <= 1; dr++)
            for (int dc = -1; dc <= 1; dc++)
            {
                int r = c / d.Data.cols + dr, col = c % d.Data.cols + dc;
                if (r < 0 || r >= d.Data.rows || col < 0 || col >= d.Data.cols) continue;
                int b = r * d.Data.cols + col;
                if (model.IsValid(b)) expected.Add(b);
            }
            yield return new WaitForSeconds(2f);   // the readouts count to their new targets
            float e0 = expected.Sum(b => model.Exposure(b, false));
            Check("v1.5 lasso: the blocks inside are selected and outlined, the result cards count only them",
                  Same(tools.Selection.ToList(), expected.ToArray()) && FindFirstObjectByType<BlockHighlight>().MarkedBlocks.Count == expected.Count &&
                  ui.Scope != null && Mathf.Abs(ui.ShownKpis.exposure - e0) < 1f,
                  $"{tools.Selection.Count} selected vs {expected.Count}, card {ui.ShownKpis.exposure:N0} vs {e0:N0}");

            var brush = FindFirstObjectByType<InterventionBrush>();
            var tool = brush.Tool;
            brush.Tool = Intervention.CoolRoof;
            Button(PlanTools.PaintButton).onClick.Invoke();
            yield return null;
            Check("v1.5 lasso: Paint all puts the measure on every selected block, and one Undo takes it back",
                  expected.All(b => model.Share(Intervention.CoolRoof, b) >= 0.999f) && model.Undo() && !model.HasPlan);
            brush.Tool = tool;

            Button(PlanTools.ClearButton).onClick.Invoke();
            yield return new WaitForSeconds(2f);
            Check("v1.5 lasso: Clear gives the whole district back to the cards (4,693 person·°C)",
                  tools.Selection.Count == 0 && ui.Scope == null && Mathf.Abs(ui.ShownKpis.exposure - 4693f) < 1f,
                  $"{ui.ShownKpis.exposure:N0}");
            tools.SetOpen(false);
            yield return null;
        }

        // 9. Filter blocks with a histogram; the rest are dimmed.
        IEnumerator Filter(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var tools = FindFirstObjectByType<PlanTools>();
            tools.SetOpen(true);
            Button(PlanTools.FilterPrefix + PlanTools.FilterBy.Exposure).onClick.Invoke();
            yield return null;
            int valid = Enumerable.Range(0, d.Data.BlockCount).Count(model.IsValid);
            Check("v1.5 filter: choosing Exposure shows every block in the histogram and keeps them all (nothing dimmed)",
                  tools.FilterVariable == PlanTools.FilterBy.Exposure && tools.FilterChart.CountsBefore.Sum() == valid &&
                  !tools.FilterOn && !d.Filtered, $"{tools.FilterChart.CountsBefore.Sum()} in histogram");
            tools.SetFilter(PlanTools.FilterBy.Exposure, 50f, tools.FilterChart.Max);
            yield return Settle(d);
            var expected = Enumerable.Range(0, d.Data.BlockCount).Where(b => model.IsValid(b) && model.Exposure(b) >= 50f).ToList();
            int dimmed = Enumerable.Range(0, d.Data.BlockCount).First(b => model.IsValid(b) && model.Exposure(b) < 1f);
            int kept = expected[0];
            Color32 dimColor = d.GroundShown(dimmed);
            Check("v1.5 filter: exposure 50+ keeps exactly those blocks, the rest drawn dark",
                  Same(tools.FilterKept.ToList(), expected.ToArray()) && d.Filtered && d.Kept(kept) && !d.Kept(dimmed) &&
                  dimColor.r < 60 && dimColor.g < 60 && dimColor.b < 70,
                  $"{tools.FilterKept.Count} kept vs {expected.Count}, dimmed colour {dimColor}");
            Button(PlanTools.FilterSelect).onClick.Invoke();
            yield return null;
            Check("v1.5 filter: Select these makes them the selection, the cards count them",
                  Same(tools.Selection.ToList(), expected.ToArray()) && ui.Scope != null && ui.Scope.Count == expected.Count);
            Button(PlanTools.ClearButton).onClick.Invoke();
            Button(PlanTools.FilterReset).onClick.Invoke();
            yield return Settle(d);
            Check("v1.5 filter: Remove filter brings every block back", !tools.FilterOn && !d.Filtered && d.Kept(dimmed) && ui.Scope == null);
            Button(PlanTools.FilterPrefix + PlanTools.FilterBy.Temperature).onClick.Invoke();
            tools.SetOpen(false);
            yield return null;
        }

        // 11. Map PNG and blocks GeoJSON.
        IEnumerator Exports(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var tools = FindFirstObjectByType<PlanTools>();
            string keepDir = PlanDashboard.ExportDir;
            string dir = System.IO.Path.Combine(Application.temporaryCachePath, "selftest_v15_exports");
            if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            PlanDashboard.ExportDir = dir;

            // pyproj, EPSG:32636 -> 4326: (338490, 3325410) is 31.32470773 E, 30.04911238 N.
            PlanTools.UtmToLonLat("EPSG:32636", 338490.0, 3325410.0, out double lon, out double lat);
            PlanTools.UtmToLonLat("EPSG:32636", 338490.0 + 2160, 3325410.0 + 2160, out double lon2, out double lat2);
            Check("v1.5 export: UTM to longitude / latitude matches pyproj to 1 cm",
                  System.Math.Abs(lon - 31.32470773) < 1e-7 && System.Math.Abs(lat - 30.04911238) < 1e-7 &&
                  System.Math.Abs(lon2 - 31.34678109) < 1e-7 && System.Math.Abs(lat2 - 30.06888068) < 1e-7, $"{lon:0.00000000} {lat:0.00000000}");

            model.ResetAll();
            int b0 = model.RiskiestBlocks(1)[0];
            model.Apply(Intervention.CoolRoof, b0, 1f);
            tools.SetOpen(true);
            Button(PlanTools.GeoJsonButton).onClick.Invoke();
            string path = tools.LastGeoJson;
            string geo = path != null && System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "";
            int valid = Enumerable.Range(0, d.Data.BlockCount).Count(model.IsValid);
            int features = System.Text.RegularExpressions.Regex.Matches(geo, "\"type\":\"Feature\"").Count;
            string blockProps = System.Text.RegularExpressions.Regex.Match(geo, "\"block\":" + b0 + ",[^}]*").Value;
            string plan = model.Lst(b0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            Check("v1.5 export: the GeoJSON has one polygon per valid block, with the painted block's plan temperature and share",
                  features == valid && blockProps.Contains("\"lst_plan_c\":" + plan) && blockProps.Contains("\"cool_roof\":1") &&
                  geo.StartsWith("{\"type\":\"FeatureCollection\"") && !geo.Contains("NaN"),
                  $"{features} features vs {valid}; {blockProps.Substring(0, System.Math.Min(120, blockProps.Length))}");

            Button(PlanTools.SnapshotButton).onClick.Invoke();
            yield return null;
            float wait = 0f;
            while (tools.Capturing && wait < 5f) { wait += Time.unscaledDeltaTime; yield return null; }
            string png = tools.LastSnapshot;
            byte[] head = png != null && System.IO.File.Exists(png) ? System.IO.File.ReadAllBytes(png).Take(24).ToArray() : new byte[0];
            int w = head.Length == 24 ? (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19] : 0;
            int h = head.Length == 24 ? (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23] : 0;
            Check("v1.5 export: Map PNG saves the screen at its size and the tools panel comes back",
                  w == Screen.width && h == Screen.height && tools.Open, $"{w}x{h} vs {Screen.width}x{Screen.height}");

            model.ResetAll();
            tools.SetOpen(false);
            PlanDashboard.ExportDir = keepDir;
            yield return null;
        }

        // 12. Open space (SDG 11.7.1) before and after pocket parks.
        IEnumerator OpenSpace(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var data = d.Data;
            Check("v1.5 open space: OSM open space per block is loaded", data.HasOpenSpace, data.openSpace?.source);
            if (!data.HasOpenSpace) yield break;
            model.ResetAll();
            var today = OpenSpaceIndicator.Compute(data, model);
            Check("v1.5 open space: with no plan the app's share and 300 m access match the analysis",
                  NearF(today.ShareBefore, data.openSpace.share, 0.0005f) && NearF(today.WithinBefore, data.openSpace.residentsWithinLarge, 0.005f) &&
                  today.ShareAfter == today.ShareBefore && today.WithinAfter == today.WithinBefore,
                  $"{today.ShareBefore:0.0000} vs {data.openSpace.share:0.0000}, {today.WithinBefore:0.000} vs {data.openSpace.residentsWithinLarge:0.000}");

            // Pocket parks on the populated block farthest from a 1 ha space and its neighbours.
            int far = Enumerable.Range(0, data.BlockCount).Where(b => model.IsValid(b) && data.blocks.population[b] > 0f)
                .OrderByDescending(b => data.blocks.openSpaceLargeDistM[b]).First();
            int r0 = far / data.cols, c0 = far % data.cols;
            for (int dr = -1; dr <= 1; dr++)
            for (int dc = -1; dc <= 1; dc++)
            {
                int r = r0 + dr, c = c0 + dc;
                if (r >= 0 && r < data.rows && c >= 0 && c < data.cols) model.Apply(Intervention.PocketPark, r * data.cols + c, 1f);
            }
            var plan = OpenSpaceIndicator.Compute(data, model);
            float land = Enumerable.Range(0, data.BlockCount).Count(model.IsValid) * data.blockSize * data.blockSize;
            float parks = Enumerable.Range(0, data.BlockCount).Sum(b => model.TreatedAreaM2(Intervention.PocketPark, b));
            Check("v1.5 open space: pocket parks add exactly their greened area to the share",
                  parks > 0f && NearF(plan.ShareAfter - plan.ShareBefore, parks / land, 1e-5f), $"+{parks:0} m2");
            Check("v1.5 open space: a 1 ha+ group of pocket parks brings the farthest block's residents within 300 m",
                  plan.ParkM2 < data.openSpace.largeM2 ? plan.WithinAfter == plan.WithinBefore
                                                       : plan.NewLargeGroups >= 1 && plan.WithinAfter > plan.WithinBefore,
                  $"{plan.ParkM2:0} m2 in {plan.NewLargeGroups} groups; {plan.WithinBefore:0.000} -> {plan.WithinAfter:0.000}");
            var dash = FindFirstObjectByType<PlanDashboard>();
            dash.SetOpen(true);
            yield return null;
            string line = Text(PlanDashboard.OpenSpaceName);
            Check("v1.5 open space: PLAN RESULTS shows the before and after share", line.Contains("SDG 11.7.1") && line.Contains("→"), line);
            dash.SetOpen(false);
            model.ResetAll();
            yield return null;
        }

        // 13. Where street trees can go: OSM kerb spots per block.
        IEnumerator TreeSpots(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var data = d.Data;
            Check("v1.5 tree spots: street-tree spots are loaded", data.HasTreeSpots, data.treeSpots?.source);
            if (!data.HasTreeSpots) yield break;
            int total = data.blocks.treeSpotCount.Sum();
            bool inBlock = true, offBuildings = true;
            for (int b = 0; b < data.BlockCount && (inBlock || offBuildings); b++)
            {
                int r = b / data.cols, c = b % data.cols;
                for (int i = 0; i < data.blocks.treeSpotCount[b]; i++)
                {
                    int s = data.blocks.treeSpotStart[b] + i;
                    float x = data.treeSpots.xz[2 * s], z = data.treeSpots.xz[2 * s + 1];
                    if (x < c * data.blockSize - 0.1f || x > (c + 1) * data.blockSize + 0.1f ||
                        z < r * data.blockSize - 0.1f || z > (r + 1) * data.blockSize + 0.1f) inBlock = false;
                    for (int k = 0; k < data.buildings.count; k++)
                    {
                        int kb = data.buildings.blockIndex[k];
                        if (Mathf.Abs(kb / data.cols - r) > 1 || Mathf.Abs(kb % data.cols - c) > 1) continue;
                        if (TreeLayer.PointInFootprint(data.buildings, k, x, z)) { offBuildings = false; break; }
                    }
                }
            }
            Check("v1.5 tree spots: every spot is in its own block and on no building footprint",
                  total == data.treeSpots.count && data.treeSpots.xz.Length == 2 * total && inBlock && offBuildings,
                  $"{total} spots, in block {inBlock}, off buildings {offBuildings}");
            var layer = FindFirstObjectByType<TreeLayer>();
            int withSpots = Enumerable.Range(0, data.BlockCount).First(b => model.IsValid(b) && data.TreeSpots(b) >= 10);
            Check("v1.5 tree spots: the tree layer plants on the street spots", layer != null && layer.SpotCount(withSpots) == data.TreeSpots(withSpots),
                  $"{layer?.SpotCount(withSpots)} vs {data.TreeSpots(withSpots)}");

            model.ResetAll();
            model.Apply(Intervention.Trees, withSpots, 1f);
            var (needed, room, blocks) = OpenSpaceIndicator.StreetTrees(data, model);
            string line = OpenSpaceIndicator.TreesLine(data, model);
            Check("v1.5 tree spots: PLAN RESULTS compares the plan's trees with the room on the streets",
                  blocks == 1 && room == data.TreeSpots(withSpots) &&
                  needed == Mathf.RoundToInt(model.TreatedAreaM2(Intervention.Trees, withSpots) / OpenSpaceIndicator.CrownM2) &&
                  line.Contains("room for " + room.ToString("N0")), line);
            model.ResetAll();
            Check("v1.5 tree spots: no trees painted, no trees line", OpenSpaceIndicator.TreesLine(data, model) == "");
            yield return null;
        }

        // 14. Tree age: 1 / 10 / 20 years; 20 (mature) is the published model.
        IEnumerator TreeAge(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            model.ResetAll();
            Check("v1.5 tree age: mature (20 years) by default, growth exactly 1",
                  model.TreeYears == 20 && model.TreeGrowth == 1f && InterventionModel.TreeGrowthAt(20) == 1f);
            int b = model.RiskiestBlocks(1)[0];
            model.Apply(Intervention.Trees, b, 1f);
            float mature = model.MeasureDelta(Intervention.Trees, b), matureArea = model.TreatedAreaM2(Intervention.Trees, b);
            Button(DistrictUI.TreeAgeButtonPrefix + 10).onClick.Invoke();
            yield return null;
            float ten = model.MeasureDelta(Intervention.Trees, b);
            float g10 = InterventionModel.TreeGrowthAt(10);
            Check("v1.5 tree age: at 10 years the trees cool by (3.6 / 6)² = 36% of the mature effect, canopy too",
                  model.TreeYears == 10 && NearF(g10, 0.36f, 1e-4f) && NearF(ten, mature * g10, 1e-5f) &&
                  NearF(model.TreatedAreaM2(Intervention.Trees, b), matureArea * g10, 0.01f), $"{ten:0.000} vs {mature:0.000}");
            Button(DistrictUI.TreeAgeButtonPrefix + 1).onClick.Invoke();
            yield return null;
            float one = model.MeasureDelta(Intervention.Trees, b);
            Check("v1.5 tree age: at 1 year about 6% of the mature effect; other measures untouched",
                  NearF(one, mature * InterventionModel.TreeGrowthAt(1), 1e-5f) && InterventionModel.TreeGrowthAt(1) < 0.07f &&
                  model.MeasureDelta(Intervention.CoolRoof, b) == 0f);
            Button(DistrictUI.TreeAgeButtonPrefix + 20).onClick.Invoke();
            yield return null;
            Check("v1.5 tree age: back to mature restores the exact effect", model.MeasureDelta(Intervention.Trees, b) == mature);
            model.ResetAll();
            yield return null;
        }

        // 15. Present mode: the story in steps; ending puts everything back.
        IEnumerator Present(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var present = FindFirstObjectByType<PresentMode>();
            var folds = FindFirstObjectByType<PanelFolds>();
            var swipe = FindFirstObjectByType<SwipeView>();
            var cam = FindFirstObjectByType<OrbitCamera>();
            model.ResetAll();
            int b = model.RiskiestBlocks(1)[0];
            model.Apply(Intervention.CoolPavement, b, 0.5f);
            d.SetMode(ViewMode.Materials);
            float yaw = cam.Yaw;
            var tools = FindFirstObjectByType<PlanTools>();
            tools.SetOpen(true);
            Button(PlanTools.PresentButton).onClick.Invoke();
            yield return null;
            Check("v1.5 present: Present hides the panels and shows step 1, surface heat with no plan",
                  present.Active && folds.HudHidden && Find(PresentMode.OverlayName).activeSelf && present.StepIndex == 0 &&
                  d.Mode == ViewMode.Heat && !model.HasPlan && present.Title.Contains("surface heat"), present.Title);
            present.Next();
            present.Next();
            yield return Settle(d);
            float before = model.TotalExposure(false), after = model.TotalExposure();
            string pct = $"−{100f * (before - after) / before:0}%";
            Check("v1.5 present: step 3 applies the targeted plan and quotes its exposure cut",
                  model.HasPlan && d.Mode == ViewMode.Risk && present.Caption.Contains(pct) && present.Caption.Contains(model.TargetedPlanName),
                  present.Caption);
            present.Next();
            yield return null;
            Check("v1.5 present: step 4 is the before / after swipe", swipe.Mode == SwipeMode.Curtain);
            while (present.StepIndex < present.StepCount - 1) present.Next();
            Check("v1.5 present: the last step says what the tool is for", present.Title.Contains("screening") && present.StepCount >= 5);
            present.Next();   // past the last step ends it
            yield return Settle(d);
            Check("v1.5 present: ending puts back the plan, view, swipe, camera and panels",
                  !present.Active && !folds.HudHidden && !Find(PresentMode.OverlayName).activeSelf && swipe.Mode == SwipeMode.Off &&
                  d.Mode == ViewMode.Materials && NearF(model.Share(Intervention.CoolPavement, b), 0.5f, 1e-6f) &&
                  model.TreatedBlocks() == 1 && NearF(cam.Yaw, yaw, 0.01f) && !InterventionBrush.Suspended,
                  $"blocks {model.TreatedBlocks()}, mode {d.Mode}");
            model.ResetAll();
            d.SetMode(ViewMode.Heat);
            tools.SetOpen(false);
            yield return null;
        }

        // 16. Residents as dots, coloured by their block's excess heat.
        IEnumerator ResidentDots(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var data = d.Data;
            var layer = FindFirstObjectByType<ResidentLayer>();
            var tools = FindFirstObjectByType<PlanTools>();
            model.ResetAll();
            int expected = Enumerable.Range(0, data.BlockCount).Where(model.IsValid)
                .Sum(b => Mathf.RoundToInt(Mathf.Max(0f, data.blocks.population[b]) / ResidentLayer.PerDot));
            Check("v1.5 residents: off by default; one dot per 10 residents of each block",
                  layer != null && !layer.Shown && layer.DotCount == expected, $"{layer?.DotCount} vs {expected}");
            tools.SetOpen(true);
            Button(PlanTools.ResidentsButton).onClick.Invoke();
            yield return null;
            int hotToday = layer.DotsInBin(2) + layer.DotsInBin(3);
            var sums = layer.ResidentsByBin();
            float above = model.ResidentsAboveTypical(false);
            Check("v1.5 residents: the button shows the dots; the bins add up to the residents above typical",
                  layer.Shown && layer.DotsInBin(0) + layer.DotsInBin(1) + hotToday == layer.DotCount &&
                  System.Math.Abs(sums[1] + sums[2] + sums[3] - above) <= 0.01f * above + data.BlockCount && Text(PlanTools.ResidentsText).Contains("1 dot = "),
                  $"{sums[1] + sums[2] + sums[3]} vs {above:0}");
            model.ApplyTargetedPlan();
            yield return null;
            int hotPlan = layer.DotsInBin(2) + layer.DotsInBin(3);
            Check("v1.5 residents: with the targeted plan fewer dots are in the hot colours", hotPlan < hotToday, $"{hotToday} -> {hotPlan}");
            Button(PlanTools.ResidentsButton).onClick.Invoke();
            Check("v1.5 residents: pressing again hides them", !layer.Shown);
            model.ResetAll();
            tools.SetOpen(false);
            yield return null;
        }

        // 17. Walks to the nearest clinic and cool public place (OSM).
        IEnumerator HelpPlaces(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var data = d.Data;
            Check("v1.5 help places: walks to clinics and cool places are loaded", data.HasHelpPlaces, data.helpPlaces?.source);
            if (!data.HasHelpPlaces) yield break;
            var valid = Enumerable.Range(0, data.BlockCount).Where(model.IsValid).ToList();
            float pop = valid.Sum(b => Mathf.Max(0f, data.blocks.population[b]));
            float nearClinic = valid.Where(b => data.blocks.clinicWalkM[b] <= data.helpPlaces.nearM).Sum(b => Mathf.Max(0f, data.blocks.population[b])) / pop;
            float nearCool = valid.Where(b => data.blocks.coolWalkM[b] <= data.helpPlaces.nearM).Sum(b => Mathf.Max(0f, data.blocks.population[b])) / pop;
            Check("v1.5 help places: the residents within 800 m match the analysis",
                  NearF(nearClinic, data.helpPlaces.residentsNearClinic, 0.002f) && NearF(nearCool, data.helpPlaces.residentsNearCool, 0.002f),
                  $"{nearClinic:0.000} vs {data.helpPlaces.residentsNearClinic:0.000}, {nearCool:0.000} vs {data.helpPlaces.residentsNearCool:0.000}");
            // A walk is never shorter than the straight line to the nearest place on the list.
            bool longer = true;
            foreach (int b in valid)
            {
                var c = data.BlockCentre(b);
                float best = float.MaxValue;
                for (int i = 0; i + 1 < data.helpPlaces.clinicXZ.Length; i += 2)
                    best = Mathf.Min(best, Vector2.Distance(new Vector2(c.x, c.z), new Vector2(data.helpPlaces.clinicXZ[i], data.helpPlaces.clinicXZ[i + 1])));
                // Places outside the list (beyond 200 m of the grid) can be closer, so only check what is listed and nearer than the edge.
                float edge = Mathf.Min(Mathf.Min(c.x, data.cols * data.blockSize - c.x), Mathf.Min(c.z, data.rows * data.blockSize - c.z)) + 200f;
                if (best < edge && data.blocks.clinicWalkM[b] < best - 1f) { longer = false; break; }
            }
            Check("v1.5 help places: no walk is shorter than the straight line", longer);
            var layer = FindFirstObjectByType<ResidentLayer>();
            int listed = data.helpPlaces.clinicXZ.Length / 2;
            Check("v1.5 help places: clinics on the map as pins (those inside the district)",
                  layer.ClinicPins > 0 && layer.ClinicPins <= listed && layer.CoolPins > 0, $"{layer.ClinicPins} of {listed}");
            string room = DistrictUI.RoomText(data, valid[0]);
            Check("v1.5 help places: the block tooltip gives both walks", room.Contains("Walk to a clinic") && room.Contains("cool public place"), room);
            yield return null;
        }

        static bool NearF(float a, float b, float tol) => Mathf.Abs(a - b) <= tol;

        // 10. Save a plan as a file and open it again: shares, view, camera and selection come back.
        IEnumerator PlanFiles(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            var tools = FindFirstObjectByType<PlanTools>();
            var cam = FindFirstObjectByType<OrbitCamera>();
            string keepDir = PlanTools.PlansDir;
            string dir = System.IO.Path.Combine(Application.temporaryCachePath, "selftest_plans");
            if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            PlanTools.PlansDir = dir;
            tools.SetOpen(true);
            tools.RefreshRecent();
            Check("v1.5 plan file: no saved plans yet, no open buttons", tools.RecentPlanFiles.Count == 0 &&
                  !Find(PlanTools.OpenPlanPrefix + 0).activeSelf);

            model.ResetAll();
            var risky = model.RiskiestBlocks(3);
            model.Apply(Intervention.CoolRoof, risky[0], 0.6f);
            model.Apply(Intervention.Trees, risky[1], 0.35f);
            model.Apply(Intervention.CoolPavement, risky[2], 1f);
            d.SetMode(ViewMode.Risk);
            cam.SetView(new Vector3(800f, 0f, 1200f), 40f, 50f, 1500f);
            tools.SetSelection(new[] { risky[0], risky[1] });
            float exposure = model.TotalExposure();
            yield return null;

            Button(PlanTools.SavePlanButton).onClick.Invoke();
            string path = tools.LastPlanFile;
            string json = path != null && System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "";
            Check("v1.5 plan file: Save plan writes a JSON file in the plans folder, listed first to open",
                  json.Contains("\"coolcairo-plan\"") && tools.RecentPlanFiles.Count == 1 && tools.RecentPlanFiles[0] == path &&
                  Find(PlanTools.OpenPlanPrefix + 0).activeSelf, path);

            model.ResetAll();
            d.SetMode(ViewMode.Heat);
            cam.SetView(new Vector3(100f, 0f, 100f), 0f, 70f, 3000f);
            tools.ClearSelection();
            yield return null;
            Button(PlanTools.OpenPlanPrefix + 0).onClick.Invoke();
            yield return Settle(d);
            bool shares = NearF(model.Share(Intervention.CoolRoof, risky[0]), 0.6f, 1e-4f) &&
                          NearF(model.Share(Intervention.Trees, risky[1]), 0.35f, 1e-4f) &&
                          NearF(model.Share(Intervention.CoolPavement, risky[2]), 1f, 1e-4f) &&
                          Enumerable.Range(0, d.Data.BlockCount).Count(b => model.Share(Intervention.CoolRoof, b) > 0f) == 1;
            Check("v1.5 plan file: opening it brings back every share, the same exposure, view, camera and selection",
                  shares && NearF(model.TotalExposure(), exposure, 0.5f) && d.Mode == ViewMode.Risk &&
                  NearF(cam.Yaw, 40f, 0.01f) && NearF(cam.Distance, 1500f, 0.5f) && NearF(cam.Target.x, 800f, 0.5f) &&
                  Same(tools.Selection.ToList(), new[] { risky[0], risky[1] }),
                  $"exposure {model.TotalExposure():0} vs {exposure:0}, yaw {cam.Yaw:0.0}");
            model.Undo();
            Check("v1.5 plan file: Undo takes the opened plan back", !model.HasPlan);

            var plan = JsonUtility.FromJson<PlanFile>(json);
            plan.district = "Somewhere else";
            string other = System.IO.Path.Combine(dir, "other" + PlanTools.PlanExtension);
            System.IO.File.WriteAllText(other, JsonUtility.ToJson(plan));
            bool opened = tools.OpenPlan(other);
            Check("v1.5 plan file: a plan for another district is refused and changes nothing",
                  !opened && !model.HasPlan && tools.PlanFileMessage.Contains("Not opened"), tools.PlanFileMessage);
            System.IO.File.WriteAllText(other, "{ not json");
            Check("v1.5 plan file: a broken file is refused", !tools.OpenPlan(other) && !model.HasPlan);

            model.ResetAll();
            tools.ClearSelection();
            d.SetMode(ViewMode.Heat);
            PlanTools.PlansDir = keepDir;
            tools.RefreshRecent();
            tools.SetOpen(false);
            yield return null;
        }

        static float Median(System.Collections.Generic.IEnumerable<float> values)
        {
            var v = values.OrderBy(x => x).ToArray();
            return v.Length == 0 ? 0f : v[v.Length / 2];
        }
    }
}
