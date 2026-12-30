using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Clean map + slim dock (app v1.6): a narrow column of buttons on the left edge opens one panel
    // at a time next to it (VIEW, PAINT, TOOLS, ASK, PLAN). The map starts clear: top bar,
    // result cards and colour key only. A panel opened any other way (P, L, a click on a result)
    // still closes the others.
    public class GameDock : MonoBehaviour
    {
        public enum Panel { View, Paint, Tools, Ask, Plan }
        public const string DockName = "SlimDock", ButtonPrefix = "Dock_";
        static readonly string[] Labels = { L.T("VIEW"), L.T("PAINT"), L.T("TOOLS"), L.T("ASK"), L.T("PLAN") };
        static readonly string[] Hints = { L.T("layers"), L.T("measures"), L.T("lasso · files"), L.T("questions"), L.T("results") };
        const float Left = 16f, Top = -16f - 56f - 14f, Width = 78f, Gap = 10f;
        public const float PanelX = Left + Width + Gap;

        PlanDashboard _dash;
        PlanTools _tools;
        AssistantPanel _ask;
        KpiDrill _drill;
        GameObject _sidebar, _paint, _legend;
        readonly Dictionary<Panel, Button> _buttons = new Dictionary<Panel, Button>();
        readonly Dictionary<Panel, bool> _was = new Dictionary<Panel, bool>();

        public Panel? Shown { get; private set; }

        // What dragging with the left mouse does; M switches it, opening PAINT chooses painting.
        public const string DragName = "DragMode";
        Button _drag;
        TextMeshProUGUI _dragLabel;
        string _dragShown;
        PlanReview _review;

        // Camera presets under the panel buttons; keys 1 / 2 / 3.
        public const string CameraPrefix = "Cam_";
        static readonly string[] CamLabels = { L.T("3D"), L.T("TOP"), L.T("LOW") };
        readonly Dictionary<OrbitCamera.Preset, TextMeshProUGUI> _camLabels = new Dictionary<OrbitCamera.Preset, TextMeshProUGUI>();
        OrbitCamera _orbit;
        OrbitCamera.Preset? _camShown = (OrbitCamera.Preset)(-1);

        public void Init(PlanDashboard dash, PanelFolds folds)
        {
            _dash = dash;
            _tools = GetComponent<PlanTools>();
            _ask = GetComponent<AssistantPanel>();
            _drill = GetComponent<KpiDrill>();
            _sidebar = Child(HudStyle.Sidebar);
            _paint = Child(HudStyle.Dock);
            _legend = Child(HudStyle.Legend);

            BuildDock();
            // Every panel opens next to the dock, top-left.
            foreach (var name in new[] { HudStyle.Sidebar, PlanTools.PanelName, AssistantPanel.PanelName, PlanDashboard.PanelName })
                PlaceLeft(Child(name).GetComponent<RectTransform>());
            // PAINT is wide: it opens along the bottom, clear of the result cards.
            var paint = _paint.GetComponent<RectTransform>();
            paint.anchorMin = paint.anchorMax = paint.pivot = new Vector2(0, 0);
            paint.anchoredPosition = new Vector2(PanelX, 16 + 30 + 12);
            _dash.AddRoofPaint(_paint.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == HudStyle.ToolHint).transform.parent);
            FoldLegendOptions();
            // The old toggles and the two folds the dock replaces.
            folds.ClearMovers();
            foreach (var name in new[] { PlanTools.ToggleName, AssistantPanel.ToggleName, PlanDashboard.ToggleName,
                                         PanelFolds.ViewFold, PanelFolds.ToolsFold })
                Child(name)?.SetActive(false);
            folds.Set(PanelFolds.ViewFold, false, save: false);
            folds.Set(PanelFolds.ToolsFold, false, save: false);
            // The ticker starts hidden until someone chooses to show it (menu or DOWNLINK tag).
            if (PanelFolds.Unsaved(PanelFolds.TickerFold)) folds.Set(PanelFolds.TickerFold, true, save: false);

            foreach (Panel p in System.Enum.GetValues(typeof(Panel))) SetPanel(p, false);
            foreach (Panel p in System.Enum.GetValues(typeof(Panel))) _was[p] = false;
            Shown = null;
            Highlight();
        }

        GameObject Child(string name) =>
            GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name && t.parent == transform)?.gameObject ??
            GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name)?.gameObject;

        static void PlaceLeft(RectTransform rt)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(PanelX, Top);
        }

        void BuildDock()
        {
            var dock = _dash.Glass(transform, DockName);
            dock.anchorMin = dock.anchorMax = dock.pivot = new Vector2(0, 1);
            dock.anchoredPosition = new Vector2(Left, Top);
            dock.sizeDelta = new Vector2(Width, 0);
            PlanDashboard.Column(dock.gameObject, new RectOffset(6, 6, 8, 8), 6, fit: true);
            foreach (Panel p in System.Enum.GetValues(typeof(Panel)))
            {
                var b = _dash.MakeButton(dock, ButtonPrefix + p, $"{Labels[(int)p]}\n<size=74%><alpha=#B8>{Hints[(int)p]}</size>",
                                         13, out var label);
                label.fontStyle = FontStyles.Normal;
                label.lineSpacing = -6;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.rectTransform.offsetMin = new Vector2(2, 0);
                label.rectTransform.offsetMax = new Vector2(-2, 0);
                PlanDashboard.Fixed(b.gameObject, -1, 52);
                var panel = p;
                b.onClick.AddListener(() => Toggle(panel));
                _buttons[p] = b;
            }

            _orbit = FindAnyObjectByType<OrbitCamera>();
            if (_orbit == null) return;
            var present = GetComponent<PresentMode>();
            var spot = GetComponent<SpotCheck>();
            _review = GetComponent<PlanReview>();
            _orbit.DragBlocked = () => (_tools != null && _tools.LassoArmed) || (present != null && present.Active) ||
                                       (spot != null && spot.Running);
            var dragHead = _dash.Label(dock, "DragHead", L.T("MOUSE DRAG"), 9, HudStyle.Muted);
            dragHead.alignment = TextAlignmentOptions.Center;
            PlanDashboard.Fixed(dragHead.gameObject, -1, 14);
            _drag = _dash.MakeButton(dock, DragName, "", 11, out _dragLabel);
            _dragLabel.textWrappingMode = TextWrappingModes.Normal;
            _dragLabel.characterSpacing = 0;
            _dragLabel.rectTransform.offsetMin = new Vector2(2, 0);
            _dragLabel.rectTransform.offsetMax = new Vector2(-2, 0);
            PlanDashboard.Fixed(_drag.gameObject, -1, 38);
            _drag.onClick.AddListener(() => OrbitCamera.DragMoves = !OrbitCamera.DragMoves);
            var head = _dash.Label(dock, "CameraHead", L.T("VIEW FROM"), 9, HudStyle.Muted);
            head.alignment = TextAlignmentOptions.Center;
            PlanDashboard.Fixed(head.gameObject, -1, 14);
            foreach (OrbitCamera.Preset preset in System.Enum.GetValues(typeof(OrbitCamera.Preset)))
            {
                var b = _dash.MakeButton(dock, CameraPrefix + preset, $"{CamLabels[(int)preset]} <size=74%><alpha=#88>{(int)preset + 1}</size>",
                                         11, out var label);
                PlanDashboard.Fixed(b.gameObject, -1, 26);
                var p = preset;
                b.onClick.AddListener(() => _orbit.GoTo(p));
                _camLabels[preset] = label;
            }
        }

        // The colour key's option rows (data, roof coat, tree age, colours, days, compare) fold
        // under MORE OPTIONS, so the key itself is small. TIME (morning / night) and LAYER (materials,
        // Tanager, land cover, ...) stay in sight: each shows in one view only.
        public const string OptionsToggle = "LegendOptionsToggle", OptionsBox = "LegendOptions";
        GameObject _options;
        TextMeshProUGUI _optionsLabel;
        // The self-test checks the option rows in every view, so it starts with them unfolded.
        public static bool OptionsOpenAtStart;
        public bool OptionsOpen => _options != null && _options.activeSelf;

        void FoldLegendOptions()
        {
            if (_legend == null) return;
            var rows = _legend.GetComponentsInChildren<TextMeshProUGUI>(true).Where(t => t.name == "PaletteLabel")
                              .Select(t => t.transform.parent).Distinct().ToList();
            var pinned = rows.Where(r => r.name == DistrictUI.TimeRow || r.name == DistrictUI.LayerRow || r.name == DistrictUI.LayerRow2).ToList();
            rows.RemoveAll(pinned.Contains);
            if (rows.Count == 0) return;
            var parent = rows[0].parent;
            int at = rows.Min(r => r.GetSiblingIndex());
            var toggle = _dash.MakeButton(parent, OptionsToggle, "", 10, out _optionsLabel);
            PlanDashboard.Fixed(toggle.gameObject, -1, 24);
            toggle.transform.SetSiblingIndex(at);
            foreach (var row in pinned) row.SetSiblingIndex(toggle.transform.GetSiblingIndex());
            // A row below the toggle moving up shifts it down; one above leaves it just after the row.
            if (pinned.Count > 0) toggle.transform.SetSiblingIndex(pinned.Max(r => r.GetSiblingIndex()) + 1);
            at = toggle.transform.GetSiblingIndex();
            var box = new GameObject(OptionsBox, typeof(RectTransform));
            box.transform.SetParent(parent, false);
            box.transform.SetSiblingIndex(at + 1);
            var spacing = parent.GetComponent<VerticalLayoutGroup>();
            PlanDashboard.Column(box, new RectOffset(0, 0, 0, 0), spacing != null ? spacing.spacing : 6, fit: false);
            foreach (var row in rows.Where(r => r.parent == parent).OrderBy(r => r.GetSiblingIndex()))
                row.SetParent(box.transform, false);
            _options = box;
            toggle.onClick.AddListener(() => SetOptions(!OptionsOpen));
            SetOptions(OptionsOpenAtStart);
        }

        public void SetOptions(bool open)
        {
            if (_options == null) return;
            _options.SetActive(open);
            _optionsLabel.text = open ? L.T("FEWER OPTIONS  ▾") : L.T("MORE OPTIONS  ▸");
        }

        public void Toggle(Panel p) => Show(Shown == p ? (Panel?)null : p);

        public void Show(Panel? p)
        {
            foreach (Panel q in System.Enum.GetValues(typeof(Panel)))
                if (q != p && IsOpen(q)) SetPanel(q, false);
            if (p.HasValue && !IsOpen(p.Value)) SetPanel(p.Value, true);
            Sync();
        }

        public bool IsOpen(Panel p) => p switch
        {
            Panel.View => _sidebar.activeSelf,
            Panel.Paint => _paint.activeSelf,
            Panel.Tools => _tools != null && _tools.Open,
            Panel.Ask => _ask != null && _ask.Open,
            _ => _dash.Open,
        };

        void SetPanel(Panel p, bool open)
        {
            switch (p)
            {
                case Panel.View: _sidebar.SetActive(open); break;
                case Panel.Paint: _paint.SetActive(open); break;
                case Panel.Tools: if (_tools != null && _tools.Open != open) _tools.SetOpen(open); break;
                case Panel.Ask: if (_ask != null && _ask.Open != open) _ask.SetOpen(open); break;
                default: if (_dash.Open != open) _dash.SetOpen(open); break;
            }
        }

        // A panel opened some other way (P, L, a result click) closes the rest; the colour key
        // stays, as no dock panel covers it now.
        void Update()
        {
            Sync();
            if (_orbit == null) return;
            string does = OrbitCamera.DragMoves ? L.T("MOVE MAP") : _review != null && _review.Running ? L.T("DRAW") : L.T("PAINT");
            if (_dragShown != does)
            {
                _dragShown = does;
                _dragLabel.text = L.F($"{does}\n<size=80%><alpha=#B8>M: switch</size>");
                _dash.Tab(_drag, !OrbitCamera.DragMoves);
            }
            if (!DistrictUI.Typing)
            {
                if (Input.GetKeyDown(KeyCode.M)) OrbitCamera.DragMoves = !OrbitCamera.DragMoves;
                if (Input.GetKeyDown(KeyCode.Alpha1)) _orbit.GoTo(OrbitCamera.Preset.Overview);
                if (Input.GetKeyDown(KeyCode.Alpha2)) _orbit.GoTo(OrbitCamera.Preset.Top);
                if (Input.GetKeyDown(KeyCode.Alpha3)) _orbit.GoTo(OrbitCamera.Preset.Low);
            }
            if (_orbit.Current == _camShown) return;
            _camShown = _orbit.Current;
            foreach (var kv in _camLabels) kv.Value.color = kv.Key == _camShown ? HudStyle.Accent : HudStyle.Text;
        }

        void Sync()
        {
            Panel? opened = null;
            foreach (Panel p in System.Enum.GetValues(typeof(Panel)))
            {
                bool now = IsOpen(p);
                if (now && !_was[p]) opened = p;
                _was[p] = now;
            }
            if (opened.HasValue)
                foreach (Panel q in System.Enum.GetValues(typeof(Panel)))
                    if (q != opened.Value && IsOpen(q)) { SetPanel(q, false); _was[q] = false; }
            var open = System.Enum.GetValues(typeof(Panel)).Cast<Panel>().Where(IsOpen).ToList();
            Panel? shown = open.Count > 0 ? open[0] : (Panel?)null;
            if (shown != Shown)
            {
                // PAINT open: the mouse paints. Closed again: it moves the map.
                if (shown == Panel.Paint) OrbitCamera.DragMoves = false;
                else if (Shown == Panel.Paint) OrbitCamera.DragMoves = true;
                Shown = shown;
                Highlight();
            }
            bool drill = _drill != null && _drill.Shown != KpiDrill.Card.None;
            if (_legend != null && !drill && !_legend.activeSelf) _legend.SetActive(true);
        }

        void Highlight()
        {
            foreach (var kv in _buttons) _dash.Tab(kv.Value, kv.Key == Shown);
        }
    }
}
