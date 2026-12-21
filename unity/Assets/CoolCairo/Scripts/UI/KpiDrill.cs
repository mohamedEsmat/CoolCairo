using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Click a result card to see what drives it (app v1.5): the formula in words, the blocks'
    // values as a histogram (today grey, with the plan green), the five blocks that weigh most
    // (click one to fly there), and the blocks behind the number outlined in 3D.
    // Click the card again, × or Esc closes it.
    public class KpiDrill : MonoBehaviour
    {
        public enum Card { None = -1, Temperature, Exposure, Residents }
        public const string PanelName = "KpiDrill", CloseName = "KpiDrillClose", RowPrefix = "KpiDrillRow_";
        public static readonly string[] CardNames = { HudStyle.KpiDelta, HudStyle.KpiExposure, HudStyle.KpiResidents };

        DistrictView _district;
        PlanDashboard _dash;
        BlockHighlight _highlight;
        GameObject _legend;
        RectTransform _panel;
        TextMeshProUGUI _title, _formula, _axis, _caption;
        Histogram _hist;
        readonly List<(Button button, TextMeshProUGUI text)> _rows = new List<(Button, TextMeshProUGUI)>();
        readonly List<int> _rowBlocks = new List<int>();
        public Card Shown { get; private set; } = Card.None;
        public IReadOnlyList<int> MarkedBlocks => _marked;
        public IReadOnlyList<int> TopBlocks => _rowBlocks;
        public Histogram Chart => _hist;
        public string FormulaText => _formula.text;
        readonly List<int> _marked = new List<int>();
        static readonly Color MarkColor = new Color(1f, 0.85f, 0.3f);

        public void Init(DistrictView district, PlanDashboard dash)
        {
            _district = district;
            _dash = dash;
            _highlight = FindFirstObjectByType<BlockHighlight>();
            _legend = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == HudStyle.Legend)?.gameObject;
            for (int k = 0; k < CardNames.Length; k++)
            {
                var card = GetComponentsInChildren<RectTransform>(true).First(t => t.name == CardNames[k]);
                var b = card.gameObject.AddComponent<Button>();
                b.transition = Selectable.Transition.None;
                b.targetGraphic = card.GetComponent<Image>();
                var which = (Card)k;
                b.onClick.AddListener(() => Show(Shown == which ? Card.None : which));
            }
            Build();
            district.Model.Changed += Refresh;
            Show(Card.None);
        }

        void OnDestroy()
        {
            if (_district != null && _district.Model != null) _district.Model.Changed -= Refresh;
        }

        void Build()
        {
            var root = (RectTransform)transform;
            _panel = _dash.Glass(root, PanelName);
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(1, 1);
            // The plan panel's place, under the PLAN RESULTS / ASK row (it closes the others).
            _panel.anchoredPosition = new Vector2(-16, -16 - 56 - 14 - 112 - 10 - 30 - 8);
            _panel.sizeDelta = new Vector2(420, 0);
            PlanDashboard.Column(_panel.gameObject, new RectOffset(16, 16, 12, 14), 6, fit: true);
            var head = PlanDashboard.Row(_panel, "KpiDrillHead", 20, 6);
            _title = _dash.Label(head, "KpiDrillTitle", "", 11, HudStyle.ChromeBright, mono: true, bold: true);
            _title.characterSpacing = 2;
            PlanDashboard.Flex(_title.gameObject);
            var close = _dash.MakeButton(head, CloseName, "×", 12, out _);
            PlanDashboard.Fixed(close.gameObject, 26, 20);
            close.onClick.AddListener(() => Show(Card.None));
            _formula = _dash.Label(_panel, "KpiDrillFormula", "", 11, HudStyle.Text, wrap: true);
            _hist = new Histogram(_panel, "KpiDrillHistogram", 70, _panel.GetComponent<Image>().sprite);
            _axis = _dash.Label(_panel, "KpiDrillAxis", "", 10, HudStyle.Muted, mono: true);
            _caption = _dash.Label(_panel, "KpiDrillCaption", "", 10, HudStyle.Muted, wrap: true);
            _dash.Section(_panel, L.T("WEIGH MOST · CLICK TO FLY THERE"));
            for (int i = 0; i < 5; i++)
            {
                int row = i;
                var b = _dash.MakeButton(_panel, RowPrefix + i, "", 10, out var text);
                text.fontStyle = FontStyles.Normal;
                text.alignment = TextAlignmentOptions.MidlineLeft;
                text.characterSpacing = 0;
                PlanDashboard.Fixed(b.gameObject, -1, 22);
                b.onClick.AddListener(() => { if (row < _rowBlocks.Count) _dash.FlyTo(_rowBlocks[row]); });
                _rows.Add((b, text));
            }
        }

        void Update()
        {
            if (Shown == Card.None) return;
            if (Input.GetKeyDown(KeyCode.Escape) && !DistrictUI.Typing) { Show(Card.None); return; }
            // Another panel opened (plan results, ASK, tools): it takes the place.
            if (_dash.Open || OtherPanelOpen()) { Show(Card.None); return; }
            if (_legend != null && _legend.activeSelf) _legend.SetActive(false);   // the panel sits over the colour key
        }

        bool OtherPanelOpen() =>
            GetComponentsInChildren<RectTransform>(false).Any(t => t.name == AssistantPanel.PanelName || t.name == "ToolsPanel");

        public void Show(Card card)
        {
            if (card != Card.None)
            {
                if (_dash.Open) _dash.SetOpen(false);
                FindFirstObjectByType<AssistantPanel>()?.SetOpen(false);
                var tools = GetComponent<PlanTools>();
                if (tools != null && tools.Open) tools.SetOpen(false);
            }
            Shown = card;
            _panel.gameObject.SetActive(card != Card.None);
            if (card == Card.None)
            {
                if (_marked.Count > 0) _highlight?.Mark(null, MarkColor);
                _marked.Clear();
                if (_legend != null && !_dash.Open && !OtherPanelOpen()) _legend.SetActive(true);
                return;
            }
            _panel.SetAsLastSibling();
            Refresh();
        }

        void Refresh()
        {
            if (Shown == Card.None) return;
            var model = _district.Model;
            var d = _district.Data;
            var valid = Enumerable.Range(0, d.BlockCount).Where(model.IsValid).ToList();
            float reference = d.model.heatReferenceC;
            bool plan = valid.Any(b => model.DeltaLst(b) < -0.01f);
            _marked.Clear();
            _rowBlocks.Clear();
            string Row(int b, string v) => $"<color=#4FD6FF>R{b / d.cols:00}·C{b % d.cols:00}</color>   {v}";
            var rows = new List<string>();
            switch (Shown)
            {
                case Card.Temperature:
                {
                    _title.text = L.T("⌜ SURFACE TEMPERATURE · WHAT DRIVES IT ⌝");
                    _formula.text = plan
                        ? L.T("<b>Treated blocks, before → after.</b> Each block's land surface temperature (Landsat, median of the clear summer scenes) minus the cooling of the measures painted there. The district mean also counts every untreated block.")
                        : L.F($"<b>Mean of {valid.Count} blocks'</b> land surface temperature (Landsat 8/9, ~10:30, median of the clear summer scenes 2023–25). Surface, not air, temperature.");
                    _hist.Show(valid.Select(model.BaselineLst).ToList(), plan ? valid.Select(model.Lst).ToList() : null);
                    _axis.text = L.F($"{_hist.Min:0.0} °C {new string(' ', 44)} {_hist.Max:0.0} °C");
                    var hottest = valid.OrderByDescending(model.Lst).ToList();
                    _marked.AddRange(plan ? valid.Where(b => model.DeltaLst(b) < -0.01f) : hottest.Take(Mathf.Max(1, valid.Count / 10)));
                    _caption.text = plan
                        ? L.F($"Grey: block surface temperatures today; green: with the plan. Outlined: the {_marked.Count} treated blocks.")
                        : L.F($"Blocks per temperature step. Outlined: the hottest tenth ({_marked.Count} blocks), at or above {model.Lst(hottest[_marked.Count - 1]):0.0} °C.");
                    var top = plan ? valid.OrderBy(model.DeltaLst).Take(5) : hottest.Take(5);
                    foreach (var b in top)
                    {
                        _rowBlocks.Add(b);
                        rows.Add(Row(b, plan ? L.F($"{model.BaselineLst(b):0.0} → {model.Lst(b):0.0} °C") : L.F($"{model.Lst(b):0.0} °C · {model.Residents(b):N0} residents")));
                    }
                    break;
                }
                case Card.Exposure:
                {
                    _title.text = L.T("⌜ HEAT EXPOSURE · WHAT DRIVES IT ⌝");
                    float total = model.TotalExposure();
                    var carrying = valid.Where(b => model.Exposure(b, false) > 0f).ToList();
                    _formula.text = L.F($"<b>Σ residents × (surface temperature − {reference:0.0} °C)</b> over the blocks hotter than the typical east-Cairo block; cooler blocks count 0. Today {model.TotalExposure(false):N0}, now {total:N0} person·°C.");
                    // With a plan, green: the blocks still above typical (the rest drop to 0).
                    _hist.Show(carrying.Select(b => model.Exposure(b, false)).ToList(),
                               plan ? carrying.Select(b => model.Exposure(b)).Where(e => e > 0f).ToList() : null, 0f);
                    _axis.text = L.F($"0 person·°C {new string(' ', 40)} {_hist.Max:N0}");
                    var ranked = valid.OrderByDescending(b => model.Exposure(b)).ToList();
                    _marked.AddRange(valid.Where(b => model.Exposure(b) > 0f));
                    float top10 = ranked.Take(10).Sum(b => model.Exposure(b));
                    float share = total > 0f ? top10 / total : 0f;
                    _caption.text = plan
                        ? L.F($"Blocks per exposure step (only the {carrying.Count} blocks above typical carry any; green: the {_marked.Count} still above typical with the plan). The 10 riskiest carry {share:P0} of it. Outlined: the {_marked.Count} blocks with exposure now.")
                        : L.F($"Blocks per exposure step (only the {carrying.Count} blocks above typical carry any). The 10 riskiest carry {share:P0} of it. Outlined: the {_marked.Count} blocks with exposure now.");
                    foreach (var b in ranked.Take(5))
                    {
                        _rowBlocks.Add(b);
                        rows.Add(Row(b, L.F($"{model.Exposure(b):N0} person·°C = {model.Residents(b):N0} × {Mathf.Max(0f, model.Lst(b) - reference):0.0} °C")));
                    }
                    break;
                }
                case Card.Residents:
                {
                    _title.text = L.T("⌜ RESIDENTS COOLED · WHAT DRIVES IT ⌝");
                    var cooled = valid.Where(b => model.DeltaLst(b) < -0.01f).ToList();
                    _formula.text = L.F($"<b>Σ residents of every block the plan cools</b> (by at least 0.01 °C), WorldPop 2024. {model.ResidentsInCooledBlocks():N0} of {model.TotalResidents():N0} residents, {cooled.Count} blocks.");
                    _hist.Show(cooled.Select(b => -model.DeltaLst(b)).ToList(), null, 0f);
                    _axis.text = cooled.Count > 0 ? L.F($"0 °C cooler {new string(' ', 40)} {_hist.Max:0.0} °C") : "";
                    _marked.AddRange(cooled);
                    _caption.text = cooled.Count > 0
                        ? L.F($"Cooled blocks per step of cooling. Outlined: the {cooled.Count} cooled blocks.")
                        : L.T("No plan yet: paint a measure, or use the targeted plan in PLAN RESULTS.");
                    foreach (var b in cooled.OrderByDescending(model.Residents).Take(5))
                    {
                        _rowBlocks.Add(b);
                        rows.Add(Row(b, L.F($"{model.Residents(b):N0} residents · {model.DeltaLst(b):0.0} °C")));
                    }
                    break;
                }
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].button.gameObject.SetActive(i < rows.Count);
                if (i < rows.Count) _rows[i].text.text = rows[i];
            }
            _highlight?.Mark(_marked, MarkColor);
        }
    }
}
