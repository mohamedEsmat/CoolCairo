using System;
using System.Collections;
using System.Linq;
using UnityEngine;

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
            intro.ChooseCity(0);
            DistrictView district = null;
            while ((district = FindFirstObjectByType<DistrictView>()) == null || district.Model == null) yield return null;
            yield return new WaitForSeconds(1f);
            if (view == "confidence" && district.Data.HasQuality)
            {
                district.SetMode(ViewMode.Confidence);
                var b = district.Data.blocks;
                int block = Enumerable.Range(0, district.Data.BlockCount).Where(k => b.confidence[k] == 0)
                    .OrderByDescending(k => b.population[k]).FirstOrDefault();
                FindFirstObjectByType<DistrictUI>()?.PinBlock(block);
            }
            else
            {
                // `-demoview coating`: the same plan with the high-performance roof paint;
                // `coatingrow`: the same, with the panel closed so the ROOF COAT row shows.
                if (view.StartsWith("coating"))
                {
                    district.Model.Coating = RoofCoating.HighPerformance;
                    var brush = FindFirstObjectByType<InterventionBrush>();
                    if (brush != null) brush.Tool = Intervention.CoolRoof;
                }
                district.SetMode(ViewMode.Risk);
                district.Model.ApplyTargetedPlan();
                // `folded`: the same plan with every panel folded to its title (panel closed).
                if (view == "folded")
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
