using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Automated checks of the real app, run inside the built player:
    //   CoolCairo.exe -selftest -logFile selftest.log
    // It flies into Nasr City by itself, checks the heat colour schemes, the brush footprint and
    // block highlight, the analysis-maps popup and the live HUD effects (fades, animated readouts,
    // paint feedback, heat shimmer, ticker, sun, idle drift), logs one "[SelfTest] PASS/FAIL" line per check
    // and a summary, then quits with exit code 0 (all passed) or 1 (any failed).
    // Does nothing unless the flag is present.
    public partial class SelfTest : MonoBehaviour
    {
        int _passed, _failed;
        readonly List<string> _failures = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!Environment.GetCommandLineArgs().Contains("-selftest")) return;
            var go = new GameObject("SelfTest");
            DontDestroyOnLoad(go);
            go.AddComponent<SelfTest>().StartCoroutine(go.GetComponent<SelfTest>().Run());
        }

        IEnumerator Run()
        {
            GameDock.OptionsOpenAtStart = true;
            if (L.Arabic) { yield return ArabicRun(); yield break; }
            Debug.Log("[SelfTest] start");
            IntroController intro = null;
            while ((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) yield return null;
            StartQuestion(intro);
            CityFiles();
            yield return Search(intro);
            yield return Analyze(intro);
            intro.ChooseCity(0);

            DistrictView district = null;
            while ((district = FindFirstObjectByType<DistrictView>()) == null || district.Model == null) yield return null;
            Check("cities: choosing Cairo opens Nasr City", CityCatalog.CairoSelected && district.Data.name == "Nasr City",
                  district.Data.name);
            var ui = FindFirstObjectByType<DistrictUI>();
            var brush = FindFirstObjectByType<InterventionBrush>();
            var highlight = FindFirstObjectByType<BlockHighlight>();
            yield return null;   // let DistrictUI.Start and the first Update run
            yield return null;

            yield return HeatPalettes(district, ui);
            yield return FootprintAndHighlight(district, brush, highlight);
            yield return AnalysisMaps(district, ui);
            yield return DataConfidence(district);
            yield return V15(district, ui);
            yield return V16(district, ui);
            yield return EnmapMaterials(district);
            yield return V110(district);
            yield return V112(district, ui);
            // The report's figures below are the Sentinel-2 proof of concept.
            district.Model.Source = MaterialSource.Sentinel2;
            yield return null;
            yield return PlanPanel(district);
            yield return PlannerTools(district);
            yield return Swipe(district);
            yield return Assistant(district, ui);
            yield return LiveHud(district, ui, brush);
            yield return FrameTime(district);
            Unchanged(district);
            yield return SecondCity();
            yield return PlanReviewMode();
            yield return ReviewFromTheStart();

            Debug.Log($"[SelfTest] SUMMARY {_passed} passed, {_failed} failed" +
                      (_failed > 0 ? ": " + string.Join("; ", _failures) : ""));
            Application.Quit(_failed > 0 ? 1 : 0);
        }

        // ---------- 1. heat colour schemes ----------

        IEnumerator HeatPalettes(DistrictView d, DistrictUI ui)
        {
            float reference = d.Data.model.heatReferenceC;
            Check("palette: default is Report", d.Palette == HeatPalette.Report, $"was {d.Palette}");

            d.SetPalette(HeatPalette.Report);
            Check("palette Report: typical block is light grey #F0EFEC",
                  Near(d.HeatColor(reference), Hex(0xF0EFEC)), Show(d.HeatColor(reference)));
            var cool = d.HeatColor(reference - 1.5f);
            var hot = d.HeatColor(reference + 1.5f);
            Check("palette Report: cooler than typical is blue", cool.b > cool.r + 0.1f, Show(cool));
            Check("palette Report: hotter than typical is orange", hot.r > hot.b + 0.1f, Show(hot));

            d.SetPalette(HeatPalette.Inferno);
            Check("palette Inferno: coolest end black, hottest pale yellow",
                  Near(d.HeatColor(d.HeatMin), Hex(0x000004)) && Near(d.HeatColor(d.HeatMax), Hex(0xFCFFA4)),
                  Show(d.HeatColor(d.HeatMin)) + " .. " + Show(d.HeatColor(d.HeatMax)));

            d.SetPalette(HeatPalette.Warm);
            Check("palette Warm: coolest end pale yellow, hottest dark red",
                  Near(d.HeatColor(d.HeatMin), Hex(0xFFFFB2)) && Near(d.HeatColor(d.HeatMax), Hex(0xBD0026)),
                  Show(d.HeatColor(d.HeatMin)) + " .. " + Show(d.HeatColor(d.HeatMax)));

            // The buttons in the colour key switch the scheme.
            Button("Palette_Inferno").onClick.Invoke();
            Check("palette buttons: Inferno button selects Inferno", d.Palette == HeatPalette.Inferno, $"was {d.Palette}");
            Button("Palette_Report").onClick.Invoke();
            Check("palette buttons: Report button selects Report", d.Palette == HeatPalette.Report, $"was {d.Palette}");

            // The map really recolours: a block's ground pixel changes with the scheme.
            // (Switching cross-fades for 0.4 s, so read the pixels once each fade has finished.)
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
            var ground = Ground(d);
            int block = Enumerable.Range(0, d.Data.BlockCount).First(d.Model.IsValid);
            var reportPixel = ground.GetPixel(block % d.Data.cols, block / d.Data.cols);
            d.SetPalette(HeatPalette.Inferno);
            yield return Settle(d);
            var infernoPixel = ground.GetPixel(block % d.Data.cols, block / d.Data.cols);
            Check("palette: the ground map recolours when the scheme changes", !Near(reportPixel, infernoPixel),
                  Show(reportPixel) + " vs " + Show(infernoPixel));
            d.SetPalette(HeatPalette.Report);

            // The scheme buttons only show in the Surface heat view; the key's title names the reference.
            d.SetMode(ViewMode.Heat);
            yield return null;
            var row = Find("LegendPalettes");
            Check("legend: scheme buttons shown in Surface heat", row != null && row.activeInHierarchy);
            Check("legend: Report title names the typical block",
                  Text("LegendTitle").Contains("typical block"), Text("LegendTitle"));
            d.SetMode(ViewMode.Materials);
            yield return null;
            Check("legend: scheme buttons hidden in Materials", row != null && !row.activeInHierarchy);
        }

        // ---------- 2. brush footprint and block highlight ----------

        IEnumerator FootprintAndHighlight(DistrictView d, InterventionBrush brush, BlockHighlight highlight)
        {
            int cols = d.Data.cols;
            int interior = 12 * cols + 12;   // row 12, column 12: far from the edges
            brush.Radius = 0;
            Check("footprint: radius 0 is one block", Same(brush.Footprint(interior), new[] { interior }));
            brush.Radius = 1;
            Check("footprint: radius 1 is a plus of 5 blocks", Same(brush.Footprint(interior),
                  new[] { interior, interior - 1, interior + 1, interior - cols, interior + cols }));
            Check("footprint: radius 1 in the corner is 3 blocks", brush.Footprint(0).Count == 3,
                  $"{brush.Footprint(0).Count}");
            brush.Radius = 2;
            Check("footprint: radius 2 is 13 blocks", brush.Footprint(interior).Count == 13, $"{brush.Footprint(interior).Count}");

            // Painting changes exactly the outlined blocks, nothing else.
            brush.Radius = 1;
            brush.Tool = Intervention.CoolRoof;
            d.Model.ResetAll();
            typeof(InterventionBrush).GetMethod("PaintAround", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(brush, new object[] { interior, 1f });
            var painted = Enumerable.Range(0, d.Data.BlockCount).Where(b => d.Model.Share(Intervention.CoolRoof, b) > 0f);
            var expected = brush.Footprint(interior).Where(d.Model.IsValid);
            Check("footprint: painting changes exactly the footprint blocks", Same(painted.ToList(), expected.ToArray()),
                  $"painted {painted.Count()}, expected {expected.Count()}");
            d.Model.ResetAll();

            // The highlight's two outlines exist, and its mesh draws 4 strips (16 corners) per block.
            Check("highlight: hover and brush-area outlines exist",
                  highlight != null && Find("HoverOutline") != null && Find("BrushArea") != null);
            var mesh = new Mesh();
            typeof(BlockHighlight).GetMethod("Fill", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(highlight, new object[] { mesh, brush.Footprint(interior), 3f, 0.6f });
            float s = d.Data.blockSize;
            var area = new Bounds();
            area.SetMinMax(new Vector3((12 - 1) * s, 0.5f, (12 - 1) * s), new Vector3((12 + 2) * s, 0.7f, (12 + 2) * s));
            Check("highlight: outline mesh is 4 strips per footprint block, on those blocks",
                  mesh.vertexCount == 16 * 5 && area.Contains(mesh.bounds.min) && area.Contains(mesh.bounds.max),
                  $"{mesh.vertexCount} vertices, bounds {mesh.bounds}");
            yield return null;
        }

        // ---------- 3. analysis maps popup ----------

        IEnumerator AnalysisMaps(DistrictView d, DistrictUI ui)
        {
            var figures = (AnalysisFigure[])typeof(DistrictUI).GetField("figures", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ui);
            Check("figures: 10 linked, all with an image", figures != null && figures.Length == 10 && figures.All(f => f.image != null),
                  $"{figures?.Length} linked, {figures?.Count(f => f.image == null)} without image");
            int Count(ViewMode m) => figures.Count(f => f.view == m);
            Check("figures: Materials 3 (two EnMAP maps first), Surface heat 4 (with surface vs air), Heat risk 2, Growth 1",
                  Count(ViewMode.Materials) == 3 && figures.First(f => f.view == ViewMode.Materials).image.name.Contains("enmap") && Count(ViewMode.Heat) == 4 && Count(ViewMode.Risk) == 2 && Count(ViewMode.Growth) == 1);
            Check("figures: images are sharp but not oversized (500-2048 px wide)",
                  figures.All(f => f.image.width >= 500 && f.image.width <= 2048),
                  string.Join(", ", figures.Select(f => f.image.width)));
            // A power-of-two resize stretched the charts (1939 x 566 became 2048 x 512).
            bool Pot(int v) => (v & (v - 1)) == 0;
            Check("figures: kept at their own size, not stretched to powers of two",
                  figures.All(f => !(Pot(f.image.width) && Pot(f.image.height))),
                  string.Join(", ", figures.Select(f => $"{f.image.width}x{f.image.height}")));
            Check("figures: stored block-compressed (BC7), a quarter of the memory",
                  figures.All(f => f.image.format == TextureFormat.BC7),
                  string.Join(", ", figures.Select(f => f.image.format).Distinct()));
            Check("figures: every EnMAP map carries the DLR credit",
                  figures.Where(f => f.image.name.Contains("hyperspectral") || f.image.name.Contains("enmap") ||
                                     f.image.name.Contains("material_map")).Count(f => f.caption.Contains("© DLR")) == 3);

            d.SetMode(ViewMode.Heat);
            yield return null;
            var open = Button("FiguresButton");
            Check("figures button: shows the count for Surface heat",
                  open.GetComponentInChildren<TextMeshProUGUI>().text.Contains("(5)"), open.GetComponentInChildren<TextMeshProUGUI>().text);

            open.onClick.Invoke();
            yield return null;
            var popup = Find("FigurePopup");
            var image = Find("FigureImage").GetComponent<RawImage>();
            var first = figures.First(f => f.view == ViewMode.Heat);
            Check("popup: opens on the photo-vs-layer compare page, then the first Surface heat map",
                  popup.activeSelf && ui.Chart.Shown == ChartView.Kind.Swipe && Text("FigureCount") == "1 / 5",
                  $"active {popup.activeSelf}, count {Text("FigureCount")}, shown {ui.Chart?.Shown}");
            Button("FigureNext").onClick.Invoke();
            Check("popup: page 2 is the first Surface heat map", image.texture == first.image && image.enabled, image.texture?.name);
            Check("popup: keeps the figure's shape",
                  Mathf.Abs(image.GetComponent<AspectRatioFitter>().aspectRatio - first.image.width / (float)first.image.height) < 0.01f);
            Button("FigurePrev").onClick.Invoke();
            Check("popup: Previous disabled on the first page", !Button("FigurePrev").interactable && Button("FigureNext").interactable);

            for (int k = 0; k < 4; k++) Button("FigureNext").onClick.Invoke();
            Check("popup: Next pages to the last map and stops", Text("FigureCount") == "5 / 5" && !Button("FigureNext").interactable,
                  Text("FigureCount"));

            Button("FigureClose").onClick.Invoke();
            yield return null;
            Check("popup: × closes it", !popup.activeSelf);

            // v1.4: model-fit and measures maps follow the materials button (EnMAP or Sentinel-2).
            var figuresFor = typeof(DistrictUI).GetMethod("FiguresFor", BindingFlags.NonPublic | BindingFlags.Instance);
            List<string> Names(ViewMode m) => ((List<AnalysisFigure>)figuresFor.Invoke(ui, new object[] { m })).Select(f => f.image.name).ToList();
            var heatEnmap = Names(ViewMode.Heat);
            var riskEnmap = Names(ViewMode.Risk);
            d.Model.Source = MaterialSource.Sentinel2;
            yield return null;
            var heatS2 = Names(ViewMode.Heat);
            var riskS2 = Names(ViewMode.Risk);
            d.Model.Source = MaterialSource.Enmap;
            yield return null;
            Check("figures: with EnMAP the heat and risk maps are the EnMAP model's; with Sentinel-2 the first model's",
                  heatEnmap.Contains("fig3_model_fit_enmap") && !heatEnmap.Contains("fig3_model_fit") &&
                  riskEnmap.Contains("fig5_interventions_enmap") && !riskEnmap.Contains("fig5_interventions") &&
                  heatS2.Contains("fig3_model_fit") && !heatS2.Contains("fig3_model_fit_enmap") &&
                  riskS2.Contains("fig5_interventions") && !riskS2.Contains("fig5_interventions_enmap") &&
                  heatEnmap.Count == 5 && heatS2.Count == 5 && heatEnmap[0] == ChartView.PhotoName,
                  $"EnMAP {string.Join(",", heatEnmap)} | {string.Join(",", riskEnmap)}; S2 {string.Join(",", heatS2)} | {string.Join(",", riskS2)}");

            d.SetMode(ViewMode.Growth);
            yield return null;
            Check("figures button: Growth has the photo compare and its chart (2)",
                  open.GetComponentInChildren<TextMeshProUGUI>().text.Contains("(2)"), open.GetComponentInChildren<TextMeshProUGUI>().text);
            open.onClick.Invoke();
            yield return null;
            Check("popup: two pages show Previous / Next and how to page", Button("FigurePrev").gameObject.activeSelf &&
                  Button("FigureNext").gameObject.activeSelf && Text("FigureKeys").Contains("TO PAGE"), Text("FigureKeys"));
            Button("FigureClose").onClick.Invoke();
            yield return null;
        }

        // ---------- 3b. data confidence ----------

        // Every block carries a confidence label from its inputs (analysis quality.py); the
        // Data confidence view colours blocks by it and the block card names it.
        IEnumerator DataConfidence(DistrictView d)
        {
            var data = d.Data;
            var b = data.blocks;
            Check("confidence: every block has a label, and the district shares match them", data.HasQuality &&
                  b.confidence.All(c => c >= 0 && c <= 2) && SharesMatch(data), data.HasQuality
                      ? $"{data.dataQuality.high:P1}/{data.dataQuality.medium:P1}/{data.dataQuality.low:P1}" : "no labels");
            Check("confidence: Cairo uses WorldPop, fills OSM gaps with Google / Microsoft outlines, checks footprints against Open Buildings",
                  !data.ResidentsFromGhsl && data.dataQuality.footprintsFilled > 0.3f && b.footprintFilledShare.Any(f => f > 0.5f) &&
                  data.dataQuality.footprintReference.StartsWith("Google Open Buildings"),
                  $"{data.dataQuality.footprintsFilled:P0} filled, {data.dataQuality.footprintReference}");

            Button(HudStyle.ViewButtonPrefix + ViewMode.Confidence).onClick.Invoke();
            yield return null;
            // The weakest label present: Cairo has no low block since the roof fill (Dec 2026).
            int low = System.Array.FindIndex(b.confidence, c => c == 0);
            if (low < 0) low = System.Array.FindIndex(b.confidence, c => c == 1);
            int lowLabel = low >= 0 ? b.confidence[low] : -1;
            int high = System.Array.FindIndex(b.confidence, c => c == 2);
            Check("confidence view: the button shows it, with its key, and colours blocks by label",
                  d.Mode == ViewMode.Confidence && Find("ConfidenceKeys").activeSelf && Text(HudStyle.LegendTitle).StartsWith("Data confidence") &&
                  low >= 0 && high >= 0 &&
                  d.BlockConfidenceColor(low) == (lowLabel == 0 ? DistrictView.ConfidenceLow : DistrictView.ConfidenceMedium) &&
                  d.BlockConfidenceColor(high) == DistrictView.ConfidenceHigh, $"mode {d.Mode}, weakest {low} ({lowLabel}), high {high}");

            string lowCard = DistrictUI.ConfidenceText(data, low), highCard = DistrictUI.ConfidenceText(data, high);
            string[] causes = { "footprints missing", "heights estimated", "residents estimated" };
            Check("confidence card: names the label, why, and where footprints, heights and residents come from",
                  low >= 0 && lowCard.Contains(DistrictUI.ConfidenceNames[lowLabel]) && causes.Any(lowCard.Contains) &&
                  lowCard.Contains("of built-up area mapped") &&
                  lowCard.Contains("residents WorldPop") && highCard.Contains("HIGH") && !highCard.Contains("missing"), lowCard);
            d.SetMode(ViewMode.Heat);
            yield return null;
        }

        static bool SharesMatch(DistrictData d)
        {
            var labels = d.blocks.confidence.Where((c, i) => d.blocks.valid[i] == 1).ToArray();
            float n = Mathf.Max(1, labels.Length);
            return Mathf.Abs(labels.Count(c => c == 2) / n - d.dataQuality.high) < 0.001f &&
                   Mathf.Abs(labels.Count(c => c == 1) / n - d.dataQuality.medium) < 0.001f &&
                   Mathf.Abs(labels.Count(c => c == 0) / n - d.dataQuality.low) < 0.001f;
        }

        // ---------- 4. plan results panel ----------

        IEnumerator PlanPanel(DistrictView d)
        {
            var panel = FindFirstObjectByType<PlanDashboard>();
            var model = d.Model;
            while (model.Undo()) { }   // earlier tests left steps behind
            model.ResetAll();          // start from no plan at all
            Check("plan panel: closed at start, the button opens it", panel != null && !panel.Open &&
                  InvokeAndReturn(() => Button(PlanDashboard.ToggleName).onClick.Invoke(), () => panel.Open));
            Check("plan panel: the colour key under it hides while it is open", !Find(HudStyle.Legend).activeSelf);
            yield return null;

            // Plan builder: its defaults are the report's plan; any other plan previews exactly
            // what applying it does.
            Button(PlanDashboard.TabBuild).onClick.Invoke();
            yield return null;
            // v1.11: Sentinel-2 heat model v3's park effect (−6.32) moves 529.6 (report 5.3) to 526.6.
            Check("plan builder: the default plan previews −89% (527 person·°C, 192 blocks; report 5.3: 530)",
                  Mathf.Abs(panel.LastPreview.exposure - 526.6f) < 1f && panel.LastPreview.blocks == 192 &&
                  Text(PlanDashboard.BuildPreview) == "−89%",
                  $"{panel.LastPreview.exposure:N1}, {panel.LastPreview.blocks} blocks, {Text(PlanDashboard.BuildPreview)}");
            Button(PlanDashboard.BuildMeasurePrefix + Intervention.CoolRoof).onClick.Invoke();
            Button(PlanDashboard.BuildMeasurePrefix + Intervention.PocketPark).onClick.Invoke();
            Button(PlanDashboard.BuildMeasurePrefix + Intervention.Trees).onClick.Invoke();
            Find(PlanDashboard.BuildShare).GetComponent<Slider>().value = 100;
            yield return null;
            float treesEverywhere = model.ExposureIfEverywhere(Intervention.Trees);
            Check("plan builder: street trees in every block preview the one-measure figure (−37%)",
                  Mathf.Abs(panel.LastPreview.exposure - treesEverywhere) < 0.5f,
                  $"{panel.LastPreview.exposure:N1} vs {treesEverywhere:N1}");
            Button(PlanDashboard.BuildApply).onClick.Invoke();
            yield return null;
            Check("plan builder: applying gives exactly the preview, and one Undo takes it back",
                  Mathf.Abs(model.TotalExposure() - panel.LastPreview.exposure) < 0.5f && model.Undo() && !model.HasPlan,
                  $"{model.TotalExposure():N1} vs {panel.LastPreview.exposure:N1}");
            Button(PlanDashboard.BuildDefaults).onClick.Invoke();
            var roofsParks = new[] { true, false, false, true };
            var byRisk = model.Preview(roofsParks, RankBy.HeatRisk, 1f / 3f, 1f);
            var byPotential = model.Preview(roofsParks, RankBy.CoolingPotential, 1f / 3f, 1f);
            Check("plan builder: ranking by cooling potential removes at least as much as by heat risk (same blocks count)",
                  byPotential.blocks == byRisk.blocks && byPotential.exposure <= byRisk.exposure + 0.01f,
                  $"potential {byPotential.exposure:N1} vs risk {byRisk.exposure:N1} person·°C");
            Button(PlanDashboard.TabResults).onClick.Invoke();
            yield return null;

            // One measure in every block: −68 / −37 / −55 / −55 % (report 5.3, straight-line model:
            // −68 / −26 / −55 / −54; v1.11's heat model v3 makes street trees stronger).
            float before = model.TotalExposure(false);
            var pct = new[] { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement, Intervention.PocketPark }
                .Select(k => 100f * (before - model.ExposureIfEverywhere(k)) / before).ToArray();
            Check("plan panel: one measure everywhere, Sentinel-2 heat model v3 (−68/−37/−55/−55%)",
                  Mathf.RoundToInt(pct[0]) == 68 && Mathf.RoundToInt(pct[1]) == 37 &&
                  Mathf.RoundToInt(pct[2]) == 55 && Mathf.RoundToInt(pct[3]) == 55,
                  string.Join(" / ", pct.Select(p => p.ToString("0.0"))));

            // The targeted plan: −89% (4,738 → 527 person·°C, 22,618 residents; report 5.3: 530).
            Button(PlanDashboard.TargetedName).onClick.Invoke();
            yield return null;
            float after = model.TotalExposure();
            Check("plan panel: the targeted plan removes 89% (4,738 → 527 person·°C)",
                  Mathf.Abs(after - 526.6f) < 1f && Text(PlanDashboard.HeadlineName) == "−89%",
                  $"{after:N1}, headline {Text(PlanDashboard.HeadlineName)}");
            int valid = Enumerable.Range(0, d.Data.BlockCount).Count(model.IsValid);
            Check("plan panel: it treats the riskiest third of blocks, 22,618 residents cooled",
                  model.TreatedBlocks() == valid / 3 && Mathf.Abs(model.ResidentsInCooledBlocks() - 22618f) < 1f,
                  $"{model.TreatedBlocks()} of {valid} blocks, {model.ResidentsInCooledBlocks():N0} residents");
            float aboveBefore = model.ResidentsAboveTypical(false), aboveAfter = model.ResidentsAboveTypical();
            var cooled = model.TreatedCooling();
            Check("plan panel: residents in above-typical heat 7,876 → 1,503; treated blocks cool 1.71 °C, up to 3.3",
                  Mathf.Abs(aboveBefore - 7876f) < 1f && Mathf.Abs(aboveAfter - 1503f) < 1f &&
                  cooled.blocks == 192 && Mathf.Abs(cooled.after - cooled.before + 1.712f) < 0.01f &&
                  Mathf.Abs(cooled.maxCooling + 3.338f) < 0.01f,
                  $"{aboveBefore:N0} → {aboveAfter:N0}; {cooled.blocks} blocks {cooled.before:0.000} → {cooled.after:0.000}, max {cooled.maxCooling:0.000}");
            yield return null;
            Check("readouts: with a plan the temperature card shows the treated blocks",
                  Find(HudStyle.KpiDelta).transform.Find(HudStyle.KpiSub).GetComponent<TextMeshProUGUI>().text.StartsWith("192 blocks · up to −3.3") &&
                  Find(HudStyle.KpiDelta).GetComponentsInChildren<TextMeshProUGUI>().Any(t => t.text.Contains("TREATED")),
                  Find(HudStyle.KpiDelta).transform.Find(HudStyle.KpiSub).GetComponent<TextMeshProUGUI>().text);
            var removed = model.ExposureRemovedByMeasure();
            Check("plan panel: the measures' shares add up to the total removed (roofs + parks only)",
                  Mathf.Abs(removed.Sum() - (before - after)) < 0.5f && removed[(int)Intervention.Trees] == 0f &&
                  removed[(int)Intervention.CoolPavement] == 0f && removed[(int)Intervention.CoolRoof] > 0f &&
                  removed[(int)Intervention.PocketPark] > 0f,
                  $"sum {removed.Sum():N1} vs {before - after:N1}");

            // Riskiest blocks: ten, most exposure first; a click flies there and outlines the block.
            Button(PlanDashboard.TabRiskiest).onClick.Invoke();
            yield return null;
            var shown = panel.RiskBlocksShown.ToList();
            int top = Enumerable.Range(0, d.Data.BlockCount).OrderByDescending(b => model.Exposure(b)).First();
            bool sorted = shown.Zip(shown.Skip(1), (a, b) => model.Exposure(a) >= model.Exposure(b)).All(x => x);
            Check("plan panel: the riskiest list shows 10 blocks, most exposure first",
                  shown.Count == 10 && sorted && shown[0] == top, $"{shown.Count} rows, first {shown.FirstOrDefault()} vs {top}");
            Button(PlanDashboard.RiskRowPrefix + 0).onClick.Invoke();
            yield return new WaitForSeconds(1.2f);
            var cam = FindFirstObjectByType<OrbitCamera>();
            float s = d.Data.blockSize;
            var centre = new Vector3((top % d.Data.cols + 0.5f) * s, 0f, (top / d.Data.cols + 0.5f) * s);
            Check("plan panel: a click flies the camera to the block and outlines it",
                  Vector3.Distance(cam.Target, centre) < 1f && FindFirstObjectByType<BlockHighlight>().FocusShown,
                  $"target {cam.Target}, block centre {centre}");
            yield return new WaitForSeconds(4.5f);   // longer than a plain focus outline lasts
            var dui = FindFirstObjectByType<DistrictUI>();
            var card = Find(HudStyle.Tooltip);
            Check("plan panel: the chosen block stays outlined and its info card opens (pinned)",
                  dui.PinnedBlock == top && FindFirstObjectByType<BlockHighlight>().FocusShown && card.activeSelf &&
                  Text(HudStyle.TooltipTitle).Contains($"BLOCK {top:0000}") && Text(HudStyle.TooltipTitle).Contains("PINNED"),
                  $"pinned {dui.PinnedBlock}, card {card.activeSelf}, title {Text(HudStyle.TooltipTitle)}");
            dui.Unpin();

            Check("plan panel: one Undo takes the targeted plan back", model.Undo() && !model.HasPlan);
            Button(PlanDashboard.TabResults).onClick.Invoke();
            Button(PlanDashboard.ToggleName).onClick.Invoke();
            yield return null;
            Check("plan panel: the button closes it again, the colour key comes back", !panel.Open && Find(HudStyle.Legend).activeSelf);
        }

        // ---------- 4b. planner tools (v1.4): costs, plans A / B, exports ----------

        IEnumerator PlannerTools(DistrictView d)
        {
            var panel = FindFirstObjectByType<PlanDashboard>();
            var model = d.Model;
            model.ResetAll();
            var costs = UnitCosts.Load();
            Check("costs: every measure has a published unit cost with its source and link (low ≤ central ≤ high)",
                  costs.Complete && costs.treeCanopyM2 > 0f && !string.IsNullOrEmpty(costs.treeCanopySource) &&
                  costs.items.All(i => i.year >= 2000 && i.low > 0f && i.low <= i.central && i.central <= i.high &&
                                       !string.IsNullOrEmpty(i.source) && i.url != null && i.url.StartsWith("http")),
                  string.Join("; ", costs.items?.Select(i => $"{i.measure} {i.low}/{i.central}/{i.high}") ?? new string[0]));

            panel.SetOpen(true);
            model.ApplyTargetedPlan();
            yield return null;
            var a = PlanSummary.Of(model, "A");
            float roof = Enumerable.Range(0, d.Data.BlockCount).Where(model.IsValid)
                .Sum(b => model.Share(Intervention.CoolRoof, b) * d.Data.blocks.roofFrac[b]) * d.Data.blockSize * d.Data.blockSize;
            var rc = costs.For(Intervention.CoolRoof);
            Check("costs: the targeted plan's roof area, tree count and cost follow from the unit costs",
                  Mathf.Abs(a.AreaM2[0] - roof) < 1e-4f * roof && roof > 1000f &&
                  Mathf.Abs(a.Trees - a.AreaM2[1] / costs.treeCanopyM2) < 0.01f &&
                  Mathf.Abs(a.CostCentral[0] - roof * rc.central) < 1e-4f * roof * rc.central && a.TotalLow <= a.TotalCentral && a.TotalCentral <= a.TotalHigh &&
                  Text("PlanTreated").Contains("Capital cost"),
                  $"roof {a.AreaM2[0]:N0} vs {roof:N0} m², trees {a.Trees:N0}, {a.CostText}");

            Button(PlanDashboard.TabCompare).onClick.Invoke();
            Button(PlanDashboard.SaveA).onClick.Invoke();
            model.ResetAll();
            panel.SetBuildMeasure(Intervention.CoolRoof, false);
            panel.SetBuildMeasure(Intervention.PocketPark, false);
            panel.SetBuildMeasure(Intervention.CoolPavement, false);
            panel.SetBuildMeasure(Intervention.Trees, true);
            Find(PlanDashboard.BuildShare).GetComponent<Slider>().value = 100;
            panel.ApplyBuilderPlan();
            yield return null;
            Button(PlanDashboard.SaveB).onClick.Invoke();
            yield return null;
            var sa = panel.SavedA; var sb = panel.SavedB;
            var row = Find(PlanDashboard.CompareRowPrefix + 2).GetComponentsInChildren<TextMeshProUGUI>();
            Check("compare: plans A and B side by side (targeted −89% vs trees everywhere)",
                  sa != null && sb != null && Mathf.RoundToInt(sa.Pct) == 89 && sb.AreaM2[0] < 0.5f && sb.Trees > 0f &&
                  row.First(t => t.name == "A").text == $"−{sa.Pct:0}%" && row.First(t => t.name == "B").text == $"−{sb.Pct:0}%",
                  $"A {sa?.Pct:0.0}%, B {sb?.Pct:0.0}%");
            var measures = Find(PlanDashboard.CompareRowPrefix + 0).GetComponentsInChildren<TextMeshProUGUI>();
            var cell = typeof(PlanDashboard).GetMethod("MeasuresCell",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            string all = (string)cell?.Invoke(null, new object[] { new PlanSummary { HasPlan = true, AreaM2 = new[] { 1f, 1f, 1f, 1f, 0f, 0f } } });
            Check("compare: the measures cell names them, \"all four\" when every measure is used (fits the cell)",
                  measures.First(t => t.name == "A").text == "roofs·parks" && measures.First(t => t.name == "B").text == "trees" &&
                  all == "all four" && measures.All(t => !t.isTextOverflowing),
                  $"{measures.First(t => t.name == "A").text} | {measures.First(t => t.name == "B").text} | {all}");

            // TODAY: the measured district, locked; every plan is read against it.
            string TodayOf(int r) => Find(PlanDashboard.CompareRowPrefix + r).GetComponentsInChildren<TextMeshProUGUI>()
                                                                          .First(t => t.name == "Today").text;
            var rows = Enumerable.Range(0, 32).Select(r => Find(PlanDashboard.CompareRowPrefix + r)).TakeWhile(g => g != null).ToList();
            int expoRow = rows.FindIndex(g => g.GetComponentsInChildren<TextMeshProUGUI>().First(t => t.name == "Label").text == "Heat exposure");
            string todayExpo = TodayOf(expoRow);
            Check("compare: TODAY shows the measured district (heat exposure, no measures, nothing removed)",
                  expoRow >= 0 && todayExpo == $"{model.TotalExposure(false):N0}" && TodayOf(0) == "none" && TodayOf(2) == "–" &&
                  sa.ExposureBefore > sa.ExposureAfter, $"{todayExpo} vs {model.TotalExposure(false):N0}");
            Button(PlanDashboard.LoadA).onClick.Invoke();
            yield return null;
            panel.ShowCompare();
            yield return null;
            bool overflow = rows.SelectMany(g => g.GetComponentsInChildren<TextMeshProUGUI>()).Any(t => t.isTextOverflowing || t.isTextTruncated);
            Check("compare: TODAY stays fixed when a plan is loaded, and every cell fits",
                  TodayOf(expoRow) == todayExpo && !overflow,
                  string.Join(" | ", rows.SelectMany(g => g.GetComponentsInChildren<TextMeshProUGUI>()).Where(t => t.isTextOverflowing || t.isTextTruncated).Select(t => t.text)));
            model.Undo();
            yield return null;
            Button(PlanDashboard.LoadA).onClick.Invoke();
            yield return null;
            bool loaded = Mathf.Abs(model.TotalExposure() - sa.ExposureAfter) < 0.5f;
            Check("compare: Load A brings plan A back, Undo returns to plan B",
                  loaded && model.Undo() && Mathf.Abs(model.TotalExposure() - sb.ExposureAfter) < 0.5f,
                  $"{model.TotalExposure():N1} vs B {sb.ExposureAfter:N1}");

            string dir = System.IO.Path.Combine(Application.temporaryCachePath, "selftest_exports");
            if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            PlanDashboard.ExportDir = dir;
            Button(PlanDashboard.ExportCsv).onClick.Invoke();
            var summary = panel.LastExportSummaryCsv != null && System.IO.File.Exists(panel.LastExportSummaryCsv)
                ? System.IO.File.ReadAllLines(panel.LastExportSummaryCsv) : new string[0];
            var blocks = panel.LastExportBlocksCsv != null && System.IO.File.Exists(panel.LastExportBlocksCsv)
                ? System.IO.File.ReadAllLines(panel.LastExportBlocksCsv) : new string[0];
            Check("export: the summary CSV has the current plan, A and B with unit-cost sources; the block CSV one row per block",
                  summary.Length > 20 && summary[0].Contains("\"Current plan\",\"Plan A\",\"Plan B\"") &&
                  summary.Any(l => l.StartsWith("\"capital cost, central")) && summary.Any(l => l.StartsWith("\"CoolRoof\"")) &&
                  blocks.Length == d.Data.BlockCount + 1,
                  $"{summary.Length} summary lines, {blocks.Length} block lines");
            Button(PlanDashboard.ExportPage).onClick.Invoke();
            float waited = 0f;
            yield return null;
            while (panel.Exporting && waited < 10f) { waited += Time.unscaledDeltaTime; yield return null; }
            byte[] pdf = panel.LastExportPdf != null && System.IO.File.Exists(panel.LastExportPdf) ? System.IO.File.ReadAllBytes(panel.LastExportPdf) : new byte[0];
            string head = System.Text.Encoding.ASCII.GetString(pdf.Take(8).ToArray());
            string tail = System.Text.Encoding.ASCII.GetString(pdf.Skip(System.Math.Max(0, pdf.Length - 7)).ToArray());
            var png = new Texture2D(2, 2);
            bool pngOk = panel.LastExportPng != null && System.IO.File.Exists(panel.LastExportPng) &&
                         png.LoadImage(System.IO.File.ReadAllBytes(panel.LastExportPng)) && png.width == Screen.width && png.height == Screen.height;
            var hud = panel.GetComponentInParent<Canvas>().rootCanvas;
            Check("export: the one-page report is saved as PNG (screen size) and PDF; the HUD comes back",
                  !panel.Exporting && pngOk && head.StartsWith("%PDF-1.4") && tail.Contains("%%EOF") && pdf.Length > 20000 &&
                  hud.enabled && GameObject.Find("ReportPage") == null,
                  $"png {png.width}x{png.height}, pdf {pdf.Length} bytes, hud {hud.enabled}");
            Destroy(png);

            while (model.Undo()) { }
            model.ResetAll();
            panel.BuilderDefaults();
            Button(PlanDashboard.TabResults).onClick.Invoke();
            panel.SetOpen(false);
            yield return null;
        }

        // ---------- before/after swipe ----------

        IEnumerator Swipe(DistrictView d)
        {
            var swipe = FindFirstObjectByType<SwipeView>();
            var model = d.Model;
            var trees = d.GetComponent<TreeLayer>();
            var rings = FindFirstObjectByType<TreatmentOverlay>();
            var shimmer = Find("HeatShimmer").GetComponent<MeshRenderer>();
            int n = d.Data.BlockCount;
            float Global() => Shader.GetGlobalFloat("_CoolCairoSwipe");
            bool Active(string name) { var g = Find(name); return g != null && g.activeInHierarchy; }
            bool LeftRingsShown() { var g = GameObject.Find("TreatmentRingsLeft"); return g != null && g.activeInHierarchy; }
            d.SetMode(ViewMode.Heat);
            // Plans A (targeted roofs and parks) and B (trees everywhere) are saved by PlannerTools.
            model.ResetAll();
            yield return null;
            var today = Enumerable.Range(0, n).Select(d.GroundShown).ToArray();
            Button(PlanDashboard.LoadA).onClick.Invoke();
            yield return null;
            var groundA = Enumerable.Range(0, n).Select(d.GroundShown).ToArray();
            int treesA = trees.TreeCount, ringsA = rings.RingCount;
            Button(PlanDashboard.LoadB).onClick.Invoke();
            yield return null;
            bool shimmerBefore = shimmer.enabled;

            Button(SwipeView.ModeButtonPrefix + "Swipe").onClick.Invoke();
            yield return null;
            bool leftIsToday = Enumerable.Range(0, n).All(b => d.LeftGroundColor(b).Equals(today[b]));
            int split = Enumerable.Range(0, n).Count(b => !d.LeftGroundColor(b).Equals(d.GroundShown(b)));
            Check("swipe: SWIPE splits the view, today left of the divider (no trees, no rings), plan B right",
                  d.SwipeOn && swipe.Mode == SwipeMode.Curtain && Mathf.Abs(Global() - swipe.Divider) < 1e-4f &&
                  leftIsToday && split > 100 && trees.TreeCount > 0 && trees.LeftTreeCount == 0 &&
                  rings.LeftRingCount == 0 && !LeftRingsShown() && Active(SwipeView.KnobName) &&
                  swipe.LeftLabel.Contains("TODAY") && swipe.RightLabel.Contains("YOUR PLAN") && swipe.RightLabel.Contains("−"),
                  $"global {Global():0.00}, {split} blocks differ, trees {trees.TreeCount}/{trees.LeftTreeCount}, " +
                  $"labels \"{swipe.LeftLabel}\" | \"{swipe.RightLabel}\"");
            Check("swipe: the heat shimmer is off while the swipe is on (it follows only the plan on screen)",
                  shimmerBefore && !shimmer.enabled);

            Button(SwipeView.LeftButtonPrefix + "PlanA").onClick.Invoke();
            yield return null;
            bool leftIsA = Enumerable.Range(0, n).All(b => d.LeftGroundColor(b).Equals(groundA[b]));
            Check("swipe: LEFT SIDE plan A shows plan A's colours, trees and rings left of the divider",
                  swipe.LeftSlot == 1 && leftIsA && trees.LeftTreeCount == treesA && rings.LeftRingCount == ringsA &&
                  (ringsA == 0 || LeftRingsShown()) && swipe.LeftLabel.Contains("PLAN A") &&
                  Find(SwipeView.LeftButtonPrefix + "PlanB").GetComponent<Button>().interactable,
                  $"trees {trees.LeftTreeCount} vs {treesA}, rings {rings.LeftRingCount} vs {ringsA}, \"{swipe.LeftLabel}\"");

            swipe.SetDivider(0.3f);
            yield return null;
            var knob = Find(SwipeView.KnobName).GetComponent<RectTransform>();
            Check("swipe: moving the divider moves the split, the knob and both labels with it",
                  Mathf.Abs(Global() - 0.3f) < 1e-4f && Mathf.Abs(knob.anchorMin.x - 0.3f) < 1e-4f &&
                  Mathf.Abs(swipe.LeftPill.anchorMin.x - 0.3f) < 1e-4f && Mathf.Abs(swipe.RightPill.anchorMin.x - 0.3f) < 1e-4f,
                  $"global {Global():0.00}, knob {knob.anchorMin.x:0.00}");

            Button(SwipeView.ModeButtonPrefix + "Flip").onClick.Invoke();
            yield return null;
            bool flipLeft = swipe.ShowingLeft && Global() > 1f && swipe.LeftPill.gameObject.activeSelf && !swipe.RightPill.gameObject.activeSelf;
            Button(SwipeView.ModeButtonPrefix + "Flip").onClick.Invoke();   // FLIP again = T
            yield return null;
            Check("swipe: FLIP shows the left side whole, FLIP again (or T) the plan on screen",
                  flipLeft && !swipe.ShowingLeft && Global() == 0f && swipe.RightPill.gameObject.activeSelf &&
                  !swipe.LeftPill.gameObject.activeSelf && swipe.RightLabel.Contains("T flips") && !Active(SwipeView.KnobName));

            Button(SwipeView.ModeButtonPrefix + "2Up").onClick.Invoke();
            yield return null;
            var cam = Camera.main;
            var left = swipe.LeftCamera;
            bool twoUp = left != null && left.gameObject.activeInHierarchy && left.rect == new Rect(0, 0, 0.5f, 1) &&
                         cam.rect == new Rect(0.5f, 0, 0.5f, 1) && left.transform.position == cam.transform.position &&
                         left.transform.rotation == cam.transform.rotation && Active("SwipeTwoUpBlocker") &&
                         Mathf.Abs(swipe.LeftPill.anchorMin.x - 0.5f) < 1e-4f && Mathf.Abs(swipe.RightPill.anchorMin.x - 0.5f) < 1e-4f;
            Check("swipe: 2-UP gives each side half the screen, the two cameras move together, no painting on the left half",
                  twoUp, $"left {left?.rect}, main {cam.rect}");

            Button(SwipeView.ModeButtonPrefix + "Off").onClick.Invoke();
            yield return null;
            yield return null;
            Check("swipe: OFF puts everything back (one camera, full screen, no divider, shimmer on, no left rings)",
                  !d.SwipeOn && Global() == 0f && cam.rect == new Rect(0, 0, 1, 1) && !left.gameObject.activeInHierarchy &&
                  !Active(SwipeView.KnobName) && !Active(SwipeView.LeftRow) && shimmer.enabled && !LeftRingsShown(),
                  $"main {cam.rect}, global {Global()}");

            while (model.Undo()) { }
            model.ResetAll();
            yield return null;
        }

        // ---------- 4c. ASK (offline assistant) ----------

        IEnumerator Assistant(DistrictView d, DistrictUI ui)
        {
            var ask = FindFirstObjectByType<AssistantPanel>();
            var dash = FindFirstObjectByType<PlanDashboard>();
            var model = d.Model;
            var legend = Find(HudStyle.Legend);
            model.ResetAll();
            ui.Unpin();
            yield return null;

            var routes = new (string q, string topic)[]
            {
                ("Tell me about this district", "overview"), ("Where should we act first?", "riskiest"),
                ("Which measure works best?", "best"), ("How accurate is this?", "accuracy"),
                ("how many people live here", "residents"), ("What does my plan do?", "plan"),
                ("How much would it cost?", "cost"), ("tell me about street trees", "measure_trees"),
                ("Tell me about cool roofs", "measure_roof"), ("Surface vs air temperature?", "surface_air"),
                ("Which blocks are hottest?", "hottest"), ("Where does the data come from?", "sources"),
                ("Compare plan A and B", "compare"), ("How do I use before/after?", "howto_swipe"),
                ("how do I export a pdf", "howto_export"), ("can I analyse another city", "howto_analyze"),
                ("What is heat exposure?", "exposure"), ("are you an AI?", "whoami"), ("hello", "greet"),
                ("About this district", "overview"), ("Where to act first?", "riskiest"), ("Which measure is best?", "best"),
                ("Which data is used?", "sources"), ("What are surfaces made of?", "materials"), ("What is EnMAP?", "enmap"),
                ("What can I ask?", "help"), ("How do I paint measures?", "howto_paint"), ("How do I undo?", "howto_undo"),
                ("purple elephants dancing", "fallback"),
            };
            var wrong = routes.Where(r => AssistantBrain.TopicOf(r.q) != r.topic)
                              .Select(r => $"{r.q} -> {AssistantBrain.TopicOf(r.q)}").ToList();
            Check("ask: questions reach the right topic", wrong.Count == 0, string.Join("; ", wrong));

            Button(AssistantPanel.ToggleName).onClick.Invoke();
            yield return null;
            Check("ask: ASK opens the chat beside the dock (colour key stays) with a greeting and suggestions",
                  ask.Open && !dash.Open && legend.activeInHierarchy && ask.Messages == 1 && ask.ChipTexts.Count() == 4,
                  $"open {ask.Open}, plan {dash.Open}, legend {legend.activeInHierarchy}, messages {ask.Messages}");
            dash.SetOpen(true);
            yield return null;
            bool planWins = !ask.Open && dash.Open;
            Button(AssistantPanel.ToggleName).onClick.Invoke();
            yield return null;
            Check("ask: ASK and PLAN RESULTS take turns in the same place", planWins && ask.Open && !dash.Open,
                  $"plan opened: ask {!planWins}; ask reopened: plan {dash.Open}");

            float res = model.TotalResidents();
            ask.Ask("how many people live here");
            Check("ask: residents answer uses the district's figure", ask.LastAnswer.Text.Contains($"{res:N0}") && ask.Messages == 3,
                  ask.LastAnswer.Text);

            float before = model.TotalExposure(false);
            var mask = new bool[4];
            foreach (var k in model.TargetedMeasures) mask[(int)k] = true;
            var p = model.Preview(mask, RankBy.HeatRisk, 1f / 3f, 1f);
            ask.Ask("What does my plan do?");
            Check("ask: with no plan it offers the targeted plan's live result",
                  ask.LastAnswer.Text.Contains("no plan yet") && ask.LastAnswer.Text.Contains($"{100f * (before - p.exposure) / before:0}%"),
                  ask.LastAnswer.Text);
            model.ApplyTargetedPlan();
            yield return null;
            var s = PlanSummary.Of(model, "x");
            ask.Ask("What does my plan do?");
            Check("ask: the plan answer follows the plan on the map",
                  ask.LastAnswer.Text.Contains(s.PctText) && ask.LastAnswer.Text.Contains($"{s.TreatedBlocks} blocks"),
                  ask.LastAnswer.Text);

            int risky = model.RiskiestBlocks(1)[0];
            ask.Ask("Where should we act first?");
            bool chip = ask.ChipTexts.Contains(AssistantPanel.ShowBlockChip);
            ask.ShowBlock(ask.LastAnswer.Block);
            Check("ask: riskiest answer names the riskiest block and can pin it",
                  ask.LastAnswer.Block == risky && chip && ui.PinnedBlock == risky, $"answer {ask.LastAnswer.Block}, riskiest {risky}, pinned {ui.PinnedBlock}");
            ui.Unpin();

            int b = Enumerable.Range(0, d.Data.BlockCount).First(i => model.IsValid(i) && model.Residents(i) > 1f);
            ask.Ask($"tell me about block R{b / d.Data.cols} C{b % d.Data.cols}");
            Check("ask: a block named as R/C gets that block's card",
                  ask.LastAnswer.Topic == "block" && ask.LastAnswer.Block == b && ask.LastAnswer.Text.Contains($"{model.BaselineLst(b):0.0} °C"),
                  ask.LastAnswer.Text);

            ask.Ask("How accurate is this?");
            Check("ask: accuracy answer quotes the model's R²",
                  ask.LastAnswer.Text.Contains($"R² {d.Data.model.r2SpatialCv:0.00}"), ask.LastAnswer.Text);

            var input = Find(AssistantPanel.InputName);
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(input);
            bool typing = DistrictUI.Typing;
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
            Check("ask: key shortcuts stand down while typing in the box", typing && !DistrictUI.Typing);

            ask.SetOpen(false);
            yield return null;
            Check("ask: closing brings the colour key back", !ask.Open && legend.activeInHierarchy);
            while (model.Undo()) { }
            model.ResetAll();
            yield return null;
        }

        static bool InvokeAndReturn(System.Action action, System.Func<bool> result)
        {
            action();
            return result();
        }

        // ---------- 5. live HUD ----------

        IEnumerator LiveHud(DistrictView d, DistrictUI ui, InterventionBrush brush)
        {
            // Smooth view changes: the map is mid-way between the two views, then lands on the new one.
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
            int block = Enumerable.Range(0, d.Data.BlockCount).First(d.Model.IsValid);
            Color Pixel() => Ground(d).GetPixel(block % d.Data.cols, block / d.Data.cols);
            var heat = Pixel();
            d.SetMode(ViewMode.Materials);
            Check("fade: switching view starts a cross-fade", d.Fading);
            float started = Time.time;
            yield return new WaitForSeconds(FadeHalf);   // half-way; the fade eases in and out
            var middle = Pixel();
            yield return Settle(d);
            float took = Time.time - started;
            var materials = Pixel();
            Check("fade: mid-fade colour lies between the two views, then lands on the new one",
                  !Near(middle, heat) && !Near(middle, materials) && Near(materials, MaterialsColor(d, block)),
                  $"{Show(heat)} → {Show(middle)} → {Show(materials)}");
            Check("fade: finishes in about 0.4 s", took > 0.3f && took < 0.8f, $"{took:0.00} s");

            // Painting: the result cards glow and count, a "−x °C" label rises, the blocks flash.
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
            d.Model.ResetAll();
            yield return new WaitForSeconds(1.5f);   // let the readouts finish their arrival count-up
            Check("readouts: before a plan the exposure card says so", ExposureSub().Contains("no plan yet"),
                  ExposureSub());
            var feedback = FindFirstObjectByType<PaintFeedback>();
            int labelsBefore = feedback.LabelsSpawned;
            int hot = HottestBlock(d);
            brush.Radius = 1;
            brush.Tool = Intervention.CoolRoof;
            typeof(InterventionBrush).GetMethod("PaintAround", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(brush, new object[] { hot, 1f });
            yield return null;
            var glow = Find(HudStyle.KpiExposure).transform.Find(HudStyle.KpiFlash).GetComponent<Image>();
            Check("readouts: the exposure card glows green after cooling", glow.color.a > 0.05f && glow.color.g > glow.color.r,
                  Show(glow.color) + $" a={glow.color.a:0.00}");
            float target = d.Model.TotalExposure();
            Check("readouts: the number counts towards the new value instead of jumping",
                  Mathf.Abs(ui.ShownKpis.exposure - target) > 0.5f, $"shown {ui.ShownKpis.exposure:N1}, target {target:N1}");
            Check("paint: a floating temperature label appears", feedback.LabelsSpawned > labelsBefore,
                  $"{feedback.LabelsSpawned - labelsBefore} new");
            var label = Resources.FindObjectsOfTypeAll<TextMeshProUGUI>()
                .FirstOrDefault(t => t.name.StartsWith(HudStyle.FloatLabel) && t.gameObject.activeInHierarchy);
            float expected = d.Model.Lst(hot) - d.Model.BaselineLst(hot);
            Check("paint: the label shows the block's cooling", label != null && label.text == "−" + (-expected).ToString("0.0") + " °C",
                  $"{label?.text} vs {expected:0.00}");
            var flash = Find("PaintFlash").GetComponent<MeshFilter>().sharedMesh;
            Check("paint: the painted blocks flash (one quad per footprint block)",
                  flash.vertexCount == 4 * brush.Footprint(hot).Count(d.Model.IsValid), $"{flash.vertexCount} vertices");
            var rings = FindFirstObjectByType<TreatmentOverlay>();
            int treated = brush.Footprint(hot).Count(d.Model.IsValid);
            Check("rings: every painted block keeps a cool-roof ring", rings != null && rings.RingCount == treated,
                  $"{rings?.RingCount} rings, {treated} painted blocks");
            var keys = Find(HudStyle.TreatmentKeys);
            Check("rings: the legend shows the ring key once something is painted", keys != null && keys.activeInHierarchy);
            var coolRoof = d.MaterialLegend().First(e => e.label.StartsWith("Cool roof")).color;
            var pale = d.MaterialLegend().First(e => e.label.StartsWith("Pale")).color;
            Check("materials: coated roofs stand out from pale roofs (distinct cyan)",
                  coolRoof.b - coolRoof.r > 0.25f && Mathf.Abs(coolRoof.b - pale.b) > 0.2f, Show(coolRoof) + " vs " + Show(pale));
            yield return new WaitForSeconds(1.5f);
            Check("readouts: the number settles on the model's value", Mathf.Abs(ui.ShownKpis.exposure - target) < 0.5f,
                  $"shown {ui.ShownKpis.exposure:N1}, target {target:N1}");
            Check("paint: the flash fades out after the stroke", flash.vertexCount == 0, $"{flash.vertexCount} vertices");

            // Undo: back to the plan before the last stroke, and Reset all can be undone too.
            float painted = d.Model.TotalExposure();
            d.Model.SaveUndo();
            d.Model.Apply(Intervention.PocketPark, hot, 1f);
            Button(HudStyle.UndoButton).onClick.Invoke();
            Check("undo: the Undo button takes back the last stroke", Mathf.Abs(d.Model.TotalExposure() - painted) < 0.01f &&
                  d.Model.Share(Intervention.PocketPark, hot) == 0f, $"{d.Model.TotalExposure():N1} vs {painted:N1}");
            Button(HudStyle.ResetButton).onClick.Invoke();
            d.Model.Undo();
            Check("undo: Reset all can be undone", Mathf.Abs(d.Model.TotalExposure() - painted) < 0.01f, $"{d.Model.TotalExposure():N1}");
            while (d.Model.Undo()) { }   // earlier tests left steps behind
            Check("undo: with nothing left to undo, Undo does nothing", !d.Model.CanUndo && !d.Model.Undo());
            yield return null;
            Check("undo: the button is greyed out with nothing to undo", !Button(HudStyle.UndoButton).interactable);

            // The selected tool's small label is full-strength dark text on the orange fill.
            brush.Tool = Intervention.Trees;
            yield return null;
            var toolLabel = Button(HudStyle.ToolButtonPrefix + Intervention.Trees).GetComponentInChildren<TextMeshProUGUI>().text;
            Check("tools: the selected tool's sub-label is not dimmed", toolLabel.Contains("<alpha=#FF>") && !toolLabel.Contains("<alpha=#B0>"), toolLabel);
            brush.Tool = Intervention.CoolRoof;
            yield return null;
            Check("tools: the hint says how to paint", Text(HudStyle.ToolHint).Contains("Drag over blocks to paint"));
            Check("controls: the menu lists the mouse and key controls",
                  Text(HudStyle.Controls).Contains("RIGHT-DRAG") && Text(HudStyle.Controls).Contains("CTRL+Z"));
            Check("brush: the label counts blocks (radius 1 = 5 blocks)", Text(HudStyle.BrushValue) == "5 blocks", Text(HudStyle.BrushValue));
            d.Model.ResetAll();

            // Heat shimmer: over the hottest tenth of blocks, only in the heat views.
            var shimmer = FindFirstObjectByType<HeatShimmer>();
            yield return null;
            int valid = Enumerable.Range(0, d.Data.BlockCount).Count(d.Model.IsValid);
            int expectedHot = Enumerable.Range(0, d.Data.BlockCount).Count(b => d.Model.IsValid(b) && d.Model.Lst(b) >= shimmer.Threshold);
            Check("shimmer: over the hottest ~10% of blocks", shimmer.HotBlocks == expectedHot &&
                  shimmer.HotBlocks > 0.05f * valid && shimmer.HotBlocks < 0.15f * valid, $"{shimmer.HotBlocks} of {valid}");
            var sheets = Find("HeatShimmer").GetComponent<MeshRenderer>();
            d.SetMode(ViewMode.Materials);
            yield return null;
            Check("shimmer: hidden in the Materials view", !sheets.enabled);
            d.SetMode(ViewMode.Heat);
            yield return null;
            Check("shimmer: shown in the Surface heat view", sheets.enabled);

            // Downlink ticker: real scene sets and the required credits, scrolling.
            string ticker = Text(HudStyle.Footer);
            Check("ticker: lists the Landsat 9 scenes and the Copernicus credit",
                  ticker.Contains("LANDSAT 9 · 32 SCENES") && ticker.Contains("Contains modified Copernicus Sentinel data"),
                  ticker.Substring(0, Mathf.Min(120, ticker.Length)));
            var tickerRt = Find(HudStyle.Footer).GetComponent<RectTransform>();
            float x0 = tickerRt.anchoredPosition.x;
            yield return new WaitForSeconds(0.3f);
            Check("ticker: scrolls", !Mathf.Approximately(x0, tickerRt.anchoredPosition.x), $"{x0:0} → {tickerRt.anchoredPosition.x:0}");

            // EXIT and GLOBE ask in a popup; the mouse drags the map.
            yield return ConfirmAndDrag(d);

            // Legend title fits now (it used to be cut off), model notes fold out.
            var title = Find(HudStyle.LegendTitle).GetComponent<TextMeshProUGUI>();
            title.ForceMeshUpdate();
            Check("legend: title is not cut off", !title.isTextTruncated && title.text.Contains("typical block"), title.text);

            // Every panel folds to its title and back; H hides the whole HUD.
            var folds = FindFirstObjectByType<PanelFolds>();
            var kpiValue = Find(HudStyle.KpiDelta).transform.Find(HudStyle.KpiValue).gameObject;
            var watched = new (string fold, Func<bool> shown)[]
            {
                (PanelFolds.ViewFold, () => Find("ViewBody").activeSelf),
                (PanelFolds.ResultsFold, () => kpiValue.activeSelf),
                (PanelFolds.ToolsFold, () => Find("ToolBody").activeSelf),
                (PanelFolds.LegendFold, () => Find("LegendBody").activeSelf),
                (PanelFolds.TickerFold, () => Find(HudStyle.Footer).activeInHierarchy),
            };
            foreach (var (fold, shown) in watched)
            {
                bool before = shown();
                Button(fold).onClick.Invoke();
                bool hidden = !shown() && folds.IsFolded(fold) && Button(fold).GetComponentInChildren<TextMeshProUGUI>().text == "[+]";
                Button(fold).onClick.Invoke();
                Check($"fold: {fold} hides its panel and brings it back", before && hidden && shown() && !folds.IsFolded(fold));
            }
            var hud = folds.GetComponent<CanvasGroup>();
            folds.SetHudHidden(true);
            bool gone = hud.alpha == 0f && !hud.blocksRaycasts;
            folds.SetHudHidden(false);
            Check("H: hides every panel and brings them back", gone && hud.alpha == 1f && hud.blocksRaycasts);

            // Block card: vs the typical block, and the rank among this district's blocks.
            var byLst = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderBy(d.Model.BaselineLst).ToList();
            string hotCard = ui.CompareText(byLst[byLst.Count - 1]), coolCard = ui.CompareText(byLst[0]);
            string refText = $"typical block {d.Data.model.heatReferenceC:0.0} °C";
            Check("block card: the hottest block reads above the typical block, hotter than 99 %",
                  hotCard.Contains(refText) && hotCard.Contains(">+") && hotCard.Contains("hotter than 99 %"), hotCard);
            Check("block card: the coolest block reads cooler than 99 %", coolCard.Contains("cooler than 99 %"), coolCard);

            // (i) on the colour key: source, dates, resolution and known error of the shown layer.
            var info = FindFirstObjectByType<LayerInfo>();
            var modeBefore = d.Mode;
            Button(LayerInfo.ButtonName).onClick.Invoke();
            bool allViews = info.Open;
            string detail = "";
            foreach (ViewMode m in Enum.GetValues(typeof(ViewMode)))
            {
                if (m == ViewMode.Confidence && !d.Data.HasQuality) continue;
                d.SetMode(m);
                yield return null;
                string body = info.BodyText;
                bool ok = body.Contains("Source") && body.Contains("Dates") && body.Contains("Resolution") && body.Contains("Known error");
                if (m == ViewMode.Heat) ok &= body.Contains("Landsat") && body.Contains("0.61 °C");
                if (m == ViewMode.Materials) ok &= body.Contains(d.Model.UsesEnmap ? "EnMAP" : "Sentinel-2");
                if (!ok) detail += $"{m}: {body}\n";
                allViews &= ok;
            }
            Check("layer (i): the card shows source, dates, resolution and known error for every view", allViews, detail);
            var dash = FindFirstObjectByType<PlanDashboard>();
            dash.SetOpen(true);
            yield return null;
            bool closedWithKey = !info.Open;
            dash.SetOpen(false);
            d.SetMode(modeBefore);
            yield return null;
            Check("layer (i): the card closes when the plan panel hides the colour key", closedWithKey);
            string strip = LayerInfo.Strip(d.Data, d.Model.UsesEnmap);
            Check("layer (i): the PDF strip has one line per map layer with its known error",
                  strip.Split('\n').Length == 4 && strip.Contains("0.61 °C") && strip.Contains("Heat risk"), strip);

            // Popup slides in.
            Button(HudStyle.FiguresButton).onClick.Invoke();
            yield return null;
            var card = Find(HudStyle.FigureCard).GetComponent<RectTransform>();
            float y0 = card.anchoredPosition.y;
            yield return new WaitForSeconds(0.45f);
            Check("popup: slides up into place", y0 < -1f && Mathf.Abs(card.anchoredPosition.y) < 0.5f,
                  $"{y0:0.0} → {card.anchoredPosition.y:0.0}");
            Button(HudStyle.FigureClose).onClick.Invoke();

            // Living scene: the sun moves; left alone, the camera drifts.
            var sun = FindFirstObjectByType<SunCycle>().transform;
            var r0 = sun.rotation;
            yield return new WaitForSeconds(0.5f);
            Check("sun: moves across the sky", Quaternion.Angle(r0, sun.rotation) > 0.05f, $"{Quaternion.Angle(r0, sun.rotation):0.000}°");
            var cam = FindFirstObjectByType<OrbitCamera>();
            float waited = 0f;
            while (!cam.Drifting && waited < 12f) { waited += Time.deltaTime; yield return null; }
            Check("camera: drifts by itself when nobody touches it", cam.Drifting, $"waited {waited:0.0} s");
        }

        // ---------- 7. cities ----------

        // Every live city's district file is in the build and is a usable district.
        void CityFiles()
        {
            var bad = new List<string>();
            foreach (var city in CityCatalog.All.Where(c => c.Live && c.Key != "cairo" && c.Dir == null))
            {
                var text = Resources.Load<TextAsset>("Districts/" + city.Key);
                if (text == null) { bad.Add(city.Name + " missing"); continue; }
                var d = DistrictData.FromJson(text.text);
                int valid = d.blocks.valid.Count(v => v == 1);
                int maps = DistrictUI.CityFigures(city, d).Length;
                // New Cairo (hidden): OpenStreetMap maps few buildings there.
                if (d.CityName != city.Name || d.name != city.District || valid < 100 || (d.buildings.count < 100 && !city.Hidden) ||
                    d.model.r2SpatialCv <= 0f || d.sources == null || d.sources.Length == 0 || !d.HasHeightSources || !d.HasQuality ||
                    maps != 5 + (d.HasGrowth ? 1 : 0) + (d.hyperspectral != null && d.hyperspectral.available == 1 ? 1 : 0) + (d.HasEnmap ? 2 : 0))
                    bad.Add($"{city.Name} ({d.CityName}/{d.name}, {valid} blocks, {d.buildings.count} buildings, " +
                            $"R² {d.model.r2SpatialCv:0.00}, {maps} analysis maps)");
            }
            Check("cities: every live city's district file and analysis maps load (blocks, buildings, model, sources, heights, confidence, maps)",
                  bad.Count == 0, string.Join("; ", bad));
        }

        // Globe search (v1.4): coordinates and our own city names work offline; a point in a live
        // district opens it, anywhere else says "not analysed yet" and names the nearest district.
        // ---------- ANALYZE a place without a district ----------

        IEnumerator Analyze(IntroController intro)
        {
            var bbox = CityAnalysis.Bbox(30f, 31f, 1.1f);
            float kmNS = (bbox[3] - bbox[1]) * 111.32f, kmEW = (bbox[2] - bbox[0]) * 111.32f * Mathf.Cos(30f * Mathf.Deg2Rad);
            Check("analyze: names, country codes and the 2.2 km district box (as analyze_city.py)",
                  CityAnalysis.Slug(CityAnalysis.ShortName("Jeddah, Saudi Arabia")) == "jeddah" &&
                  CityAnalysis.Slug("Bab El Oued") == "bab_el_oued" && CityAnalysis.Slug("Sétif") == "setif" &&
                  CityAnalysis.ToIso3("sa") == "SAU" && CityAnalysis.ToIso3("EG") == "EGY" && CityAnalysis.ToIso3("ma") == "MAR" &&
                  Mathf.Abs(kmNS - 2.2f) < 0.01f && Mathf.Abs(kmEW - 2.2f) < 0.01f,
                  $"{CityAnalysis.ToIso3("sa")} {kmNS:0.000}×{kmEW:0.000} km");
            // Inside the repository (developer builds) or from the bundled analysis (a release unzipped
            // anywhere, v1.11): either way RUN ANALYSIS has a pipeline to start.
            Check("analyze: RUN ANALYSIS can start the pipeline (the repository's, or the one bundled with the build)",
                  CityAnalysis.CanRun && (CityAnalysis.RepoRoot != null
                      ? System.IO.File.Exists(System.IO.Path.Combine(CityAnalysis.RepoRoot, "analysis", "analyze_city.py"))
                      : CityAnalysis.UsesBundle),
                  CityAnalysis.RepoRoot ?? ("bundle: " + (CityAnalysis.BundleRoot ?? "none")));
            Check("v1.11 analyse any city: the build carries its own analysis (Analysis/python + analyze_city.py), for PCs without the repository",
                  CityAnalysis.BundleRoot != null, CityAnalysis.BundleRoot ?? "no Analysis folder next to the exe");
            var tanagerIndex = CityAnalysis.TanagerOpen;
            var riyadh = CityAnalysis.TanagerOpenAt(24.6f, 46.8f);
            var cairo = CityAnalysis.TanagerOpenAt(30.06f, 31.33f);
            Check("v1.11 analyse any city: Planet's free Tanager scenes are indexed in the build and found by place (Riyadh yes, east Cairo none)",
                  tanagerIndex != null && tanagerIndex.scenes.Length >= 200 &&
                  tanagerIndex.scenes.All(t => t.lon.Length >= 4 && t.lon.Length == t.lat.Length) &&
                  riyadh.Count >= 1 && riyadh[0].collection == "urban" && cairo.Count == 0,
                  $"{tanagerIndex?.scenes.Length ?? 0} scenes; Riyadh {riyadh.Count} ({(riyadh.Count > 0 ? riyadh[0].datetime : "-")}), Cairo {cairo.Count}");

            // A pipeline run, faked through its status file: running -> done -> a live city.
            CityAnalysis.ResetForTest();
            int citiesBefore = CityCatalog.All.Length;
            intro.Search("10.5, 10.5");
            yield return null;
            var place = intro.LastSearch;
            var job = CityAnalysis.For(place);
            job.Key = "selftest_place";
            string dir = job.Dir;
            if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            System.IO.Directory.CreateDirectory(dir);
            int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "status.json"),
                "{\"state\":\"running\",\"step\":1,\"steps\":4,\"stage\":\"Downloading Landsat\",\"detail\":\"[12s] fetching\",\"elapsedSeconds\":125,\"pid\":" + pid + "}");
            job.State = CityAnalysis.Phase.Running;
            CityAnalysis.Jobs.Add(job);
            intro.Search("10.5, 10.5");   // the card now follows the job
            yield return new WaitForSeconds(1.2f);
            bool following = intro.Job == job && job.State == CityAnalysis.Phase.Running && job.Stage == "Downloading Landsat" &&
                             job.ElapsedSeconds == 125 && !place.Analysed;
            // Casablanca's district as a v1.11 analysis would write it: heat model v3 on Sentinel-2.
            const string v3Fields = "\"model\":{\"heatModel\":\"v3-sentinel2\",\"treesDeltaC\":-3.5,\"treesDeltaCWeak\":-1.25," +
                                    "\"treesDeltaCStrong\":-6.5,\"pocketParkDeltaCWeak\":-0.75,\"pocketParkDeltaCStrong\":-4.5,";
            string v3Json = Resources.Load<TextAsset>("Districts/casablanca").text.Replace("\"model\":{", v3Fields);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "district.json"), v3Json);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "city.json"),
                "{\"key\":\"selftest_place\",\"name\":\"Selftestville\",\"district\":\"Selftestville\",\"lat\":10.5,\"lon\":10.5}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "status.json"),
                "{\"state\":\"done\",\"step\":4,\"steps\":4,\"elapsedSeconds\":900,\"pid\":" + pid + "}");
            yield return new WaitForSeconds(1.2f);
            var city = job.Result;
            var again = GlobeSearch.Offline("Selftestville");
            int markers = intro.transform.Cast<Transform>().Count(t => t.name == "Selftestville");
            Check("analyze: a running analysis shows its stage; when it is done the place is a live city with a marker",
                  following && job.State == CityAnalysis.Phase.Done && city != null && city.Live && city.Dir == dir &&
                  CityCatalog.All.Length == citiesBefore + 1 && intro.LastSearch.Analysed && markers == 1 &&
                  again != null && again.Analysed && CityCatalog.Data(city, null)?.blocks != null,
                  $"following {following}, state {job.State}, cities {citiesBefore} -> {CityCatalog.All.Length}, markers {markers}");

            var v3Data = DistrictData.FromJson(v3Json);
            var v3Plan = new InterventionModel(v3Data);
            float trees = v3Plan.TreesDelta, treesWeak = v3Plan.AtEnd(EffectEnd.Weak, () => v3Plan.TreesDelta),
                  treesStrong = v3Plan.AtEnd(EffectEnd.Strong, () => v3Plan.TreesDelta);
            Check("v1.11 analyse any city: heat model v3 on Sentinel-2 drives the tree effect (with its range) and the done card shows its score",
                  v3Data.model.IsV3 && !v3Plan.UsesEnmap && Mathf.Approximately(trees, -3.5f) && Mathf.Approximately(treesWeak, -1.25f) &&
                  Mathf.Approximately(treesStrong, -6.5f) && job.HeatModel == "v3-sentinel2" &&
                  Mathf.Abs(job.ModelR2 - v3Data.model.r2SpatialCv) < 1e-4f && job.ModelLine.Contains("Heat model v3") &&
                  v3Data.TrustReason.Contains("heat model v3"),
                  $"trees {treesWeak} / {trees} / {treesStrong}; card \"{job.ModelLine}\"");

            // A run whose process is gone (closed, PC restarted) is reported, not followed for ever.
            var lost = new CityAnalysis { Key = "selftest_lost", Name = "Lost", Lat = -10f, Lon = -10f, State = CityAnalysis.Phase.Running };
            System.IO.Directory.CreateDirectory(lost.Dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(lost.Dir, "status.json"),
                "{\"state\":\"running\",\"step\":1,\"steps\":4,\"pid\":999999}");
            lost.Poll();
            Check("analyze: an analysis whose process is gone says it stopped", lost.State == CityAnalysis.Phase.Failed, lost.Detail);

            CityCatalog.RemoveUser(city);
            intro.RebuildMarkers();
            System.IO.Directory.Delete(dir, true);
            System.IO.Directory.Delete(lost.Dir, true);
            CityAnalysis.ResetForTest();
            intro.Search("Cairo");
            yield return null;
        }

        IEnumerator Search(IntroController intro)
        {
            bool P(string q, float lat, float lon) =>
                GlobeSearch.TryParseCoordinates(q, out float a, out float o) && Mathf.Abs(a - lat) < 1e-4f && Mathf.Abs(o - lon) < 1e-4f;
            Check("search: coordinates parse (decimal, N/S/E/W, degree signs) and bad input is refused",
                  P("30.06, 31.34", 30.06f, 31.34f) && P("30.06 31.34", 30.06f, 31.34f) && P("33.58° N, 7.56° W", 33.58f, -7.56f) &&
                  P("-33.9,18.4", -33.9f, 18.4f) && P("21.54N 39.17E", 21.54f, 39.17f) &&
                  !GlobeSearch.TryParseCoordinates("95, 10", out _, out _) && !GlobeSearch.TryParseCoordinates("Jeddah", out _, out _));

            IEnumerator Go(string q)
            {
                intro.Search(q);
                yield return null;
                float t = 0f;
                while ((intro.Searching || !intro.ReadyForInput) && t < 10f) { t += Time.deltaTime; yield return null; }
            }
            yield return Go("Nasr City");
            var r = intro.LastSearch;
            Check("search: \"Nasr City\" finds the Cairo district, ready to open",
                  r != null && r.Analysed && r.City.Key == "cairo" && r.CityIndex == 0, r?.Status);
            yield return Go("24.656, 46.73");
            r = intro.LastSearch;
            Check("search: a point inside Al Malaz opens Riyadh", r != null && r.Analysed && r.City.Key == "riyadh", r?.Status);
            yield return Go("40.71, -74.01");
            r = intro.LastSearch;
            Check("search: New York's coordinates say not analysed yet, nearest district Casablanca",
                  r != null && !r.Analysed && r.City == null && r.Nearest.Key == "casablanca" && r.NearestKm > 5000f &&
                  r.Status.StartsWith("Not analysed yet"), r?.Status);
            yield return Go("doha");
            r = intro.LastSearch;
            Check("search: Doha is on the list of next cities, not analysed",
                  r != null && !r.Analysed && r.City?.Key == "doha" && r.Status.Contains("list of next cities"), r?.Status);
            Check("search: the globe turned to the last place found",
                  GlobeSearch.DistanceKm(FindFirstObjectByType<GlobeCamera>().Lat, FindFirstObjectByType<GlobeCamera>().Lon, r.Lat, r.Lon) < 1f);

            // The city list and the search fold to their titles and back; H hides the globe panels.
            bool list0 = intro.ListFolded, search0 = intro.SearchFolded;
            intro.ToggleFold(IntroController.ListFold);
            intro.ToggleFold(IntroController.SearchFold);
            bool folded = intro.ListFolded && intro.SearchFolded;
            intro.ToggleFold(IntroController.ListFold);
            intro.ToggleFold(IntroController.SearchFold);
            Check("globe: the city list and the search fold with [−]/[+] and come back",
                  !list0 && !search0 && folded && !intro.ListFolded && !intro.SearchFolded);
            intro.SetHudHidden(true);
            bool hidden = intro.HudHidden;
            intro.SetHudHidden(false);
            Check("globe: H hides the panels and brings them back", hidden && !intro.HudHidden);
        }

        // Frame time in the district with a plan applied and the plan panel open (heat shimmer, trees,
        // 3D blocks and HUD all live): the heaviest view of the demo. Logged; the check is generous
        // (20 fps) because the self-test may run beside other programs.
        IEnumerator FrameTime(DistrictView d)
        {
            var panel = FindFirstObjectByType<PlanDashboard>();
            var model = d.Model;
            model.ApplyTargetedPlan();
            panel.SetOpen(true);
            panel.ShowCompare();
            for (int i = 0; i < 30; i++) yield return null;   // settle
            var times = new List<float>();
            for (int i = 0; i < 180; i++)
            {
                yield return null;
                times.Add(Time.unscaledDeltaTime * 1000f);
            }
            times.Sort();
            float median = times[times.Count / 2], p95 = times[(int)(times.Count * 0.95f)];
            Debug.Log($"[SelfTest] frame time: median {median:0.0} ms, 95th percentile {p95:0.0} ms, " +
                      $"{Screen.width}x{Screen.height}, {SystemInfo.graphicsDeviceName}");
            Check("performance: district with a plan and the panel open: median frame under 50 ms",
                  median < 50f, $"median {median:0.0} ms, p95 {p95:0.0} ms");
            panel.SetOpen(false);
            yield return LargestBrush(d);
            while (model.Undo()) { }
            yield return null;
        }

        // Painting with the largest brush: one update per dab, and smooth with every measure.
        IEnumerator LargestBrush(DistrictView d)
        {
            var model = d.Model;
            var brush = FindFirstObjectByType<InterventionBrush>();
            int updates = 0, radius = brush.Radius;
            void Count() => updates++;
            model.ResetAll();
            brush.Radius = 5;
            int centre = d.Data.rows / 2 * d.Data.cols + d.Data.cols / 2;
            model.Changed += Count;
            brush.PaintAround(centre, 0.5f);
            model.Changed -= Count;
            int covered = brush.Footprint(centre).Count(b => model.Share(brush.Tool, b) > 0f);
            brush.Radius = radius;
            Check("brush: the largest dab updates the app once, not once per block", updates == 1 && covered > 50,
                  $"{updates} update(s) for {covered} blocks");
            var results = new List<BrushSpeed.Result>();
            yield return BrushSpeed.Run(d, results, frames: 30);
            BrushSpeed.Log(d.Mode.ToString(), results);
            var worst = results.OrderByDescending(r => r.Median).First();
            Check("brush: painting with the largest brush stays under 50 ms a frame, every measure and the eraser",
                  results.Count == 8 && worst.Median < 50f, $"slowest: {worst.Name}, median {worst.Median:0.0} ms, p95 {worst.P95:0.0} ms");
        }

        // Back to the globe, choose Casablanca: its own district, title and data, no Cairo maps.
        IEnumerator SecondCity()
        {
            LeaveForGlobe();
            IntroController intro = null;
            float waited = 0f;
            while (((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) && waited < 20f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            int index = Array.FindIndex(CityCatalog.All, c => c.Key == "casablanca");
            intro?.ChooseCity(index);
            intro?.SkipIntro();   // Space: skip the loading screen and fly-in
            DistrictView d = null;
            waited = 0f;
            while (((d = FindFirstObjectByType<DistrictView>()) == null || d.Model == null || d.Data.name != "Hay Mohammadi") && waited < 60f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            yield return null;
            yield return null;
            bool loaded = d != null && d.Data.name == "Hay Mohammadi";
            Check("cities: back on the globe, choosing Casablanca opens Hay Mohammadi", loaded,
                  d == null ? "no district" : d.Data.name);
            // Without the skip the hop takes about 8 s (archive check, list, two-stage fly-in).
            Check("intro: Space skips the loading screen and fly-in (district in under 3 s)", loaded && waited < 3f,
                  $"{waited:0.0} s");
            if (!loaded) yield break;
            var top = Find(HudStyle.TopBar).GetComponentsInChildren<TextMeshProUGUI>().First(t => t.name == "Title").text;
            Check("cities: the top bar and subtitle name the new district and city",
                  top.Contains("HAY MOHAMMADI") && Text(HudStyle.Subtitle).StartsWith("CASABLANCA"), top + " | " + Text(HudStyle.Subtitle));
            Check("trust: Casablanca says CHECKS PENDING (Sentinel-2 only); the borrowed-library cities too",
                  !d.Data.Tested && Text(HudStyle.Subtitle).Contains("CHECKS PENDING") &&
                  Text(HudStyle.ModelText).Contains("Sentinel-2 materials, heat model v3") &&
                  new[] { "algiers", "dubai", "riyadh" }.All(k =>
                  {
                      var cd = DistrictData.FromJson(Resources.Load<TextAsset>("Districts/" + k).text);
                      return cd.HasEnmap && !cd.Tested && cd.TrustReason.Contains("borrowed from Cairo") && cd.enmap.HasRanges;
                  }), Text(HudStyle.Subtitle));
            d.SetMode(ViewMode.Heat);
            yield return null;
            var mapsButton = Find(HudStyle.FiguresButton);
            string mapsLabel = mapsButton.GetComponentInChildren<TextMeshProUGUI>().text;
            Check("cities: Casablanca has its own analysis maps (photo compare + 2 for Surface heat) and no Growth view",
                  mapsButton.activeSelf && mapsLabel.Contains("(3)") && !Find(HudStyle.ViewButtonPrefix + ViewMode.Growth).activeSelf,
                  mapsLabel);
            Button(HudStyle.FiguresButton).onClick.Invoke();
            yield return null;
            Button(HudStyle.FigureNext).onClick.Invoke();
            yield return null;
            var shown = Find(HudStyle.FigureImage).GetComponent<RawImage>().texture;
            Check("cities: the popup shows Casablanca's map, not Cairo's",
                  shown != null && shown.name == "fig1_study_area" && Text(HudStyle.FigureTitle).StartsWith("Casablanca"),
                  $"{shown?.name} / {Text(HudStyle.FigureTitle)}");
            Button(HudStyle.FigureClose).onClick.Invoke();
            yield return null;
            var notes = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid)
                .Select(b => (little: d.Model.TreatableShare(b) < 0.05f, note: DistrictUI.TreatNote(d.Model, d.Data, b))).ToList();
            Check("tooltip: 'little to treat' appears exactly on blocks under 5% treatable",
                  notes.All(n => n.little == n.note.Contains("Little to treat")),
                  $"{notes.Count(n => n.little)} such blocks of {notes.Count}");
            float exposure = d.Model.TotalExposure(false);
            d.Model.ApplyTargetedPlan();
            Check("cities: the targeted plan cuts Casablanca's heat exposure", exposure > 0f && d.Model.TotalExposure() < exposure,
                  $"{exposure:N0} → {d.Model.TotalExposure():N0}");
        }

        // ---------- EnMAP materials (the hyperspectral upgrade) ----------

        IEnumerator EnmapMaterials(DistrictView d)
        {
            var model = d.Model;
            var e = d.Data.enmap;
            model.ResetAll();
            d.SetMode(ViewMode.Materials);
            yield return Settle(d);
            Check("enmap: Cairo opens on EnMAP materials, DATA switch shown with EnMAP selected",
                  d.Data.HasEnmap && model.Source == MaterialSource.Enmap && Find(DistrictUI.SourceRow).activeInHierarchy &&
                  Button(DistrictUI.SourceButtonPrefix + MaterialSource.Enmap).targetGraphic.color == HudStyle.Accent,
                  $"{model.Source}");
            var b = d.Data.blocks;
            var valid = Enumerable.Range(0, d.Data.BlockCount).Where(model.IsValid).ToList();
            float worst = valid.Max(i => Mathf.Abs(b.enmapSand[i] + b.enmapPaleRoof[i] + b.enmapDustyRoof[i] + b.enmapAsphalt[i] +
                                                   b.enmapVegetation[i] + b.enmapShade[i] - 1f));
            Check("enmap: every block's six fractions sum to 1", worst < 0.02f, $"worst {worst:0.000}");
            Check("enmap: legend lists dusty roof and shade; hint names EnMAP and the checked library",
                  Find("Dusty roof") != null && Find("Shade (shadow, material unseen)") != null &&
                  Text(HudStyle.ViewHint).Contains("EnMAP") && Text(HudStyle.ViewHint).Contains("checked by eye"),
                  Text(HudStyle.ViewHint));
            Check("enmap: model notes give R² 0.81 vs 0.39 (model v4: full spectrum, rings, terrain, building shadow; v3 0.75 and v2 0.52 shown) and the 0.61 vs 0.29 spectrum test",
                  Text(HudStyle.ModelText).Contains("R² 0.81") && Text(HudStyle.ModelText).Contains("R² 0.75 without it") && Text(HudStyle.ModelText).Contains("band depths") && Text(HudStyle.ModelText).Contains("0.39") &&
                  Text(HudStyle.ModelText).Contains("heat model v4") && Text(HudStyle.ModelText).Contains("building shadow") && Text(HudStyle.ModelText).Contains("R² 0.52") &&
                  Text(HudStyle.ModelText).Contains("0.61 vs 0.29"), Text(HudStyle.ModelText));

            // Same figures as the analysis (enmap_materials.plan_figures).
            float before = model.TotalExposure(false);
            var pct = new[] { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement, Intervention.PocketPark }
                .Select(k => 100f * (model.ExposureIfEverywhere(k) - before) / before).ToArray();
            var want = new[] { e.pctCoolRoofs, e.pctStreetTrees, e.pctCoolPavements, e.pctPocketParks };
            Check("enmap: one measure everywhere matches the analysis",
                  Mathf.Abs(before - e.exposureBefore) < 1f && pct.Zip(want, (a, w) => Mathf.Abs(a - w)).Max() < 0.1f,
                  string.Join(" / ", pct.Select(v => v.ToString("0.0"))) + " vs " + string.Join(" / ", want.Select(v => v.ToString("0.0"))));
            Check("enmap: the one-click plan is cool roofs + street trees + cool pavements, and the builder defaults to it",
                  model.TargetedMeasures.SequenceEqual(new[] { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement }) &&
                  Button(PlanDashboard.TargetedName).GetComponentInChildren<TextMeshProUGUI>(true).text.Contains("roofs + trees + pavements") &&
                  FindFirstObjectByType<PlanDashboard>().BuildMeasures.SequenceEqual(new[] { true, true, true, false, false, false }),
                  Button(PlanDashboard.TargetedName).GetComponentInChildren<TextMeshProUGUI>(true).text);
            model.ApplyTargetedPlan();
            Check($"enmap: the targeted plan matches the analysis ({e.targetedPct:0}%, {e.targetedExposureAfter:N0} person·°C)",
                  model.TreatedBlocks() == e.targetedBlocks && Mathf.Abs(model.TotalExposure() - e.targetedExposureAfter) < 1f &&
                  Mathf.Abs(model.ResidentsInCooledBlocks() - e.targetedResidentsCooled) < 1f,
                  $"{model.TreatedBlocks()} blocks, {model.TotalExposure():N1}, {model.ResidentsInCooledBlocks():N0} residents");
            // Ranges (v1.4): every effect weak / strong gives the analysis's range for this plan.
            float before0 = model.TotalExposure(false);
            var (weakX, strongX) = model.ExposureRange();
            float weakPct = 100f * (weakX - before0) / before0, strongPct = 100f * (strongX - before0) / before0;
            float centralPct = 100f * (model.TotalExposure() - before0) / before0;
            Check($"ranges: the targeted plan's range matches the analysis ({e.targetedPctWeak:0} to {e.targetedPctStrong:0}%)",
                  e.HasRanges && Mathf.Abs(weakPct - e.targetedPctWeak) < 0.1f && Mathf.Abs(strongPct - e.targetedPctStrong) < 0.1f &&
                  weakPct >= centralPct - 1e-3f && strongPct <= centralPct + 1e-3f,
                  $"{weakPct:0.00} / {centralPct:0.00} / {strongPct:0.00}");
            yield return null;
            var dash = FindFirstObjectByType<PlanDashboard>();
            dash.SetOpen(true);
            yield return null;
            Check("ranges: the plan panel and the exposure card show the range",
                  Mathf.Abs(dash.RangeWeakPct + weakPct) < 0.1f && ExposureSub().Contains(" to "),
                  $"{dash.RangeWeakPct:0.0}, '{ExposureSub()}'");
            dash.SetOpen(false);
            Check("trust: Cairo is TESTED, its subtitle and model notes say so",
                  d.Data.Tested && Text(HudStyle.Subtitle).Contains("TESTED") && Text(HudStyle.ModelText).Contains("materials checked by eye"),
                  Text(HudStyle.Subtitle));

            Check("enmap: cool roofs only where footprints are (no roofs mapped, nothing to coat)",
                  valid.Where(i => b.roofFrac[i] <= 0f).All(i => model.MeasureDelta(Intervention.CoolRoof, i) == 0f));

            // Roof coating switch: the high-performance paint adds -8 x (0.90 - 0.70) = -1.6 deg C per
            // unit of roof area, lowers exposure further, says it is a sensitivity test; and back.
            float standardExposure = model.TotalExposure();
            float standardDusty = model.CoolRoofDarkDelta, standardPale = model.CoolRoofPaleDelta;
            Check("coating: standard white (0.70) is the default and gives the analysis's roof effects",
                  model.Coating == RoofCoating.Standard && Mathf.Abs(standardDusty - e.coolRoofDustyDeltaC) < 1e-4f,
                  $"{model.Coating}, {standardDusty:0.000}");
            Button(DistrictUI.CoatingButtonPrefix + RoofCoating.HighPerformance).onClick.Invoke();
            FindFirstObjectByType<InterventionBrush>().Tool = Intervention.CoolRoof;
            yield return null;
            yield return null;
            Check("coating: high-performance paint adds −1.6 °C per unit roof area and lowers exposure",
                  model.Coating == RoofCoating.HighPerformance &&
                  Mathf.Abs(model.CoolRoofDarkDelta - standardDusty + 1.6f) < 1e-4f &&
                  Mathf.Abs(model.CoolRoofPaleDelta - standardPale + 1.6f) < 1e-4f &&
                  model.TotalExposure() < standardExposure - 1f,
                  $"{model.CoolRoofDarkDelta:0.000} / {model.CoolRoofPaleDelta:0.000}, {model.TotalExposure():N1} vs {standardExposure:N1}");
            Check("coating: the cool-roof hint names 0.90 and calls it a sensitivity test",
                  Text(HudStyle.ToolHint).Contains("0.90") && Text(HudStyle.ToolHint).Contains("Sensitivity test"),
                  Text(HudStyle.ToolHint));
            Button(DistrictUI.CoatingButtonPrefix + RoofCoating.Standard).onClick.Invoke();
            yield return null;
            Check("coating: switching back restores the standard plan exactly",
                  model.Coating == RoofCoating.Standard && Mathf.Abs(model.TotalExposure() - standardExposure) < 1e-3f,
                  $"{model.TotalExposure():N1} vs {standardExposure:N1}");

            yield return CoolingPaintChecks(model, d.Data.BlockCount, standardExposure, standardDusty);
            yield return ShadeAndWateringChecks(d, model, standardExposure);

            // The switch: same plan, other materials and effects; and back.
            float withEnmap = model.TotalExposure();
            int probe = valid.OrderByDescending(i => b.enmapShade[i]).First();
            var enmapColour = MaterialsColor(d, probe);
            Button(DistrictUI.SourceButtonPrefix + MaterialSource.Sentinel2).onClick.Invoke();
            yield return null;
            Check("enmap: the Sentinel-2 button keeps the plan and re-evaluates it",
                  model.Source == MaterialSource.Sentinel2 && model.HasPlan && Mathf.Abs(model.TotalExposure() - withEnmap) > 1f,
                  $"{withEnmap:N1} → {model.TotalExposure():N1}");
            Check("enmap: with Sentinel-2 the map, legend and hint go back to the proof of concept",
                  !Near(enmapColour, MaterialsColor(d, probe)) && Find("Dark surface: asphalt, dark roofs") != null &&
                  Text(HudStyle.ViewHint).Contains("Sentinel-2"), Text(HudStyle.ViewHint));
            Button(DistrictUI.SourceButtonPrefix + MaterialSource.Enmap).onClick.Invoke();
            yield return null;
            Check("enmap: the EnMAP button switches back to the same result",
                  model.Source == MaterialSource.Enmap && Mathf.Abs(model.TotalExposure() - withEnmap) < 0.01f);
            model.ResetAll();
        }

        // ---------- 6. nothing else changed ----------

        void Unchanged(DistrictView d)
        {
            d.Model.ResetAll();
            float exposure = d.Model.TotalExposure(false);
            Check("unchanged: today's heat exposure is still 4,738 person·°C", Mathf.Abs(exposure - 4738f) < 1f, $"{exposure:N0}");
        }

        // ---------- helpers ----------

        const float FadeHalf = DistrictView.FadeSeconds / 2f;

        static IEnumerator Settle(DistrictView d)
        {
            float t = 0f;
            while (d.Fading && t < 2f) { t += Time.deltaTime; yield return null; }
        }

        static Texture2D Ground(DistrictView d) =>
            (Texture2D)typeof(DistrictView).GetField("_groundTex", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(d);

        static Color MaterialsColor(DistrictView d, int block) =>
            (Color)typeof(DistrictView).GetMethod("GroundColor", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(d, new object[] { block });

        // A block with residents, excess heat and dark roofs, so cool roofs clearly lower its exposure.
        static int HottestBlock(DistrictView d) =>
            Enumerable.Range(0, d.Data.BlockCount)
                .Where(b => d.Model.IsValid(b) && d.Data.blocks.darkRoofFrac[b] > 0.05f)
                .OrderByDescending(b => d.Model.Exposure(b, false) * d.Data.blocks.darkRoofFrac[b])
                .First();

        void Check(string name, bool ok, string detail = "")
        {
            if (ok) { _passed++; Debug.Log($"[SelfTest] PASS {name}"); }
            else { _failed++; _failures.Add(name); Debug.LogWarning($"[SelfTest] FAIL {name}: {detail}"); }
        }

        static GameObject Find(string name) =>
            Resources.FindObjectsOfTypeAll<Transform>().FirstOrDefault(t => t.name == name && t.gameObject.scene.IsValid())?.gameObject;

        static Button Button(string name) => Find(name).GetComponent<Button>();
        static string Text(string name) => Find(name).GetComponent<TextMeshProUGUI>().text;
        static string ExposureSub() =>
            Find(HudStyle.KpiExposure).transform.Find(HudStyle.KpiSub).GetComponent<TextMeshProUGUI>().text;

        static bool Same(List<int> a, int[] b) => a.Count == b.Length && !a.Except(b).Any();
        static bool Near(Color a, Color b) => Mathf.Abs(a.r - b.r) < 0.02f && Mathf.Abs(a.g - b.g) < 0.02f && Mathf.Abs(a.b - b.b) < 0.02f;
        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        static string Show(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
    }
}
