using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // The live steps of the presentation: the app sets itself up, moves its camera and tells the
    // point with its own numbers. Every scene sets everything it needs, so steps work in any order.
    public partial class ShowMode
    {
        class Scene
        {
            public string title;
            public Func<string> caption;
            public Action enter;               // once, when the step opens
            public Action<float> tick;         // every frame, with the seconds since it opened
            public Action leave;
            public float settle = 4f;          // seconds until the picture is at rest (the check run)
        }

        Dictionary<string, Scene> _scenes;
        Scene _scene;
        DistrictView _d;
        OrbitCamera _orbit;
        List<int> _planBlocks;
        int _planDone, _sceneShown, _leanBlocks;
        string _leanCost;
        bool _dragged;

        float SettleSeconds(string name) => Scenes.TryGetValue(name, out var s) ? s.settle : 1f;
        Dictionary<string, Scene> Scenes => _scenes ??= BuildScenes();

        InterventionModel M => _d.Model;
        DistrictData D => _d.Data;
        IEnumerable<int> Blocks => Enumerable.Range(0, D.BlockCount).Where(M.IsValid);

        // ---------- a place just opened ----------

        void Settle(string stage)
        {
            if (stage == "globe")
            {
                _d = null;
                var cam = FindFirstObjectByType<GlobeCamera>();
                if (cam != null) cam.AutoRotateDegPerSec = 1.2f;
                return;
            }
            _d = FindFirstObjectByType<DistrictView>();
            _orbit = FindFirstObjectByType<OrbitCamera>();
            Quiet();
            Clean();
            if (!Now.Live) View(24f, 32f, 0.62f, 0f);
        }

        void Quiet()
        {
            FindFirstObjectByType<PanelFolds>()?.SetHudHidden(true);
            InterventionBrush.Suspended = true;
        }

        // The district as it opens: today, no plan, no layer, nothing in front.
        void Clean()
        {
            var ui = FindFirstObjectByType<DistrictUI>();
            if (ui == null) return;
            ui.Unpin();
            ui.GetComponent<PlanTools>()?.SetOpen(false);
            ui.GetComponent<PlanDashboard>()?.SetOpen(false);
            ui.GetComponent<GameMenu>()?.SetOpen(false);
            ui.GetComponent<SwipeView>()?.SetMode(SwipeMode.Off);
            var review = ui.GetComponent<PlanReview>();
            if (review != null && review.Running) review.Stop();
            InterventionBrush.Suspended = true;
            M.ClimateShiftC = 0f;
            if (M.HasPlan) M.ResetAll();
            _d.SetScene(-1);
            _d.SetHotDays(false);
            if (_d.PhotoGround) _d.SetPhotoGround(false);
            _d.SetMaterialLayer(MaterialLayer.Materials);
        }

        void Apply()
        {
            if (Now.stage != "globe") Quiet();
            if (!Now.Live) return;
            if (!Scenes.TryGetValue(Now.scene, out _scene)) { Debug.LogError($"[Show] no live scene named {Now.scene}"); return; }
            _big.text = _bigLabel.text = "";
            _big.color = HudStyle.Accent;
            ClearKey();
            _dragged = false;
            if (_d != null) Clean();
            _scene.enter?.Invoke();
            _title.text = string.IsNullOrEmpty(Now.title) ? _scene.title : Now.title;
            _caption.text = string.IsNullOrEmpty(Now.caption) ? _scene.caption?.Invoke() ?? "" : Now.caption;
            _scene.tick?.Invoke(0f);
        }

        void Tick(float seconds)
        {
            if (Input.GetMouseButtonDown(0)) _dragged = true;
            _scene?.tick?.Invoke(seconds);
        }

        void LeaveScene()
        {
            if (_applied && _scene != null && (Stage() == Now.stage)) _scene.leave?.Invoke();
            _scene = null;
        }

        // ---------- helpers ----------

        // The camera glides to look at the district's centre. Aimed a little south, so the district
        // sits above the caption band. `close`: share of the normal viewing distance.
        void View(float yaw, float pitch, float close, float seconds = 2.4f, Vector3? at = null)
        {
            if (_orbit == null) return;
            var centre = at ?? new Vector3(D.cols * D.blockSize / 2f, 0f, D.rows * D.blockSize / 2f);
            var toward = Quaternion.Euler(0f, yaw, 0f) * Vector3.back;
            _orbit.GlideTo(centre + toward * (0.11f * _orbit.StartDistance * close), yaw, pitch, _orbit.StartDistance * close, seconds);
        }

        void Big(string number, string label)
        {
            _big.text = number;
            _bigLabel.text = label;
        }

        void HeatKey()
        {
            float lo = _d.HeatMin, hi = _d.HeatMax;
            KeyRamp($"{lo:0} °C", $"{hi:0} °C and more, surface temperature", t => _d.HeatColor(Mathf.Lerp(lo, hi, t)));
        }

        void RiskKey() => KeyRamp("cooler", "most heat on most people", t => _d.RiskColor(t * _d.RiskMax));

        static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        // ---------- the scenes ----------

        Dictionary<string, Scene> BuildScenes()
        {
            var s = new Dictionary<string, Scene>();

            s["globe"] = new Scene
            {
                title = "One method, any hot city",
                caption = () => "The satellites we use pass over every city in the region. The orange cities are already mapped in the app, " +
                                "and any other city can be analysed from this screen.",
                enter = () => Big($"{CityCatalog.All.Count(c => c.Live && !c.Hidden)}", "cities mapped so far"),
            };

            // The app's own flight: archive check, then down to the district. Moves on when it lands.
            s["flyin"] = new Scene { title = "", caption = () => "", settle = 8f };

            s["materials"] = new Scene
            {
                title = "What the city is made of",
                caption = () => "Colour, height and material of every block in Nasr City, from satellites. The EnMAP hyperspectral satellite " +
                                "tells sand from concrete from asphalt, which an ordinary photo cannot.",
                enter = () =>
                {
                    _d.SetMode(ViewMode.Materials);
                    View(38f, 30f, 0.5f, 3f);
                    KeySwatches(_d.MaterialLegend().Where(x => !x.label.Contains("your plan") && !x.label.StartsWith("Shade"))
                        .Select(x => (x.label.Split('(')[0].Trim(), x.color)));
                    Big($"{Blocks.Count():N0}", "blocks of 90 × 90 m");
                },
                settle = 5f,
            };

            s["heat"] = new Scene
            {
                title = "Where the heat is",
                caption = () => "The normal summer picture, the middle value of all clear Landsat passes. From one block to another it differs by up to " +
                                $"{Blocks.Max(M.BaselineLst) - Blocks.Min(M.BaselineLst):0} °C. This is the ground and the roofs, not the air.",
                enter = () =>
                {
                    _d.SetMode(ViewMode.Heat);
                    View(20f, 52f, 0.8f);
                    HeatKey();
                    Big($"{Blocks.Max(M.BaselineLst):0} °C", "hottest block on a typical summer morning");
                },
            };

            s["playback"] = new Scene
            {
                title = "Three summers of satellite passes",
                caption = () => $"{(D.HasScenes ? D.scenePlayback.dates.Length : 0)} clear Landsat mornings, June to August, 2023 to 2025. " +
                                "The same blocks stay hot, pass after pass. Grey means cloud.",
                enter = () =>
                {
                    _d.SetMode(ViewMode.Heat);
                    View(0f, 60f, 0.8f);
                    _sceneShown = -1;
                },
                tick = t =>
                {
                    if (!D.HasScenes) return;
                    int k = (int)(t / 0.4f) % D.scenePlayback.dates.Length;
                    if (k == _sceneShown) return;
                    _sceneShown = k;
                    _d.SetScene(k);
                    if (k == 0) HeatKey();
                    Big($"{D.scenePlayback.districtMedianC[k]:0} °C",
                        DateTime.TryParse(_d.SceneDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)
                            ? day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : _d.SceneDate);
                },
            };

            s["people"] = new Scene
            {
                title = "Where the heat meets people",
                caption = () => "A hot block matters most when people live in it, so we multiply the two. Grey blocks are no hotter than the " +
                                "typical one, or have no residents.",
                enter = () =>
                {
                    _d.SetMode(ViewMode.Risk);
                    View(20f, 48f, 0.72f);
                    RiskKey();
                    Big($"{M.ResidentsAboveTypical(false):N0}", $"of {Blocks.Sum(M.Residents):N0} residents live in hotter blocks");
                },
            };

            // The plan grows block by block, hottest first, and the number falls with it.
            s["plan"] = new Scene
            {
                title = "Act first where it counts",
                enter = () =>
                {
                    _d.SetMode(ViewMode.Risk);
                    View(20f, 44f, 0.66f);
                    RiskKey();
                    // What the lean plan (only the blocks that carry heat exposure) would cost, for the closing line.
                    M.ApplyLeanPlan();
                    _leanBlocks = M.TreatedBlocks();
                    _leanCost = PlanSummary.Of(M, "Lean").CostText;
                    M.ResetAll();
                    _planBlocks = M.TargetedPlanBlocks();   // the plan the slides quote
                    _planDone = 0;
                    _big.color = HudStyle.Good;
                },
                caption = () => "",
                tick = t =>
                {
                    const float wait = 1.6f, seconds = 8f;
                    int due = Mathf.RoundToInt(Mathf.Clamp01((t - wait) / seconds) * _planBlocks.Count);
                    bool first = t <= 0f;
                    if (due > _planDone)
                    {
                        var brush = FindFirstObjectByType<InterventionBrush>();
                        var tool = brush.Tool;
                        int radius = brush.Radius;
                        brush.Radius = 0;
                        for (; _planDone < due; _planDone++)
                            foreach (var kind in M.TargetedMeasures) { brush.Tool = kind; brush.PaintAround(_planBlocks[_planDone], 1f); }
                        brush.Tool = tool;
                        brush.Radius = radius;
                        M.DropUndo();
                    }
                    else if (!first) return;
                    float before = M.TotalExposure(false), after = M.TotalExposure();
                    Big($"−{(before > 0f ? 100f * (before - after) / before : 0f):0}%", $"heat on people, {_planDone} of {Blocks.Count()} blocks treated");
                    if (_planDone < _planBlocks.Count)
                        Words("The app picks the blocks where heat and people meet, and coats roofs, plants street trees and lightens asphalt there.");
                    else
                        Words($"Heat exposure falls from {before:N0} to {after:N0}, and {M.ResidentsInCooledBlocks():N0} residents live in cooler blocks. " +
                              $"The {_leanBlocks} most exposed blocks alone give the same cut, for {_leanCost}.");
                },
                settle = 11.5f,
            };

            s["swipe"] = new Scene
            {
                title = "Before and after",
                caption = () => "Left of the line is today, right is with the plan. Every street can be checked.",
                enter = () =>
                {
                    M.ApplyTargetedPlan();
                    _d.SetMode(ViewMode.Risk);
                    View(20f, 46f, 0.66f);
                    RiskKey();
                    var swipe = FindFirstObjectByType<SwipeView>();
                    swipe.SetLeft(0);
                    swipe.SetDivider(0.97f);
                    swipe.SetMode(SwipeMode.Curtain);
                    var (blocks, before, after, _) = M.TreatedCooling();
                    _big.color = HudStyle.Good;
                    Big($"−{before - after:0.0} °C", $"on average in the {blocks} treated blocks");
                },
                tick = t =>
                {
                    if (_dragged) return;   // the presenter took the line
                    var swipe = FindFirstObjectByType<SwipeView>();
                    if (swipe == null || t > 8f) return;
                    swipe.SetDivider(t < 1f ? 0.97f : t < 5f ? Mathf.Lerp(0.97f, 0.1f, Ease((t - 1f) / 4f)) : Mathf.Lerp(0.1f, 0.5f, Ease((t - 5f) / 2.5f)));
                },
                settle = 8.5f,
            };

            s["future"] = new Scene
            {
                title = "And it is getting hotter",
                caption = () => !D.HasClimate ? "" :
                    $"Around 2045, {D.climate2050.models.Length} climate models put summer days {D.climate2050.deltaMinC:0.0} to {D.climate2050.deltaMaxC:0.0} °C higher. " +
                    $"Days as hot as today's hottest tenth go from {D.climate2050.hotDaysBase:0} to {D.climate2050.hotDaysFuture:0} each summer.",
                enter = () =>
                {
                    _d.SetMode(ViewMode.Risk);
                    View(60f, 40f, 0.7f);
                    RiskKey();
                },
                tick = t =>
                {
                    if (!D.HasClimate) return;
                    // Today first, then the same map in 2045.
                    bool later = t > 2.2f;
                    if (later && !M.Future) M.ClimateShiftC = D.climate2050.deltaC;
                    Big(later ? $"+{D.climate2050.deltaC:0.0} °C" : "today", later ? "summers around 2045" : "");
                },
                leave = () => { if (_d != null) M.ClimateShiftC = 0f; },
                settle = 5f,
            };

            s["planreview"] = new Scene
            {
                title = "A new compound, checked before it is built",
                caption = () => "A developer's plan on an empty site in New Cairo: villas, apartments, a car park and one small park. " +
                                "The app scores it against finished neighbourhoods.",
                enter = () => Compound(false),
                tick = t =>
                {
                    var r = Review?.Result;
                    if (r == null) return;
                    _big.color = HudStyle.Accent;
                    Big($"{Mathf.RoundToInt(r.ScoreAsDrawn * Ease((t - 1f) / 1.5f))}<size=48> / 100</size>", $"heat score: {PlanReview.Verdict(r.ScoreAsDrawn)}");
                },
                leave = () => Review?.Stop(),
                settle = 5f,
            };

            s["planfix"] = new Scene
            {
                title = "The same plan, with our suggestions",
                caption = () => "Cool roofs, street trees, planted open ground and a larger park in the hottest spot. Same homes, less heat. " +
                                "This part of the app is new and still in development.",
                enter = () => Compound(true),
                tick = t =>
                {
                    var r = Review?.Result;
                    if (r == null) return;
                    _big.color = HudStyle.Good;
                    Big($"{Mathf.RoundToInt(Mathf.Lerp(r.ScoreAsDrawn, r.Score, Ease((t - 1f) / 2f)))}<size=48> / 100</size>",
                        $"from {r.ScoreAsDrawn}: {PlanReview.Verdict(r.Score)}");
                },
                leave = () => Review?.Stop(),
                settle = 5f,
            };
            return s;
        }

        void Words(string text)
        {
            if (string.IsNullOrEmpty(Now.caption) && _caption.text != text) _caption.text = text;
        }

        static PlanReview Review => FindFirstObjectByType<PlanReview>();

        void Compound(bool improved)
        {
            var review = Review;
            if (review == null || !review.Available) { Debug.LogError("[Show] Plan Review is not available here"); return; }
            review.Begin();
            review.DrawExample();
            review.ShowHeat(false);
            if (improved)
                foreach (PlanFix f in Enum.GetValues(typeof(PlanFix)))
                    review.GetComponentsInChildren<Button>(true).First(b => b.name == PlanReview.FixPrefix + f).onClick.Invoke();
            var site = review.Model.Site();
            float s = D.blockSize;
            var centre = new Vector3(((float)site.Average(x => x % D.cols) + 0.5f) * s, 0f, ((float)site.Average(x => x / D.cols) + 0.5f) * s);
            View(improved ? 40f : 20f, 40f, 820f / _orbit.StartDistance, 2.4f, centre);
        }
    }
}
