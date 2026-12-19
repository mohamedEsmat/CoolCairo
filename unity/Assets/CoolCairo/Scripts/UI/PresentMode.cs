using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Present mode (app v1.5): F5 (or Present in TOOLS) hides the panels and tells the district's
    // story in a few steps, one big caption each, with the numbers of this district: surface heat,
    // who is exposed, the targeted plan, before / after, the hottest days, and what the tool is for.
    // → / Space / Page Down next, ← / Page Up back (presentation clickers send these), Esc ends.
    // Ending puts back the plan, view, swipe, camera and panels as they were.
    public class PresentMode : MonoBehaviour
    {
        public const string OverlayName = "PresentOverlay", TitleName = "PresentTitle", CaptionName = "PresentCaption",
                            CounterName = "PresentCounter";

        struct Step
        {
            public string title;
            public Func<string> caption;
            public Action show;
        }

        DistrictView _district;
        PanelFolds _folds;
        SwipeView _swipe;
        OrbitCamera _camera;
        PlanTools _tools;
        RectTransform _overlay;
        TextMeshProUGUI _title, _caption, _counter;
        readonly List<Step> _steps = new List<Step>();

        // What to put back.
        InterventionModel.Snapshot _keepPlan;
        ViewMode _keepMode;
        bool _keepHotDays, _keepHidden;
        SwipeMode _keepSwipe;
        Vector3 _keepTarget;
        float _keepYaw, _keepPitch, _keepDistance;

        public bool Active { get; private set; }
        public int StepIndex { get; private set; }
        public int StepCount => _steps.Count;
        public string Title => _title.text;
        public string Caption => _caption.text;

        public void Init(DistrictView district, TMP_FontAsset font, TMP_FontAsset mono, CanvasScaler hudScaler)
        {
            _district = district;
            _folds = GetComponent<PanelFolds>();
            _swipe = GetComponent<SwipeView>();
            _tools = GetComponent<PlanTools>();
            _camera = FindFirstObjectByType<OrbitCamera>();
            BuildOverlay(font, mono, hudScaler);
            BuildSteps();
            _overlay.gameObject.SetActive(false);
        }

        void BuildOverlay(TMP_FontAsset font, TMP_FontAsset mono, CanvasScaler hudScaler)
        {
            var go = new GameObject(OverlayName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.layer = LayerMask.NameToLayer("UI");
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = hudScaler.GetComponent<Canvas>().sortingOrder + 5;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = hudScaler.uiScaleMode;
            scaler.referenceResolution = hudScaler.referenceResolution;
            scaler.matchWidthOrHeight = hudScaler.matchWidthOrHeight;
            scaler.screenMatchMode = hudScaler.screenMatchMode;
            _overlay = (RectTransform)go.transform;

            // A dark band along the bottom with the caption; the map stays clear above it.
            var band = new GameObject("PresentBand", typeof(RectTransform), typeof(Image));
            band.transform.SetParent(_overlay, false);
            var img = band.GetComponent<Image>();
            img.color = new Color(0.02f, 0.04f, 0.08f, 1f);
            img.raycastTarget = false;
            var brt = (RectTransform)band.transform;
            brt.anchorMin = new Vector2(0, 0);
            brt.anchorMax = new Vector2(1, 0);
            brt.pivot = new Vector2(0.5f, 0);
            brt.sizeDelta = new Vector2(0, 230);
            brt.anchoredPosition = Vector2.zero;
            var line = new GameObject("PresentLine", typeof(RectTransform), typeof(Image));
            line.transform.SetParent(band.transform, false);
            line.GetComponent<Image>().color = HudStyle.ChromeBright;
            var lrt = (RectTransform)line.transform;
            lrt.anchorMin = new Vector2(0, 1);
            lrt.anchorMax = new Vector2(1, 1);
            lrt.sizeDelta = new Vector2(0, 2);

            _title = Text(band.transform, TitleName, font, 44, HudStyle.Text, FontStyles.Bold, new Vector2(80, -34), new Vector2(-80, 60));
            _caption = Text(band.transform, CaptionName, font, 26, HudStyle.Muted, FontStyles.Normal, new Vector2(80, -100), new Vector2(-80, 110));
            _counter = Text(band.transform, CounterName, mono, 16, HudStyle.ChromeBright, FontStyles.Normal, new Vector2(80, -200), new Vector2(-80, 24));
        }

        static TextMeshProUGUI Text(Transform parent, string name, TMP_FontAsset font, float size, Color color, FontStyles style,
                                    Vector2 topLeft, Vector2 rightAndHeight)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = style;
            t.enableWordWrapping = true;
            t.richText = true;
            t.raycastTarget = false;
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0, 1);
            rt.offsetMin = new Vector2(topLeft.x, topLeft.y - rightAndHeight.y);
            rt.offsetMax = new Vector2(rightAndHeight.x, topLeft.y);
            return t;
        }

        void BuildSteps()
        {
            var d = _district.Data;
            var model = _district.Model;
            string place = $"{d.name}{(CityCatalog.CairoSelected ? ", east Cairo" : ", " + d.CityName)}";
            _steps.Add(new Step
            {
                title = $"{place}: surface heat in summer",
                caption = () =>
                {
                    var lst = Enumerable.Range(0, d.BlockCount).Where(model.IsValid).Select(model.BaselineLst).ToList();
                    return $"Each 90 m block coloured by its summer land-surface temperature (median of Landsat 8/9 scenes, 2023–25): " +
                           $"{lst.Min():0} to {lst.Max():0} °C. The typical block is {d.model.heatReferenceC:0.0} °C. Surface, not air, temperature.";
                },
                show = () => { model.ResetAll(); _district.SetHotDays(false); _district.SetMode(ViewMode.Heat); _swipe?.SetMode(SwipeMode.Off); },
            });
            _steps.Add(new Step
            {
                title = "Where the heat meets people",
                caption = () => $"Heat exposure = residents × °C above the typical block: {model.TotalExposure(false):N0} person·°C today. " +
                                $"{model.ResidentsAboveTypical(false):N0} of {Enumerable.Range(0, d.BlockCount).Where(model.IsValid).Sum(model.Residents):N0} " +
                                "residents live in blocks hotter than typical.",
                show = () => { model.ResetAll(); _district.SetHotDays(false); _district.SetMode(ViewMode.Risk); _swipe?.SetMode(SwipeMode.Off); },
            });
            _steps.Add(new Step
            {
                title = "Act first where it counts",
                caption = () =>
                {
                    float before = model.TotalExposure(false), after = model.TotalExposure();
                    float pct = before > 0f ? 100f * (before - after) / before : 0f;
                    return $"Targeted plan, {model.TargetedPlanName} on the riskiest third of blocks: heat exposure " +
                           $"<color=#4CD08A>−{pct:0}%</color> ({before:N0} → {after:N0} person·°C), {model.TreatedBlocks()} blocks, " +
                           $"{model.ResidentsInCooledBlocks():N0} residents in cooled blocks.";
                },
                show = () => { model.ResetAll(); model.ApplyTargetedPlan(); _district.SetHotDays(false); _district.SetMode(ViewMode.Risk); _swipe?.SetMode(SwipeMode.Off); },
            });
            if (_swipe != null)
                _steps.Add(new Step
                {
                    title = "Before and after",
                    caption = () => "Left of the line: today. Right: with the targeted plan. Drag the line to compare any street.",
                    show = () =>
                    {
                        if (!model.HasPlan) model.ApplyTargetedPlan();
                        _district.SetMode(ViewMode.Risk);
                        _swipe.SetMode(SwipeMode.Curtain);
                    },
                });
            if (d.HasHotDays)
                _steps.Add(new Step
                {
                    title = "On the hottest days",
                    caption = () =>
                    {
                        var hot = Enumerable.Range(0, d.BlockCount).Where(model.IsValid).Select(b => d.blocks.lstP95C[b]).ToList();
                        return $"The hottest 5% of clear summer days: blocks reach up to {hot.Max():0} °C, on average " +
                               $"{hot.Average() - Enumerable.Range(0, d.BlockCount).Where(model.IsValid).Average(model.BaselineLst):0.0} °C above a typical day. " +
                               "The plan's cooling, in °C, applies on those days too.";
                    },
                    show = () =>
                    {
                        if (!model.HasPlan) model.ApplyTargetedPlan();
                        _swipe?.SetMode(SwipeMode.Off);
                        _district.SetMode(ViewMode.Heat);
                        _district.SetHotDays(true);
                    },
                });
            _steps.Add(new Step
            {
                title = "For screening, not detailed design",
                caption = () => "90 m block averages from open satellite data (Landsat, Sentinel-2, EnMAP), WorldPop residents and OpenStreetMap. " +
                                "CoolCairo shows where to look first; check a site before you build.",
                show = () => { _swipe?.SetMode(SwipeMode.Off); _district.SetHotDays(false); _district.SetMode(ViewMode.Risk); },
            });
        }

        void Update()
        {
            if (DistrictUI.Typing || ShowMode.Loaded) return;   // F5 belongs to the presentation when one is loaded
            if (!Active)
            {
                if (Input.GetKeyDown(KeyCode.F5)) Begin();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.F5)) End();
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.PageDown)) Next();
            else if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.PageUp)) Back();
        }

        public void Begin()
        {
            if (Active) return;
            var model = _district.Model;
            _keepPlan = model.Capture();
            _keepMode = _district.Mode;
            _keepHotDays = _district.HotDays;
            _keepSwipe = _swipe != null ? _swipe.Mode : SwipeMode.Off;
            _keepHidden = _folds != null && _folds.HudHidden;
            if (_camera != null)
            {
                _keepTarget = _camera.Target;
                _keepYaw = _camera.Yaw;
                _keepPitch = _camera.Pitch;
                _keepDistance = _camera.Distance;
            }
            if (_tools != null && _tools.Open) _tools.SetOpen(false);
            InterventionBrush.Suspended = true;
            _folds?.SetHudHidden(true);
            Active = true;
            _overlay.gameObject.SetActive(true);
            Show(0);
        }

        public void End()
        {
            if (!Active) return;
            Active = false;
            _overlay.gameObject.SetActive(false);
            var model = _district.Model;
            _swipe?.SetMode(_keepSwipe);
            model.Restore(_keepPlan);
            _district.SetHotDays(_keepHotDays);
            _district.SetMode(_keepMode);
            if (_camera != null) _camera.SetView(_keepTarget, _keepYaw, _keepPitch, _keepDistance);
            _folds?.SetHudHidden(_keepHidden);
            InterventionBrush.Suspended = false;
        }

        public void Next() { if (StepIndex < _steps.Count - 1) Show(StepIndex + 1); else End(); }
        public void Back() { if (StepIndex > 0) Show(StepIndex - 1); }

        public void Show(int index)
        {
            StepIndex = Mathf.Clamp(index, 0, _steps.Count - 1);
            var step = _steps[StepIndex];
            step.show();
            _title.text = step.title;
            _caption.text = step.caption();
            _counter.text = $"{StepIndex + 1} / {_steps.Count}    →  next    ←  back    Esc  end";
        }
    }
}
