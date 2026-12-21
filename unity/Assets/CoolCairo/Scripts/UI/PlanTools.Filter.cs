using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Filter blocks by a value (app v1.5): pick surface temperature, heat exposure, residents or
    // hottest days; the histogram shows how the district's blocks spread; the two sliders keep a
    // range and every other block is dimmed in 3D. "Select these" turns the kept blocks into the
    // lasso selection, so the result cards count only them.
    public partial class PlanTools
    {
        public enum FilterBy { Temperature, Exposure, Residents, HotDays }
        public const string FilterPrefix = "ToolsFilter_", FilterFrom = "ToolsFilterFrom", FilterTo = "ToolsFilterTo";
        public const string FilterSelect = "ToolsFilterSelect", FilterReset = "ToolsFilterReset", FilterText = "ToolsFilterText",
                            FilterChip = "ToolsFilterChip";

        public FilterBy FilterVariable { get; private set; } = FilterBy.Temperature;
        public float FilterLo { get; private set; }
        public float FilterHi { get; private set; }
        public bool FilterOn { get; private set; }
        public IReadOnlyList<int> FilterKept => _kept;
        public Histogram FilterChart => _filterHist;
        readonly List<int> _kept = new List<int>();
        readonly Dictionary<FilterBy, Button> _filterButtons = new Dictionary<FilterBy, Button>();
        Histogram _filterHist;
        Slider _from, _to;
        TextMeshProUGUI _filterText, _chipLabel;
        Button _filterReset, _filterChip;

        partial void BuildFilter(RectTransform panel)
        {
            _dash.Divider(panel);
            _dash.Section(panel, L.T("FILTER BLOCKS"));
            var row = PlanDashboard.Row(panel, "ToolsFilterRow", 24, 4);
            var options = new List<(FilterBy, string)> { (FilterBy.Temperature, L.T("°C")), (FilterBy.Exposure, L.T("Exposure")), (FilterBy.Residents, L.T("Residents")) };
            if (_district.Data.HasHotDays) options.Add((FilterBy.HotDays, L.T("Hot days")));
            foreach (var (by, label) in options)
            {
                var b = _dash.MakeButton(row, FilterPrefix + by, label, 9, out _);
                PlanDashboard.Flex(b.gameObject);
                b.onClick.AddListener(() => SetFilterVariable(by));
                _filterButtons[by] = b;
            }
            _filterHist = new Histogram(panel, "ToolsFilterHistogram", 54, _panel.GetComponent<Image>().sprite);
            _from = SliderRow(panel, L.T("From"), FilterFrom);
            _to = SliderRow(panel, L.T("To"), FilterTo);
            _filterText = _dash.Label(panel, FilterText, "", 10, HudStyle.Muted, wrap: true);
            var actions = PlanDashboard.Row(panel, "ToolsFilterActions", 24, 6);
            var select = _dash.MakeButton(actions, FilterSelect, L.T("Select these"), 10, out _);
            PlanDashboard.Flex(select.gameObject);
            select.onClick.AddListener(() => { if (FilterOn) SetSelection(_kept); });
            _filterReset = _dash.MakeButton(actions, FilterReset, L.T("Remove filter"), 10, out _);
            PlanDashboard.Fixed(_filterReset.gameObject, 110, 24);
            _filterReset.onClick.AddListener(ResetFilter);

            // While a filter is on, a chip at the top of the map says so and removes it with one
            // click, also when the Tools panel is closed.
            _filterChip = _dash.MakeButton((RectTransform)transform, FilterChip, L.T("FILTER ON  ·  ✕"), 11, out _chipLabel);
            var crt = (RectTransform)_filterChip.transform;
            crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(0.5f, 1);
            crt.anchoredPosition = new Vector2(0, -16 - 56 - 14);
            crt.sizeDelta = new Vector2(230, 28);
            _filterChip.targetGraphic.color = HudStyle.Accent;
            _chipLabel.color = HudStyle.AccentText;
            _filterChip.onClick.AddListener(ResetFilter);
            _filterChip.gameObject.SetActive(false);
            SetFilterVariable(FilterBy.Temperature);
        }

        Slider SliderRow(Transform parent, string label, string name)
        {
            var r = PlanDashboard.Row(parent, name + "Row", 18, 8);
            var l = _dash.Label(r, "Label", label, 10, HudStyle.Muted, mono: true);
            PlanDashboard.Fixed(l.gameObject, 40, 18);
            var source = transform.GetComponentsInChildren<Slider>(true).First(s => s.name == HudStyle.BrushSlider);
            var s = Instantiate(source, r);
            s.name = name;
            s.onValueChanged.RemoveAllListeners();
            s.minValue = 0;
            s.maxValue = 100;
            s.wholeNumbers = true;
            s.onValueChanged.AddListener(_ => OnFilterSliders());
            PlanDashboard.Flex(s.gameObject);
            return s;
        }

        float FilterValue(int b)
        {
            var model = _district.Model;
            return FilterVariable switch
            {
                FilterBy.Exposure => model.Exposure(b),
                FilterBy.Residents => model.Residents(b),
                FilterBy.HotDays => _district.Data.blocks.lstP95C[b] + model.DeltaLst(b),
                _ => model.Lst(b),
            };
        }

        string FilterUnit(float v) => FilterVariable switch
        {
            FilterBy.Exposure => L.F($"{v:N0} person·°C"),
            FilterBy.Residents => L.F($"{v:N0} residents"),
            _ => L.F($"{v:0.0} °C"),
        };

        List<int> FilterBlocks() =>
            Enumerable.Range(0, _district.Data.BlockCount).Where(_district.Model.IsValid).ToList();

        public void SetFilterVariable(FilterBy by)
        {
            FilterVariable = by;
            foreach (var kv in _filterButtons) _dash.Tab(kv.Value, kv.Key == by);
            var values = FilterBlocks().Select(FilterValue).ToList();
            _filterHist.RootScale = by == FilterBy.Exposure || by == FilterBy.Residents;
            _filterHist.Show(values, null, by == FilterBy.Temperature || by == FilterBy.HotDays ? (float?)null : 0f);
            _from.SetValueWithoutNotify(0);
            _to.SetValueWithoutNotify(100);
            SetFilter(by, _filterHist.Min, _filterHist.Max);
        }

        void OnFilterSliders()
        {
            float a = _from.value, b = _to.value;
            if (a > b) { if (ReferenceEquals(EventSystemSelected(), _from)) _to.SetValueWithoutNotify(a); else _from.SetValueWithoutNotify(b); }
            float lo = Mathf.Lerp(_filterHist.Min, _filterHist.Max, _from.value / 100f);
            float hi = Mathf.Lerp(_filterHist.Min, _filterHist.Max, _to.value / 100f);
            SetFilter(FilterVariable, lo, hi);
        }

        static Object EventSystemSelected() =>
            UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject?.GetComponent<Slider>();

        // Keep [lo, hi] of the variable; the whole range keeps every block (no dimming).
        public void SetFilter(FilterBy by, float lo, float hi)
        {
            if (by != FilterVariable) SetFilterVariable(by);
            FilterLo = lo;
            FilterHi = hi;
            _from.SetValueWithoutNotify(100f * Mathf.InverseLerp(_filterHist.Min, _filterHist.Max, lo));
            _to.SetValueWithoutNotify(100f * Mathf.InverseLerp(_filterHist.Min, _filterHist.Max, hi));
            var blocks = FilterBlocks();
            _kept.Clear();
            _kept.AddRange(blocks.Where(b => { float v = FilterValue(b); return v >= lo - 1e-4f && v <= hi + 1e-4f; }));
            FilterOn = _kept.Count < blocks.Count;
            if (FilterOn)
            {
                var keep = new bool[_district.Data.BlockCount];
                foreach (int b in _kept) keep[b] = true;
                _district.SetFilter(keep);
            }
            else _district.SetFilter(null);
            DistrictUI.SetPageable(_filterReset, FilterOn);
            if (_filterChip != null)
            {
                _filterChip.gameObject.SetActive(FilterOn);
                _chipLabel.text = L.F($"FILTER ON · {_kept.Count} BLOCKS  ✕");
            }
            _filterHist.Band(FilterOn ? lo : (float?)null, FilterOn ? hi : (float?)null);
            _filterText.text = FilterOn
                ? L.F($"<color=#E6F1FF>Keeping {_kept.Count} of {blocks.Count} blocks</color>, {FilterUnit(lo)} to {FilterUnit(hi)}; the rest are dimmed.") + " " +
                  L.F($"{_kept.Sum(_district.Model.Residents):N0} residents.")
                : L.F($"All {blocks.Count} blocks, {FilterUnit(_filterHist.Min)} to {FilterUnit(_filterHist.Max)}.") + " " + L.T("Move the sliders to keep a range.");
            if (_filterHist.RootScale) _filterText.text += " " + L.T("<color=#7F8FA6>Bar heights: square root, so the few high blocks show.</color>");
        }

        public void ResetFilter() => SetFilterVariable(FilterVariable);

        // Painting changes temperatures and exposure: keep the same range on the new values.
        partial void ModelChangedFilter()
        {
            if (_filterHist == null || !FilterOn) return;
            SetFilter(FilterVariable, FilterLo, FilterHi);
        }
    }
}
