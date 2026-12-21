using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // "Tools" panel (app v1.5), opened from the button left of ASK: select blocks with a lasso
    // (the result cards then count only them), filter blocks by a value, save / open a plan file,
    // and export a PNG or GeoJSON. Each part lives in its own file (PlanTools.*.cs).
    // Built at runtime in the HUD's style, like the plan panel; one panel at a time on the right.
    public partial class PlanTools : MonoBehaviour
    {
        public const string ToggleName = "ToolsToggle", PanelName = "ToolsPanel";
        const float PanelWidth = 360f;

        DistrictView _district;
        PlanDashboard _dash;
        DistrictUI _ui;
        InterventionBrush _brush;
        BlockHighlight _highlight;
        OrbitCamera _camera;
        AssistantPanel _ask;
        KpiDrill _drill;
        GameObject _legend;
        RectTransform _panel;
        Button _toggle;
        TextMeshProUGUI _toggleLabel;

        public bool Open => _panel != null && _panel.gameObject.activeSelf;

        public void Init(DistrictView district, PlanDashboard dash, DistrictUI ui, InterventionBrush brush)
        {
            _district = district;
            _dash = dash;
            _ui = ui;
            _brush = brush;
            _highlight = FindFirstObjectByType<BlockHighlight>();
            _camera = FindFirstObjectByType<OrbitCamera>();
            _ask = GetComponent<AssistantPanel>();
            _drill = GetComponent<KpiDrill>();
            _legend = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == HudStyle.Legend)?.gameObject;
            Build();
            district.Model.Changed += OnModelChanged;
            SetOpen(false);
        }

        void OnDestroy()
        {
            if (_district != null && _district.Model != null) _district.Model.Changed -= OnModelChanged;
        }

        void Build()
        {
            var root = (RectTransform)transform;
            const float top = -16 - 56 - 14 - 112 - 10;   // the PLAN RESULTS / ASK row
            _toggle = _dash.MakeButton(root, ToggleName, L.T("▸  TOOLS"), 12, out _toggleLabel);
            var trt = (RectTransform)_toggle.transform;
            trt.anchorMin = trt.anchorMax = trt.pivot = new Vector2(1, 1);
            trt.anchoredPosition = new Vector2(-16 - 190 - 8 - 96 - 8, top);
            trt.sizeDelta = new Vector2(110, 30);
            _toggle.onClick.AddListener(() => SetOpen(!Open));

            _panel = _dash.Glass(root, PanelName);
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(1, 1);
            _panel.anchoredPosition = new Vector2(-16, top - 30 - 8);
            _panel.sizeDelta = new Vector2(PanelWidth, 0);
            PlanDashboard.Column(_panel.gameObject, new RectOffset(16, 16, 12, 14), 6, fit: true);
            _dash.Section(_panel, L.T("⌜ PLANNING TOOLS ⌝"));
            BuildSelection(_panel);
            BuildFilter(_panel);
            BuildFiles(_panel);
            BuildExport(_panel);

            foreach (var t in new[] { HudStyle.FigurePopup, HudStyle.Tooltip })
                root.Find(t)?.SetAsLastSibling();
        }

        partial void BuildSelection(RectTransform panel);
        partial void BuildFilter(RectTransform panel);
        partial void BuildFiles(RectTransform panel);
        partial void BuildExport(RectTransform panel);
        partial void UpdateSelection();
        partial void UpdateFilter();
        partial void UpdateExport();
        partial void ModelChangedSelection();
        partial void ModelChangedFilter();

        void OnModelChanged()
        {
            ModelChangedSelection();
            ModelChangedFilter();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.R) && !DistrictUI.Typing) SetResidentDots(!ResidentDotsShown);
            UpdateSelection();
            UpdateFilter();
            UpdateExport();
            if (!Open) return;
            // Another panel opened (plan results, ASK, a result card's drill-down): it takes the place.
            if (_dash.Open || (_ask != null && _ask.Open) || (_drill != null && _drill.Shown != KpiDrill.Card.None))
            {
                SetOpen(false);
                return;
            }
            if (_legend != null && _legend.activeSelf) _legend.SetActive(false);
        }

        public void SetOpen(bool open)
        {
            if (open)
            {
                if (_dash.Open) _dash.SetOpen(false);
                if (_ask != null && _ask.Open) _ask.SetOpen(false);
                if (_drill != null && _drill.Shown != KpiDrill.Card.None) _drill.Show(KpiDrill.Card.None);
            }
            _panel.gameObject.SetActive(open);
            if (_legend != null) _legend.SetActive(!open && !_dash.Open && (_ask == null || !_ask.Open));
            _toggleLabel.text = open ? L.T("▾  TOOLS") : L.T("▸  TOOLS");
            _toggle.targetGraphic.color = open ? HudStyle.Accent : HudStyle.Button;
            _toggleLabel.color = open ? HudStyle.AccentText : HudStyle.Text;
            if (open) _panel.SetAsLastSibling();
            foreach (var t in new[] { HudStyle.FigurePopup, HudStyle.Tooltip })
                transform.Find(t)?.SetAsLastSibling();
        }
    }
}
