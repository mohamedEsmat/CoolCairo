using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace CoolCairo
{
    public enum SwipeMode { Off, Curtain, Flip, TwoUp }

    // Before/after on the 3D district, like NASA Earth Observatory's image comparisons:
    //   SWIPE    (a curtain) a divider you drag: left of it the "left side" (today, or a saved plan), right of
    //            it the plan on screen now;
    //   FLIP     the whole view shows one or the other, T (or FLIP again) switches;
    //   2-UP     two views side by side, one camera each, moving together.
    // The district shaders do the split (Swipe.hlsl): this sets _CoolCairoSwipe per camera and
    // tells the district, trees and rings what the left side holds. B cycles the modes.
    [DefaultExecutionOrder(1000)]   // after OrbitCamera: the left camera copies its final pose
    public class SwipeView : MonoBehaviour
    {
        public const string ModeRow = "SwipeModeRow", LeftRow = "SwipeLeftRow";
        public const string ModeButtonPrefix = "Swipe_", LeftButtonPrefix = "SwipeLeft_";
        public const string OverlayName = "SwipeOverlay", LeftLabelName = "SwipeLeftLabel",
                            RightLabelName = "SwipeRightLabel", KnobName = "SwipeKnob";
        public const string LeftCameraName = "SwipeLeftCamera";
        static readonly int SwipeId = Shader.PropertyToID("_CoolCairoSwipe");
        static readonly string[] ModeNames = { "Off", "Swipe", "Flip", "2-Up" };   // swipe = the curtain
        static readonly string[] LeftNames = { "Today", "Plan A", "Plan B" };

        DistrictView _district;
        PlanDashboard _plans;
        TreeLayer _trees;
        TreatmentOverlay _rings;
        Camera _main, _leftCam;
        Rect _mainRect;

        readonly Button[] _modeButtons = new Button[4];
        readonly Button[] _leftButtons = new Button[3];
        GameObject _leftRow;
        RectTransform _overlay, _line, _knob, _leftPill, _rightPill, _blocker;
        TextMeshProUGUI _leftText, _rightText;

        InterventionModel.Snapshot _appliedLeft;
        bool _labelsDirty = true;

        public SwipeMode Mode { get; private set; }
        public int LeftSlot { get; private set; }          // 0 today, 1 plan A, 2 plan B
        public float Divider { get; private set; } = 0.5f; // fraction of the screen width
        public bool ShowingLeft { get; private set; }      // flip mode: the left side fills the view
        public Camera LeftCamera => _leftCam;
        public string LeftLabel => _leftText.text;
        public string RightLabel => _rightText.text;
        public RectTransform LeftPill => _leftPill;
        public RectTransform RightPill => _rightPill;

        // The value the main camera renders with: 0 off, the divider, or above 1 (all left).
        public float ShaderValue => Mode switch
        {
            SwipeMode.Curtain => Divider,
            SwipeMode.Flip => ShowingLeft ? 2f : 0f,
            _ => 0f,
        };

        public void Init(DistrictView district, RectTransform legend, TMP_FontAsset font, CanvasScaler hudScaler)
        {
            _district = district;
            _plans = GetComponent<PlanDashboard>();
            _trees = district.GetComponent<TreeLayer>();
            _rings = FindFirstObjectByType<TreatmentOverlay>();
            _main = Camera.main;
            _mainRect = _main != null ? _main.rect : new Rect(0, 0, 1, 1);

            var template = legend.Find(HudStyle.LegendPalettes).gameObject;
            var modeRow = Row(template, legend, ModeRow, L.T("COMPARE"), ModeNames, ModeButtonPrefix, _modeButtons);
            for (int k = 0; k < 4; k++) { var m = (SwipeMode)k; _modeButtons[k].onClick.AddListener(() => PressMode(m)); }
            modeRow.SetActive(true);
            _leftRow = Row(template, legend, LeftRow, L.T("LEFT SIDE"), LeftNames, LeftButtonPrefix, _leftButtons);
            for (int k = 0; k < 3; k++) { int s = k; _leftButtons[k].onClick.AddListener(() => SetLeft(s)); }

            BuildOverlay(font, hudScaler);
            district.Model.Changed += MarkLabels;
            Shader.SetGlobalFloat(SwipeId, 0f);
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            Apply();
        }

        void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            Shader.SetGlobalFloat(SwipeId, 0f);
            if (_district != null && _district.Model != null) _district.Model.Changed -= MarkLabels;
            if (_main != null) _main.rect = _mainRect;
            if (_leftCam != null) Destroy(_leftCam.gameObject);
            if (_overlay != null) Destroy(_overlay.gameObject);
        }

        void MarkLabels() => _labelsDirty = true;

        // ---------- the controls ----------

        // A copy of the colour-scheme row with its own label and buttons, at the end of the colour key.
        static GameObject Row(GameObject template, RectTransform legend, string name, string label,
                              string[] names, string prefix, Button[] into)
        {
            var row = Instantiate(template, legend);
            row.name = name;
            row.transform.SetAsLastSibling();
            row.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel").text = label;
            var buttons = row.GetComponentsInChildren<Button>(true).ToList();
            while (buttons.Count < names.Length) buttons.Add(Instantiate(buttons[0], row.transform));
            for (int k = 0; k < buttons.Count; k++)
            {
                if (k >= names.Length) { Destroy(buttons[k].gameObject); continue; }
                var b = buttons[k];
                b.name = prefix + names[k].Replace(" ", "").Replace("-", "");
                b.onClick.RemoveAllListeners();
                b.GetComponentInChildren<TextMeshProUGUI>().text = L.T(names[k]);   // ModeNames / LeftNames
                into[k] = b;
            }
            return row;
        }

        // FLIP pressed again switches sides, like T.
        void PressMode(SwipeMode m)
        {
            if (m == SwipeMode.Flip && Mode == SwipeMode.Flip) Flip();
            else SetMode(m);
        }

        public void SetMode(SwipeMode mode)
        {
            if (mode == Mode) return;
            Mode = mode;
            ShowingLeft = mode == SwipeMode.Flip;   // flip starts on the left side: the "before"
            Apply();
        }

        public void Cycle() => SetMode((SwipeMode)(((int)Mode + 1) % 4));

        public void Flip()
        {
            if (Mode != SwipeMode.Flip) return;
            ShowingLeft = !ShowingLeft;
            _labelsDirty = true;
        }

        public void SetLeft(int slot)
        {
            if (slot > 0 && Saved(slot) == null) return;
            LeftSlot = slot;
            Apply();
        }

        public void SetDivider(float fraction)
        {
            Divider = Mathf.Clamp(fraction, 0.02f, 0.98f);
            Place();
        }

        InterventionModel.Snapshot Saved(int slot) => slot == 0 || _plans == null ? null : _plans.SavedPlan(slot - 1);

        // Tell the district, trees and rings what the left side shows; set up 2-up's cameras.
        void Apply()
        {
            if (LeftSlot > 0 && Saved(LeftSlot) == null) LeftSlot = 0;
            bool on = Mode != SwipeMode.Off;
            var left = on ? Saved(LeftSlot) : null;
            _appliedLeft = left;
            _district.SetSwipe(on, left);
            if (_trees != null) _trees.SetLeft(on ? left : null);
            if (_rings != null) _rings.SetLeft(on, left);
            SetTwoUp(Mode == SwipeMode.TwoUp);
            _leftRow.SetActive(on);
            for (int k = 0; k < 4; k++) DistrictUI.Highlight(_modeButtons[k], k == (int)Mode);
            _labelsDirty = true;
            Place();
        }

        void SetTwoUp(bool on)
        {
            if (_main == null) return;
            if (on && _leftCam == null)
            {
                var go = new GameObject(LeftCameraName);
                _leftCam = go.AddComponent<Camera>();
                _leftCam.CopyFrom(_main);
                _leftCam.depth = _main.depth - 1;
                var src = _main.GetUniversalAdditionalCameraData();
                var dst = _leftCam.GetUniversalAdditionalCameraData();
                dst.renderPostProcessing = src.renderPostProcessing;
                dst.antialiasing = src.antialiasing;
                dst.renderShadows = src.renderShadows;
            }
            if (_leftCam != null) _leftCam.gameObject.SetActive(on);
            _main.rect = on ? new Rect(0.5f, 0, 0.5f, 1) : _mainRect;
            if (on)
            {
                _leftCam.rect = new Rect(0, 0, 0.5f, 1);
                SyncLeftCamera();
            }
        }

        void SyncLeftCamera()
        {
            if (_leftCam == null || _main == null) return;
            _leftCam.transform.SetPositionAndRotation(_main.transform.position, _main.transform.rotation);
            _leftCam.fieldOfView = _main.fieldOfView;
            _leftCam.nearClipPlane = _main.nearClipPlane;
            _leftCam.farClipPlane = _main.farClipPlane;
        }

        // Each camera renders with its own value: 2-up's left camera all left, the main camera the
        // divider (or none). Queued in the camera's own commands, so the two never mix.
        void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            float v;
            if (cam == _leftCam) { SyncLeftCamera(); v = 2f; }
            else if (cam == _main) v = ShaderValue;
            else v = 0f;
            var cmd = CommandBufferPool.Get("CoolCairo swipe");
            cmd.SetGlobalFloat(SwipeId, v);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }

        void Update()
        {
            var sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            bool typing = sel != null && sel.GetComponent<TMP_InputField>() != null;
            if (!typing)
            {
                if (Input.GetKeyDown(KeyCode.B)) Cycle();
                if (Input.GetKeyDown(KeyCode.T)) Flip();
            }
            // A plan saved again (or for the first time) while it is on the left: show the new one.
            if (Mode != SwipeMode.Off && Saved(LeftSlot) != _appliedLeft) Apply();
            for (int k = 1; k < 3; k++) _leftButtons[k].interactable = Saved(k) != null;
            for (int k = 0; k < 3; k++) DistrictUI.Highlight(_leftButtons[k], k == LeftSlot);
            Shader.SetGlobalFloat(SwipeId, ShaderValue);   // read back by the self-test; cameras set their own
            if (_labelsDirty) RefreshLabels();
            if (Mode == SwipeMode.TwoUp) SyncLeftCamera();
        }

        // ---------- the divider and the labels (own canvas, under the HUD; stays when H hides it) ----------

        void BuildOverlay(TMP_FontAsset font, CanvasScaler hudScaler)
        {
            var go = new GameObject(OverlayName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.layer = LayerMask.NameToLayer("UI");
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var hudCanvas = hudScaler.GetComponent<Canvas>();
            canvas.sortingOrder = hudCanvas.sortingOrder - 1;   // every panel draws over the divider
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = hudScaler.uiScaleMode;
            scaler.referenceResolution = hudScaler.referenceResolution;
            scaler.matchWidthOrHeight = hudScaler.matchWidthOrHeight;
            scaler.screenMatchMode = hudScaler.screenMatchMode;
            _overlay = (RectTransform)go.transform;

            // 2-up: the left view is only for looking; no painting through to the right camera's blocks.
            _blocker = Img("SwipeTwoUpBlocker", new Color(0, 0, 0, 0)).rectTransform;
            _blocker.anchorMin = Vector2.zero;
            _blocker.anchorMax = new Vector2(0.5f, 1);
            _blocker.offsetMin = _blocker.offsetMax = Vector2.zero;

            // The divider: a dark-edged bright line, easy to see on any colour, with a wide grab strip.
            _line = Img("SwipeLine", new Color(0, 0, 0, 0)).rectTransform;
            _line.sizeDelta = new Vector2(14, 0);
            var edge = Img("Edge", new Color(0, 0, 0, 0.55f), _line).rectTransform;
            edge.anchorMin = new Vector2(0.5f, 0); edge.anchorMax = new Vector2(0.5f, 1);
            edge.sizeDelta = new Vector2(4, 0);
            edge.GetComponent<Image>().raycastTarget = false;
            var core = Img("Core", HudStyle.ChromeBright, _line).rectTransform;
            core.anchorMin = new Vector2(0.5f, 0); core.anchorMax = new Vector2(0.5f, 1);
            core.sizeDelta = new Vector2(2, 0);
            core.GetComponent<Image>().raycastTarget = false;
            Draggable(_line.gameObject);

            _knob = Img(KnobName, HudStyle.GlassSolid).rectTransform;
            _knob.sizeDelta = new Vector2(34, 34);
            _knob.gameObject.AddComponent<Outline>().effectColor = HudStyle.ChromeBright;
            var arrows = Text("Arrows", font, _knob, 15, TextAlignmentOptions.Center);
            arrows.text = "< >";
            arrows.color = HudStyle.ChromeBright;
            Draggable(_knob.gameObject);

            _leftPill = Pill(LeftLabelName, font, out _leftText);
            _rightPill = Pill(RightLabelName, font, out _rightText);
        }

        Image Img(string name, Color color, Transform parent = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent != null ? parent : _overlay, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            return img;
        }

        static TextMeshProUGUI Text(string name, TMP_FontAsset font, Transform parent, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.alignment = align;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.richText = true;
            return t;
        }

        // A name tag: glass with a bright outline, sized to its text.
        RectTransform Pill(string name, TMP_FontAsset font, out TextMeshProUGUI text)
        {
            var img = Img(name, HudStyle.GlassSolid);
            img.raycastTarget = false;
            img.gameObject.AddComponent<Outline>().effectColor = HudStyle.Chrome;
            var layout = img.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 6, 6);
            layout.childControlWidth = layout.childControlHeight = true;
            var fit = img.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            text = Text("Text", font, img.transform, 13, TextAlignmentOptions.Center);
            text.color = HudStyle.Text;
            return img.rectTransform;
        }

        void Draggable(GameObject go)
        {
            var trigger = go.AddComponent<EventTrigger>();
            foreach (var type in new[] { EventTriggerType.BeginDrag, EventTriggerType.Drag, EventTriggerType.PointerDown })
            {
                var entry = new EventTrigger.Entry { eventID = type };
                entry.callback.AddListener(e => SetDivider(((PointerEventData)e).position.x / Screen.width));
                trigger.triggers.Add(entry);
            }
        }

        void Place()
        {
            if (_overlay == null) return;
            bool curtain = Mode == SwipeMode.Curtain, twoUp = Mode == SwipeMode.TwoUp, flip = Mode == SwipeMode.Flip;
            float x = twoUp ? 0.5f : Divider;
            _blocker.gameObject.SetActive(twoUp);
            _line.gameObject.SetActive(curtain || twoUp);
            _line.anchorMin = new Vector2(x, 0);
            _line.anchorMax = new Vector2(x, 1);
            _line.anchoredPosition = Vector2.zero;
            _line.GetComponent<Image>().raycastTarget = curtain;
            _knob.gameObject.SetActive(curtain);
            _knob.anchorMin = _knob.anchorMax = new Vector2(x, 0.5f);
            _knob.anchoredPosition = Vector2.zero;
            _leftPill.gameObject.SetActive(Mode != SwipeMode.Off && (!flip || ShowingLeft));
            _rightPill.gameObject.SetActive(Mode != SwipeMode.Off && (!flip || !ShowingLeft));
            // Mid-screen, each name on its own side of the divider (the panels cover the edges);
            // flip shows one name in the middle.
            if (flip)
            {
                Anchor(_leftPill, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero);
                Anchor(_rightPill, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero);
            }
            else
            {
                Anchor(_leftPill, new Vector2(x, 0.5f), new Vector2(1, 0.5f), new Vector2(-30, 0));
                Anchor(_rightPill, new Vector2(x, 0.5f), new Vector2(0, 0.5f), new Vector2(30, 0));
            }
        }

        static void Anchor(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
        }

        // Each side's name and its heat exposure against today.
        void RefreshLabels()
        {
            _labelsDirty = false;
            var m = _district.Model;
            float today = m.TotalExposure(false);
            string Sub(float after) => today > 0f && today - after > 0.005f * today
                ? L.F($"heat exposure −{100f * (today - after) / today:0}%")
                : L.T("heat exposure as measured");
            string flipHint = Mode == SwipeMode.Flip ? L.T("  ·  T flips") : "";
            float leftAfter = LeftSlot == 0 ? today : LeftSlot == 1 ? _plans.SavedA.ExposureAfter : _plans.SavedB.ExposureAfter;
            _leftText.text = $"<b>{L.T(LeftNames[LeftSlot]).ToUpperInvariant()}</b>{flipHint}\n<size=80%><color=#A9B8CC>{Sub(leftAfter)}</color></size>";
            _rightText.text = L.F($"<b>YOUR PLAN</b>{flipHint}\n<size=80%><color=#A9B8CC>{Sub(m.TotalExposure())}</color></size>");
            Place();
        }
    }
}
