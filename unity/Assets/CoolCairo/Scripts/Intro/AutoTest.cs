using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CoolCairo
{
    // Soak test for crash hunting: run the app with `-autotest` and it drives itself through
    // loading -> globe -> fly into Cairo -> paint interventions -> back to globe, forever,
    // logging each step. Does nothing unless the flag is present.
    // `-screenshots <folder>` instead takes one tour, saves a PNG of each screen (for the report
    // and pitch) and quits.
    public class AutoTest : MonoBehaviour
    {
        static AutoTest s_instance;
        int _cycle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = System.Environment.GetCommandLineArgs();
            int shots = System.Array.IndexOf(args, "-screenshots");
            if (s_instance != null || (!args.Contains("-autotest") && shots < 0)) return;
            s_instance = new GameObject("AutoTest").AddComponent<AutoTest>();
            DontDestroyOnLoad(s_instance.gameObject);
            Application.logMessageReceived += (msg, trace, type) =>
            {
                if (type == LogType.Exception || type == LogType.Error) System.Console.Out.Flush();
            };
            if (shots >= 0 && shots + 1 < args.Length)
                s_instance.StartCoroutine(s_instance.ScreenshotTour(args[shots + 1]));
            else
                s_instance.StartCoroutine(s_instance.Loop());
        }

        IEnumerator ScreenshotTour(string folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            // Globe first: the loading list only appears once a city is chosen.
            IntroController intro = null;
            while ((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) yield return null;
            intro.ChooseMode(AppMode.Explore);
            yield return new WaitForSeconds(1f);
            yield return Shot(folder, "02_globe");
            // Globe search (v1.4): a city we have not analysed, looked up on OpenStreetMap.
            intro.Search("Jeddah");
            yield return null;
            while (intro.Searching || !intro.ReadyForInput) yield return null;
            yield return new WaitForSeconds(0.5f);
            yield return Shot(folder, "02c_search");

            intro.ChooseCity(0);
            // Archive sync: shoot while the completed list holds still (1.2 s before it fades).
            while (!intro.LoadingDone) yield return null;
            yield return new WaitForSeconds(0.3f);
            yield return ShotNow(folder, "01_loading");
            // End of the fast approach, ~760 km up.
            while (intro.FlyInStage < 1) yield return null;
            yield return ShotNow(folder, "02b_approach");
            // End of the slow descent, before the fade to black.
            while (intro.FlyInStage < 2) yield return null;
            yield return ShotNow(folder, "03_flyin");

            DistrictView district = null;
            while ((district = FindFirstObjectByType<DistrictView>()) == null || district.Model == null) yield return null;
            yield return new WaitForSeconds(1.5f);
            // The methodology report describes the Sentinel-2 proof of concept, so its shots use
            // Sentinel-2 materials (Cairo opens on EnMAP); the button keeps the HUD in step.
            FindButton(DistrictUI.SourceButtonPrefix + MaterialSource.Sentinel2)?.onClick.Invoke();
            yield return null;
            district.SetMode(ViewMode.Heat);
            yield return Shot(folder, "04_heat_today");
            district.SetMode(ViewMode.Materials);
            yield return Shot(folder, "05_materials_today");
            district.SetMode(ViewMode.Risk);
            yield return Shot(folder, "06_risk_today");
            if (district.Data.HasGrowth)
            {
                district.SetMode(ViewMode.Growth);
                yield return Shot(folder, "06b_growth");
                // The analysis-maps popup for this view, then close it again.
                FindButton(HudStyle.FiguresButton)?.onClick.Invoke();
                yield return Shot(folder, "06c_analysis_map");
                FindButton(HudStyle.FigureClose)?.onClick.Invoke();
            }

            // A targeted plan: cool roofs + pocket parks on the riskiest third of populated blocks.
            var model = district.Model;
            // Many blocks have zero exposure: break ties by surface temperature, hottest first,
            // exactly as coolcairo.interventions.targeted_plan_delta, so the report agrees.
            var ranked = Enumerable.Range(0, district.Data.BlockCount)
                .Where(model.IsValid).OrderByDescending(b => model.Exposure(b, false))
                .ThenByDescending(model.BaselineLst).ToList();
            foreach (int b in ranked.Take(ranked.Count / 3))
            {
                model.Apply(Intervention.CoolRoof, b, 1f);
                model.Apply(Intervention.PocketPark, b, 1f);
            }
            district.SetMode(ViewMode.Risk);   // (was still on Growth when there is growth data)
            yield return new WaitForSeconds(2f);   // let the result cards finish counting
            yield return Shot(folder, "07_risk_after_plan");
            district.SetMode(ViewMode.Heat);
            yield return Shot(folder, "08_heat_after_plan");
            // Materials view after the plan, plus cool pavements on the 20 blocks with the most
            // asphalt, to show how treated surfaces look (after the report's shots, so those stay
            // the plain roofs + parks plan).
            var paved = Enumerable.Range(0, district.Data.BlockCount).Where(model.IsValid)
                .OrderByDescending(b => district.Data.blocks.darkGroundFrac[b]).Take(20);
            foreach (int b in paved) model.Apply(Intervention.CoolPavement, b, 1f);
            district.SetMode(ViewMode.Materials);
            yield return Shot(folder, "09_materials_after_plan");
            // Planner tools (v1.4): this plan as A, the targeted plan as B, side by side; then the
            // one-page report, exported into the same folder.
            var dash = FindFirstObjectByType<PlanDashboard>();
            district.SetMode(ViewMode.Risk);
            dash.SetOpen(true);
            dash.ShowCompare();
            model.ResetAll();
            model.ApplyTargetedPlan();
            dash.SavePlan(0);
            model.ResetAll();
            dash.SetBuildMeasure(Intervention.CoolRoof, false);
            dash.SetBuildMeasure(Intervention.PocketPark, false);
            dash.SetBuildMeasure(Intervention.CoolPavement, false);
            dash.SetBuildMeasure(Intervention.Trees, true);
            dash.ApplyBuilderPlan();   // street trees on the riskiest third
            dash.SavePlan(1);
            yield return Shot(folder, "10_compare");
            PlanDashboard.ExportDir = folder;
            FindButton(PlanDashboard.ExportPage)?.onClick.Invoke();
            yield return null;
            while (dash.Exporting) yield return null;
            // App v1.12 layers, after the report's shots so those stay as they were.
            dash.SetOpen(false);
            model.ResetAll();
            FindButton(DistrictUI.SourceButtonPrefix + MaterialSource.Enmap)?.onClick.Invoke();
            var d = district.Data;
            if (d.HasScenes)
            {
                district.SetMode(ViewMode.Heat);
                FindButton(DistrictUI.DaysButtonPrefix + "Scene")?.onClick.Invoke();
                district.SetScene(System.Array.IndexOf(d.scenePlayback.districtMedianC, d.scenePlayback.districtMedianC.Max()));
                yield return Shot(folder, "11_scene_hottest");
                FindButton(DistrictUI.DaysButtonPrefix + "Typical")?.onClick.Invoke();
            }
            if (d.HasClimate)
            {
                district.SetMode(ViewMode.Risk);
                FindButton(DistrictUI.ClimateFutureButton)?.onClick.Invoke();
                yield return new WaitForSeconds(2f);
                yield return Shot(folder, "12_risk_2045");
                FindButton(DistrictUI.ClimateTodayButton)?.onClick.Invoke();
            }
            district.SetMode(ViewMode.Materials);
            foreach (var (layer, name) in new[] { (MaterialLayer.LandCover, "13_landcover"), (MaterialLayer.Canopy, "14_canopy"),
                                                  (MaterialLayer.Shade, "15_shade"), (MaterialLayer.Tanager, "15_tanager") })
            {
                if (!district.HasMaterialLayer(layer)) continue;
                FindButton(DistrictUI.LayerButtonPrefix + layer)?.onClick.Invoke();
                yield return Shot(folder, name);
            }
            FindButton(DistrictUI.LayerButtonPrefix + MaterialLayer.Materials)?.onClick.Invoke();
            if (d.HasAgreement)
            {
                district.SetMode(ViewMode.Confidence);
                FindButton(DistrictUI.CheckButtonPrefix + ConfidenceLayer.Sensors)?.onClick.Invoke();
                yield return Shot(folder, "16_sensor_agreement");
                FindButton(DistrictUI.CheckButtonPrefix + ConfidenceLayer.Inputs)?.onClick.Invoke();
            }
            var spot = FindFirstObjectByType<SpotCheck>();
            if (spot != null)
            {
                spot.Begin(seed: 7);
                yield return new WaitForSeconds(0.5f);
                yield return ShotNow(folder, "17_spot_check");
                spot.Stop();
            }
            Debug.Log($"[AutoTest] screenshots saved to {folder}");
            Application.Quit();
        }

        static UnityEngine.UI.Button FindButton(string name) =>
            Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>()
                .FirstOrDefault(b => b.name == name && b.gameObject.scene.IsValid());

        static IEnumerator Shot(string folder, string name)
        {
            yield return new WaitForSeconds(DistrictView.FadeSeconds + 0.3f);   // after the view cross-fade
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, name + ".png"));
            yield return null;
            yield return null;
        }

        // Capture on the next frame end, for the intro's moving camera (no view cross-fade to wait for).
        static IEnumerator ShotNow(string folder, string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, name + ".png"));
            yield return null;
        }

        IEnumerator Loop()
        {
            while (true)
            {
                _cycle++;
                Log("waiting for globe");
                IntroController intro = null;
                while ((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) yield return null;
                yield return new WaitForSeconds(1f);
                Log("choosing Cairo");
                intro.ChooseCity(0);

                DistrictView district = null;
                while ((district = FindFirstObjectByType<DistrictView>()) == null || district.Model == null) yield return null;
                Log("in district; painting");
                var model = district.Model;
                for (int i = 0; i < 400; i++)
                {
                    int block = Random.Range(0, district.Data.BlockCount);
                    var kind = (Intervention)(i % 4); // All four tools.
                    model.Apply(kind, block, Random.Range(-0.5f, 1f));
                    if (i % 50 == 0) district.SetMode((ViewMode)(i / 50 % 5)); // Materials, Heat, Risk, Growth, Confidence.
                    yield return null;
                }
                Log($"painted; mean dT {model.MeanDelta():0.00}; exposure {model.TotalExposure(false):0} -> {model.TotalExposure():0}; back to globe");
                SceneManager.LoadScene(0);
                yield return null;
            }
        }

        void Log(string step) =>
            Debug.Log($"[AutoTest] cycle {_cycle} t={Time.realtimeSinceStartup:0.0}s mem={System.GC.GetTotalMemory(false) / (1024 * 1024)}MB: {step}");
    }

}
