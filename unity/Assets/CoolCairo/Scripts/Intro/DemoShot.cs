using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // One screenshot of the app as the pitch shows it, for the slides:
    //   CoolCairo.exe -demoshot <file.png> -screen-fullscreen 0 -screen-width 1920 -screen-height 1080
    // Opens Nasr City, shows Heat risk, applies the report's targeted plan, opens the plan panel,
    // waits for the readouts to settle, saves the screen and quits. Does nothing without the flag.
    // With -demoview confidence: the Data confidence view instead, with the card of the most
    // populated low-confidence block pinned (no plan). With -demoview folded: every panel folded.
    // -demoview globe / globefolded: the globe page after a search, panels open / folded.
    public class DemoShot : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-demoshot");
            if (i < 0 || i + 1 >= args.Length) return;
            var go = new GameObject("DemoShot");
            DontDestroyOnLoad(go);
            var shot = go.AddComponent<DemoShot>();
            int v = Array.IndexOf(args, "-demoview");
            shot.StartCoroutine(shot.Run(args[i + 1], v >= 0 && v + 1 < args.Length ? args[v + 1] : ""));
        }

        IEnumerator Run(string path, string view)
        {
            IntroController intro = null;
            while ((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) yield return null;
            // `modes`: the question the app opens with; `exit`: the globe's exit question.
            if (view != "modes") intro.ChooseMode(AppMode.Explore);
            if (view == "modes" || view == "exit")
            {
                if (view == "exit") intro.AskExit(true);
                yield return new WaitForSeconds(1f);
                ScreenCapture.CaptureScreenshot(path);
                yield return new WaitForSeconds(1.5f);
                Application.Quit(0);
                yield break;
            }
            // `analyze`: a searched place without a district, after the ANALYZE archive check
            // (Alexandria; `analyze:<place>` another place, e.g. analyze:Riyadh for a Tanager scene);
            // `analyzeat:<lat>,<lon>`: the card for an analysis under way (or done) at that point.
            if (view == "analyze" || view.StartsWith("analyze:") || view.StartsWith("analyzeat:"))
            {
                bool check = !view.StartsWith("analyzeat:");
                intro.Search(view == "analyze" ? "Alexandria" : view.Substring(view.IndexOf(':') + 1));
                float waited = 0f;
                while ((intro.Searching || intro.LastSearch == null) && waited < 15f) { waited += Time.deltaTime; yield return null; }
                if (check)
                {
                    intro.Analyze();
                    while (intro.Job != null && intro.Job.State == CityAnalysis.Phase.Checking && waited < 60f) { waited += Time.deltaTime; yield return null; }
                }
                yield return new WaitForSeconds(3f);
                ScreenCapture.CaptureScreenshot(path);
                yield return new WaitForSeconds(1.5f);
                Debug.Log($"[DemoShot] saved {path} ({intro.Job?.State})");
                Application.Quit(0);
                yield break;
            }
            // `globe`: the globe page with a search result; `globefolded`: with its panels folded.
            if (view.StartsWith("globe"))
            {
                intro.Search("Jeddah");
                if (view == "globefolded")
                {
                    intro.ToggleFold(IntroController.ListFold);
                    intro.ToggleFold(IntroController.SearchFold);
                }
                yield return new WaitForSeconds(3f);   // the globe turns to the place
                ScreenCapture.CaptureScreenshot(path);
                yield return new WaitForSeconds(1.5f);
                Debug.Log($"[DemoShot] saved {path}");
                Application.Quit(0);
                yield break;
            }
            // `city:<key>:<view>`: the same views in another city's district (e.g. one analysed
            // from the app: `city:jeddah:`).
            int cityIndex = 0;
            if (view.StartsWith("city:"))
            {
                var parts = view.Split(new[] { ':' }, 3);
                cityIndex = Mathf.Max(0, Array.FindIndex(CityCatalog.All, c => c.Key == parts[1]));
                view = parts.Length > 2 ? parts[2] : "";
            }
            intro.ChooseCity(cityIndex);
            DistrictView district = null;
            while ((district = FindFirstObjectByType<DistrictView>()) == null || district.Model == null) yield return null;
            yield return new WaitForSeconds(1f);
            // `city:newcairo:planreview` the example compound, `planreviewheat` its hot spots,
            // `planreviewfixed` with every suggestion accepted.
            if (view.StartsWith("planreview"))
            {
                var review = FindFirstObjectByType<PlanReview>();
                review.Begin();
                // `planreviewdrawing` the example masterplan file, `planreviewdrawingheat` its hot spots,
                // `planreviewdrawing=<path>` another file.
                if (view.StartsWith("planreviewdrawing")) review.OpenDrawing(view.Contains("=") ? view.Substring(view.IndexOf('=') + 1) : System.IO.Path.Combine(PlanReview.DrawingsFolder, "Example_compound.dxf"));
                else if (view != "planreviewempty") review.DrawExample();
                if (view == "planreviewfixed")
                    foreach (PlanFix f in Enum.GetValues(typeof(PlanFix)))
                        Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>()
                            .First(x => x.name == PlanReview.FixPrefix + f && x.gameObject.scene.IsValid()).onClick.Invoke();
                if (view.EndsWith("heat")) review.ShowHeat(true);
                var at = review.Model.Site();
                if (at.Count > 0)
                {
                    float s = district.Data.blockSize;
                    var centre = new Vector3(((float)at.Average(x => x % district.Data.cols) + 2.2f) * s, 0f,
                                             ((float)at.Average(x => x / district.Data.cols) + 0.5f) * s);
                    FindFirstObjectByType<OrbitCamera>()?.SetView(centre, 20f, 48f, 1000f);
                }
            }
            // `leave`: the targeted plan on the map and the question GLOBE asks.
            else if (view == "leave")
            {
                district.Model.ApplyTargetedPlan();
                Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>()
                    .First(x => x.name == HudStyle.GlobeButton && x.gameObject.scene.IsValid()).onClick.Invoke();
            }
            else if (view == "confidence" && district.Data.HasQuality)
            {
                district.SetMode(ViewMode.Confidence);
                var b = district.Data.blocks;
                int block = Enumerable.Range(0, district.Data.BlockCount).Where(k => b.confidence[k] == 0)
                    .OrderByDescending(k => b.population[k]).FirstOrDefault();
                FindFirstObjectByType<DistrictUI>()?.PinBlock(block);
            }
            // v1.5: `classes` / `equalcount` the heat-risk view in five classes; `hotdays` the
            // hottest-days map with the hottest block's card pinned (no plan).
            else if (view == "classes" || view == "equalcount")
            {
                district.SetMode(ViewMode.Risk);
                district.SetRiskClassing(view == "classes" ? RiskClassing.Fixed : RiskClassing.EqualCount);
            }
            // `weights`: the plan builder ranking by weights, residents counted half (v1.5).
            else if (view == "weights")
            {
                district.SetMode(ViewMode.Risk);
                var dash = FindFirstObjectByType<PlanDashboard>();
                dash.SetOpen(true);
                dash.SetBuildRank(RankBy.Weighted);
                typeof(PlanDashboard).GetMethod("ShowPage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.Invoke(dash, new object[] { System.Enum.Parse(typeof(PlanDashboard).GetNestedType("Page", System.Reflection.BindingFlags.NonPublic), "Build") });
                dash.SetWeight(1, 0.5f);
            }
            // `drill`: the heat-exposure card's drill-down with the targeted plan (v1.5).
            else if (view == "drill")
            {
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyTargetedPlan();
                FindFirstObjectByType<KpiDrill>().Show(KpiDrill.Card.Exposure);
            }
            // `lasso`: the tools panel with a lasso round the north-west hot spot (v1.5).
            else if (view == "lasso")
            {
                district.SetMode(ViewMode.Risk);
                var tools = FindFirstObjectByType<PlanTools>();
                tools.SetOpen(true);
                float s = district.Data.blockSize;
                tools.SelectInside(new List<Vector3> { new Vector3(0.3f * s, 0, 19.5f * s), new Vector3(6f * s, 0, 18.6f * s),
                    new Vector3(8.2f * s, 0, 21.5f * s), new Vector3(5f * s, 0, 23.8f * s), new Vector3(0.4f * s, 0, 23.7f * s) });
            }
            // `filter`: the tools panel keeping blocks with exposure 50+ (v1.5).
            else if (view == "filter")
            {
                district.SetMode(ViewMode.Risk);
                var tools = FindFirstObjectByType<PlanTools>();
                tools.SetOpen(true);
                tools.SetFilterVariable(PlanTools.FilterBy.Exposure);
                tools.SetFilter(PlanTools.FilterBy.Exposure, 50f, tools.FilterChart.Max);
            }
            // `planfile`: the targeted plan saved as a file (to a scratch folder), tools panel open (v1.5).
            else if (view == "planfile")
            {
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyTargetedPlan();
                PlanTools.PlansDir = System.IO.Path.Combine(Application.temporaryCachePath, "demo_plans");
                var tools = FindFirstObjectByType<PlanTools>();
                tools.SetOpen(true);
                tools.SavePlan();
            }
            // `openspace`: cool roofs and pocket parks on the riskiest third, PLAN RESULTS open (v1.5).
            else if (view == "openspace")
            {
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyPlan(new[] { true, false, false, true }, RankBy.HeatRisk, 1f / 3f, 1f);
                FindFirstObjectByType<PlanDashboard>()?.SetOpen(true);
            }
            // `paint`: the PAINT panel open (its measure buttons), no plan (v1.10).
            else if (view == "paint")
            {
                FindFirstObjectByType<GameDock>()?.Show(GameDock.Panel.Paint);
            }
            // `brushspeed`: times the largest brush with every measure, old way and new; results in the log.
            else if (view == "brushspeed")
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                FindFirstObjectByType<GameDock>()?.Show(GameDock.Panel.Paint);
                foreach (var mode in new[] { ViewMode.Heat, ViewMode.Risk, ViewMode.Materials })
                {
                    district.SetMode(mode);
                    for (int i = 0; i < 40; i++) yield return null;
                    foreach (bool perBlock in mode == ViewMode.Heat ? new[] { true, false } : new[] { false })
                    {
                        var results = new System.Collections.Generic.List<BrushSpeed.Result>();
                        yield return BrushSpeed.Run(district, results, perBlock, perBlock ? 12 : 45);
                        BrushSpeed.Log($"{mode}, {(perBlock ? "update per block (old)" : "update per frame")}", results);
                    }
                    district.Model.ApplyTargetedPlan();
                    Debug.Log($"[BrushSpeed] {mode} listeners: " + BrushSpeed.Listeners(district.Model));
                    district.Model.ResetAll();
                }
            }
            // `lean`: the lean targeted plan, PLAN RESULTS open (v1.10).
            else if (view == "lean")
            {
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyLeanPlan();
                FindFirstObjectByType<PlanDashboard>()?.SetOpen(true);
            }
            // `trees`: street trees on the riskiest third, close up, PLAN RESULTS open (v1.5).
            else if (view == "trees")
            {
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyPlan(new[] { false, true, false, false }, RankBy.HeatRisk, 1f / 3f, 1f);
                int block = district.Model.TargetedPlanBlocks().OrderByDescending(b => district.Data.TreeSpots(b)).First();
                FindFirstObjectByType<OrbitCamera>()?.SetView(district.Data.BlockCentre(block), 30f, 42f, 420f);
                FindFirstObjectByType<PlanDashboard>()?.SetOpen(true);
            }
            // `treeage`: the same street trees 10 years after planting, legend showing (v1.5).
            else if (view == "treeage")
            {
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyPlan(new[] { false, true, false, false }, RankBy.HeatRisk, 1f / 3f, 1f);
                district.Model.TreeYears = 10;
                var brush = FindFirstObjectByType<InterventionBrush>();
                if (brush != null) brush.Tool = Intervention.Trees;
            }
            // `present:N`: present mode at step N (1-based) (v1.5).
            else if (view.StartsWith("present:"))
            {
                var present = FindFirstObjectByType<PresentMode>();
                present.Begin();
                present.Show(int.Parse(view.Substring(8)) - 1);
            }
            // `residents`: residents as dots, close to the riskiest block, tools panel open (v1.5).
            else if (view == "residents")
            {
                district.SetMode(ViewMode.Materials);
                var tools = FindFirstObjectByType<PlanTools>();
                tools.SetOpen(true);
                tools.SetResidentDots(true);
                int block = district.Model.RiskiestBlocks(1)[0];
                FindFirstObjectByType<OrbitCamera>()?.SetView(district.Data.BlockCentre(block), 20f, 48f, 700f);
            }
            else if (view == "night" || view == "nightday")
            {
                district.SetMode(ViewMode.Heat);
                district.SetNight(view == "night");
                FindFirstObjectByType<DistrictUI>()?.PinBlock(district.Model.RiskiestBlocks(1)[0]);
            }
            else if (view == "tanager" || view == "materials_same")   // the two maps from the same camera
            {
                district.SetMode(ViewMode.Materials);
                district.SetMaterialLayer(view == "tanager" ? MaterialLayer.Tanager : MaterialLayer.Materials);
                FindFirstObjectByType<DistrictUI>()?.PinBlock(district.Model.RiskiestBlocks(1)[0]);
            }
            else if (view == "hotdays")
            {
                district.SetHotDays(true);
                int block = Enumerable.Range(0, district.Data.BlockCount).Where(district.Model.IsValid)
                    .OrderByDescending(k => district.Model.Exposure(k, false)).First();
                FindFirstObjectByType<DistrictUI>()?.PinBlock(block);
            }
            // `surfaceair`: the Heat view's analysis maps paged to the surface-vs-air chart (v1.11).
            else if (view == "surfaceair")
            {
                district.SetMode(ViewMode.Heat);
                var ui = FindFirstObjectByType<DistrictUI>();
                Button Btn(string name) => Resources.FindObjectsOfTypeAll<Button>().FirstOrDefault(t => t.name == name && t.gameObject.scene.IsValid());
                yield return null;
                Btn(HudStyle.FiguresButton)?.onClick.Invoke();
                for (int page = 0; page < 8 && ui.Chart.Shown != ChartView.Kind.SurfaceAir; page++)
                {
                    yield return null;
                    var next = Btn(HudStyle.FigureNext);
                    if (next == null || !next.interactable) break;
                    next.onClick.Invoke();
                }
            }
            else
            {
                // `-demoview coating`: the same plan with the high-performance roof paint;
                // `coatingrow`: the same, with the panel closed so the ROOF COAT row shows.
                if (view.StartsWith("coating"))
                {
                    district.Model.Coating = view == "coatingpaint" ? RoofCoating.CoolingPaint : RoofCoating.HighPerformance;
                    var brush = FindFirstObjectByType<InterventionBrush>();
                    if (brush != null) brush.Tool = Intervention.CoolRoof;
                }
                district.SetMode(ViewMode.Risk);
                // `maximum`: the Maximum cooling plan; `shadetool`: the same with the PAINT panel on SHADE.
                if (view == "maximum" || view == "shadetool") district.Model.ApplyMaximumPlan();
                else district.Model.ApplyTargetedPlan();
                if (view == "shadetool")
                {
                    FindFirstObjectByType<InterventionBrush>().Tool = Intervention.ShadeCanopy;
                    FindFirstObjectByType<GameDock>()?.Show(GameDock.Panel.Paint);
                    var target = district.Model.TargetedPlanBlocks()[0];
                    FindFirstObjectByType<PlanDashboard>().FlyTo(target);
                }
                // `folded`: the same plan with every panel folded to its title (panel closed).
                else if (view == "folded")
                {
                    var folds = FindFirstObjectByType<PanelFolds>();
                    foreach (var id in folds.Folds.ToList()) folds.Set(id, true, save: false);
                }
                // `info`: the same plan with the colour key's (i) card open (panel closed).
                else if (view == "info") FindFirstObjectByType<LayerInfo>()?.SetOpen(true);
                // `compare`: the COMPARE page with TODAY, the targeted plan as A and the same blocks
                // with three measures as B.
                else if (view == "compare")
                {
                    var dash = FindFirstObjectByType<PlanDashboard>();
                    dash.SetOpen(true);
                    dash.ShowCompare();
                    dash.SavePlan(0);
                    var blocks = district.Model.TargetedPlanBlocks();
                    district.Model.ResetAll();
                    foreach (var k in new[] { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement })
                        foreach (int b in blocks) district.Model.Apply(k, b, 1f);
                    dash.SavePlan(1);
                }
                // `swipe`: before/after curtain, today left of the divider, the targeted plan right of it;
                // `swipeflip`: flip mode (today shown); `swipe2up`: two views side by side;
                // `swipeplans`: the targeted plan saved as A on the left, trees on the same blocks right.
                else if (view.StartsWith("swipe"))
                {
                    district.SetMode(ViewMode.Heat);
                    var swipe = FindFirstObjectByType<SwipeView>();
                    if (view == "swipeplans")
                    {
                        var dash = FindFirstObjectByType<PlanDashboard>();
                        dash.SavePlan(0);
                        var blocks = district.Model.TargetedPlanBlocks();
                        district.Model.ResetAll();
                        foreach (int b in blocks) district.Model.Apply(Intervention.Trees, b, 1f);
                        dash.SavePlan(1);
                        swipe.SetMode(SwipeMode.Curtain);
                        swipe.SetLeft(1);
                    }
                    else swipe.SetMode(view == "swipeflip" ? SwipeMode.Flip
                                     : view == "swipe2up" ? SwipeMode.TwoUp : SwipeMode.Curtain);
                }
                // `ask`: the ASK chat after two questions about the targeted plan on the map;
                // `askopen`: just opened, with its greeting.
                else if (view.StartsWith("ask"))
                {
                    var ask = FindFirstObjectByType<AssistantPanel>();
                    ask.SetOpen(true);
                    if (view == "ask")
                    {
                        ask.Ask("Where should we act first?");
                        ask.Ask("What does my plan do?");
                    }
                }
                else if (view != "coatingrow") FindFirstObjectByType<PlanDashboard>()?.SetOpen(true);
            }
            yield return new WaitForSeconds(4f);   // readouts count up, the panel fades in
            ScreenCapture.CaptureScreenshot(path);
            yield return new WaitForSeconds(1.5f);
            Debug.Log($"[DemoShot] saved {path}");
            Application.Quit(0);
        }
    }
}
