using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // "Plan results" panel, opened from the button under the result cards (or the P key).
    // Two pages:
    //   RESULTS      heat exposure removed so far (targeted plan: −93% with EnMAP, −83% with Sentinel-2),
    //                a one-click targeted plan, each measure's share of the removal, and the plan
    //                against one measure in every block;
    //   RISKIEST 10  the blocks with the most heat exposure right now; a click flies there.
    // Built at runtime from the HUD's own sprites, fonts and colours, so Main.unity needs no rebuild.
    // Every number comes from the live InterventionModel (the same arithmetic as the analysis).
    public partial class PlanDashboard : MonoBehaviour
    {
        public const string ToggleName = "PlanToggle", PanelName = "PlanPanel", TargetedName = "PlanTargeted", LeanName = "PlanLean";
        public const string TabResults = "PlanTab_Results", TabRiskiest = "PlanTab_Riskiest", TabBuild = "PlanTab_Build";
        public const string BuildMeasurePrefix = "PlanBuild_", BuildRankPrefix = "PlanRank_", BuildApply = "PlanBuildApply";
        public const string BuildShare = "PlanBuildShare", BuildAdoption = "PlanBuildAdoption", BuildPreview = "PlanBuildPreview";
        public const string BuildDefaults = "PlanBuildDefaults";
        public const string WeightsBox = "PlanWeights", WeightSliderPrefix = "PlanWeight_", WeightsReset = "PlanWeightsReset";
        RectTransform _weightsBox;
        readonly Slider[] _weightSliders = new Slider[4];
        readonly TextMeshProUGUI[] _weightLabels = new TextMeshProUGUI[4];
        TextMeshProUGUI _weightsNote;
        public const string HeadlineName = "PlanHeadline", RiskRowPrefix = "PlanRisk_";

        static readonly string[] MeasureNames = PlanSummary.MeasureNames;
        public const string MaximumName = "PlanMaximum";
        static readonly Intervention[] Kinds =
            { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement, Intervention.PocketPark };
        // The scenario measures: their rows show only while a plan uses them.
        static readonly Intervention[] AllKinds = (Intervention[])System.Enum.GetValues(typeof(Intervention));
        readonly List<GameObject> _everywhereRows = new List<GameObject>();   // ONE MEASURE EVERYWHERE, hidden meanwhile
        const int RiskRows = 10;
        const float PanelWidth = 360f;

        DistrictView _district;
        OrbitCamera _camera;
        BlockHighlight _highlight;
        Sprite _solid, _frame, _bracket;
        TMP_FontAsset _mono, _sans;

        RectTransform _panel, _resultsPage, _riskPage, _buildPage;
        GameObject _legend;   // the colour key sits under the panel; hidden while the panel is open
        CanvasGroup _panelGroup;
        Button _toggle, _tabResults, _tabRiskiest, _tabBuild, _tabCompare;

        // Plan builder: which measures, how many of the ranked blocks, ranked by what, how far.
        // Defaults are the targeted plan for the current source (riskiest third, full adoption); they
        // follow a switch of the material source.
        public readonly bool[] BuildMeasures = new bool[PlanSummary.Count];
        public RankBy BuildRank { get; private set; }
        public float BuildShareValue { get; private set; }     // 0..1 of valid blocks
        public float BuildAdoptionValue { get; private set; }  // 0..1 of each measure's potential
        readonly Dictionary<Intervention, Button> _measureToggles = new Dictionary<Intervention, Button>();
        readonly Dictionary<RankBy, Button> _rankToggles = new Dictionary<RankBy, Button>();
        Slider _shareSlider, _adoptionSlider;
        TextMeshProUGUI _shareLabel, _adoptionLabel, _previewPct, _previewText;
        public InterventionModel.PlanPreview LastPreview { get; private set; }
        enum Page { Results, Build, Compare, Riskiest }
        Page _page;
        TextMeshProUGUI _toggleLabel, _headline, _headlineSub, _treated, _targetedLabel, _leanLabel;
        TextMeshProUGUI _openSpace;
        public const string OpenSpaceName = "PlanOpenSpace";
        MaterialSource _builderSource;
        readonly (RectTransform fill, TextMeshProUGUI value)[] _measureBars = new (RectTransform, TextMeshProUGUI)[PlanSummary.Count];
        readonly (RectTransform fill, TextMeshProUGUI value)[] _compareBars = new (RectTransform, TextMeshProUGUI)[5];
        readonly List<(Button button, TextMeshProUGUI text)> _riskRows = new List<(Button, TextMeshProUGUI)>();
        readonly List<int> _riskBlocks = new List<int>();
        float[] _everywherePct;
        (MaterialSource, RoofCoating) _everywhereKey;
        bool _riskiestShown;
        float _fade;

        public bool Open => _panel != null && _panel.gameObject.activeSelf;
        public float RemovedPct { get; private set; }   // shown in the headline (the self-test reads it)
        public IReadOnlyList<int> RiskBlocksShown => _riskBlocks;

        public void Init(DistrictView district, TMP_FontAsset mono, TMP_FontAsset sans, RectTransform styleSource)
        {
            _district = district;
            _mono = mono;
            _sans = sans;
            _solid = styleSource.GetComponent<Image>().sprite;
            _frame = styleSource.Find("Frame").GetComponent<Image>().sprite;
            _bracket = styleSource.GetComponentsInChildren<Image>(true).First(i => i.name == "Bracket").sprite;
            _camera = FindFirstObjectByType<OrbitCamera>();
            _highlight = FindFirstObjectByType<BlockHighlight>();
            _legend = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == HudStyle.Legend)?.gameObject;
            Build();
            district.Model.Changed += OnModelChanged;
            OnModelChanged();
            SetOpen(false);
        }

        void OnDestroy()
        {
            if (_district != null && _district.Model != null) _district.Model.Changed -= OnModelChanged;
        }

        // A switch of the material source changes the targeted plan's measures.
        void OnModelChanged()
        {
            var model = _district.Model;
            if (_targetedLabel != null) _targetedLabel.text = L.F($"▶  Targeted plan: {model.TargetedPlanName} on the riskiest third");
            if (_leanLabel != null) _leanLabel.text = LeanText(model);
            if (model.Source != _builderSource) BuilderDefaults();
            Refresh();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.P) && !DistrictUI.Typing) SetOpen(!Open);
            if (_fade < 1f && _panelGroup != null)
            {
                _fade = Mathf.Min(1f, _fade + Time.unscaledDeltaTime / 0.18f);
                _panelGroup.alpha = _fade;
            }
        }

        public void SetOpen(bool open)
        {
            _panel.gameObject.SetActive(open);
            if (_legend != null) _legend.SetActive(!open);
            _toggleLabel.text = open ? L.T("▾  PLAN RESULTS") : L.T("▸  PLAN RESULTS");
            _toggle.targetGraphic.color = open ? HudStyle.Accent : HudStyle.Button;
            _toggleLabel.color = open ? HudStyle.AccentText : HudStyle.Text;
            if (open)
            {
                _fade = 0f;
                _panelGroup.alpha = 0f;
                Refresh();
            }
        }

        public void ShowRiskiest(bool riskiest) => ShowPage(riskiest ? Page.Riskiest : Page.Results);

        void ShowPage(Page page)
        {
            _page = page;
            _riskiestShown = page == Page.Riskiest;
            _resultsPage.gameObject.SetActive(page == Page.Results);
            _buildPage.gameObject.SetActive(page == Page.Build);
            _comparePage.gameObject.SetActive(page == Page.Compare);
            _riskPage.gameObject.SetActive(page == Page.Riskiest);
            Tab(_tabResults, page == Page.Results);
            Tab(_tabBuild, page == Page.Build);
            Tab(_tabCompare, page == Page.Compare);
            Tab(_tabRiskiest, page == Page.Riskiest);
            Refresh();
            if (page == Page.Build) RefreshBuilder();
            if (page == Page.Compare) RefreshCompare();
        }

        public void ShowCompare() => ShowPage(Page.Compare);

        // ---------- plan builder ----------

        public void SetBuildMeasure(Intervention kind, bool on) { BuildMeasures[(int)kind] = on; RefreshBuilder(); }
        public void SetBuildRank(RankBy by) { BuildRank = by; RefreshBuilder(); }

        public void BuilderDefaults()
        {
            var targeted = _district.Model.TargetedMeasures;
            for (int k = 0; k < BuildMeasures.Length; k++) BuildMeasures[k] = targeted.Contains((Intervention)k);
            _builderSource = _district.Model.Source;
            BuildRank = RankBy.HeatRisk;
            _shareSlider?.SetValueWithoutNotify(33);
            _adoptionSlider?.SetValueWithoutNotify(20);
            BuildShareValue = 1f / 3f;   // exactly a third, as the report
            BuildAdoptionValue = 1f;
            RefreshBuilder();
        }

        // Slider in whole percent; 33 means exactly one third, the report's plan.
        void OnShareSlider(float v) { BuildShareValue = Mathf.RoundToInt(v) == 33 ? 1f / 3f : v / 100f; RefreshBuilder(); }
        void OnAdoptionSlider(float v) { BuildAdoptionValue = v * 0.05f; RefreshBuilder(); }

        public void ApplyBuilderPlan()
        {
            if (!BuildMeasures.Any(x => x)) return;
            _district.Model.ApplyPlan(BuildMeasures, BuildRank, BuildShareValue, BuildAdoptionValue);
        }

        void RefreshBuilder()
        {
            if (_buildPage == null) return;
            foreach (var kv in _measureToggles) Tab(kv.Value, BuildMeasures[(int)kv.Key]);
            foreach (var kv in _rankToggles) Tab(kv.Value, BuildRank == kv.Key);
            var model = _district.Model;
            int valid = Enumerable.Range(0, _district.Data.BlockCount).Count(model.IsValid);
            int blocks = model.PlanBlocks(BuildRank, BuildShareValue).Count;
            int share = Mathf.RoundToInt(BuildShareValue * 100);
            RefreshWeights();
            _shareLabel.text = BuildRank switch
            {
                RankBy.Temperature => L.F($"hottest {share}% · {blocks} of {valid} blocks"),
                RankBy.Residents => L.F($"most populated {share}% · {blocks} of {valid} blocks"),
                RankBy.CoolingPotential => L.F($"most coolable {share}% · {blocks} of {valid} blocks"),
                RankBy.Weighted => L.F($"first by weights {share}% · {blocks} of {valid} blocks"),
                _ => L.F($"riskiest {share}% · {blocks} of {valid} blocks"),
            };
            _adoptionLabel.text = L.F($"{BuildAdoptionValue:P0} of each measure's potential");
            if (!BuildMeasures.Any(x => x))
            {
                _previewPct.text = "–";
                _previewText.text = L.T("Choose at least one measure.");
                return;
            }
            float before = model.TotalExposure(false);
            LastPreview = model.Preview(BuildMeasures, BuildRank, BuildShareValue, BuildAdoptionValue);
            float pct = before > 0f ? 100f * (before - LastPreview.exposure) / before : 0f;
            _previewPct.text = $"−{pct:0}%";
            _previewPct.color = pct > 0.5f ? HudStyle.Good : HudStyle.Text;
            string range = "";
            if (model.HasRanges && pct > 0.5f)
            {
                float weak = model.AtEnd(EffectEnd.Weak, () => model.Preview(BuildMeasures, BuildRank, BuildShareValue, BuildAdoptionValue).exposure);
                float strong = model.AtEnd(EffectEnd.Strong, () => model.Preview(BuildMeasures, BuildRank, BuildShareValue, BuildAdoptionValue).exposure);
                range = L.F($" · range {RangeText(before, weak, strong)}");
            }
            _previewText.text = L.F($"heat exposure {before:N0} → {LastPreview.exposure:N0} person·°C") + range + "\n" +
                                L.F($"residents in above-typical heat {model.ResidentsAboveTypical(false):N0} → {LastPreview.residentsAboveTypical:N0}") + "\n" +
                                L.F($"{LastPreview.blocks} blocks · district mean {model.MeanLst(false):0.0} → {LastPreview.meanLst:0.0} °C");
        }

        // Camera to a block and a short outline on it.
        public void FlyTo(int block)
        {
            var d = _district.Data;
            float s = d.blockSize;
            _camera?.FocusOn(new Vector3((block % d.cols + 0.5f) * s, 0f, (block / d.cols + 0.5f) * s));
            var ui = GetComponent<DistrictUI>();
            if (ui != null) ui.PinBlock(block);   // outline stays and the block's card opens
            else _highlight?.Focus(block);
        }

        // ---------- numbers ----------

        void Refresh()
        {
            if (_panel == null || !_panel.gameObject.activeSelf) return;
            var model = _district.Model;
            float before = model.TotalExposure(false), now = model.TotalExposure();
            RemovedPct = before > 0f ? 100f * (before - now) / before : 0f;
            bool plan = model.HasPlan;
            _headline.text = plan ? $"−{RemovedPct:0}%" : "0%";
            _headline.color = RemovedPct > 0.5f ? HudStyle.Good : HudStyle.Text;
            _headlineSub.text = (model.IsScenario ? L.F($"<color=#FF8A3D>SCENARIO: {model.ScenarioName}</color>") : L.T("of today's heat exposure")) + "\n" +
                                L.F($"{before:N0} → {now:N0} person·°C");
            if (plan && model.HasRanges && RemovedPct > 0.5f)
            {
                var (weak, strong) = model.ExposureRange();
                RangeWeakPct = before > 0f ? 100f * (before - weak) / before : 0f;
                RangeStrongPct = before > 0f ? 100f * (before - strong) / before : 0f;
                _headlineSub.text += "\n" + L.F($"range {RangeText(before, weak, strong)}");
            }
            else RangeWeakPct = RangeStrongPct = RemovedPct;
            int treated = model.TreatedBlocks();
            var cooled = model.TreatedCooling();
            float aboveBefore = model.ResidentsAboveTypical(false), aboveNow = model.ResidentsAboveTypical();
            float abovePct = aboveBefore > 0f ? 100f * (aboveBefore - aboveNow) / aboveBefore : 0f;
            _treated.text = plan
                ? L.F($"<color=#E6F1FF>Residents in above-typical heat: {aboveBefore:N0} → {aboveNow:N0} (−{abovePct:0}%)</color>") + "\n" +
                  L.F($"Treated blocks {cooled.before:0.0} → {cooled.after:0.0} °C (up to {cooled.maxCooling:0.0}) · district average {model.MeanLst(false):0.00} → {model.MeanLst():0.00} °C") + "\n" +
                  (treated == 1
                      ? L.F($"{treated} block treated · {model.ResidentsInCooledBlocks():N0} residents in cooled blocks")
                      : L.F($"{treated} blocks treated · {model.ResidentsInCooledBlocks():N0} residents in cooled blocks")) +
                  CostLine()
                : L.F($"No plan yet: paint measures, or use the targeted plan above. {aboveBefore:N0} residents live in above-typical heat today.");

            if (_openSpace != null)
            {
                string trees = OpenSpaceIndicator.TreesLine(_district.Data, model);
                string open = OpenSpaceIndicator.Line(_district.Data, model);
                _openSpace.text = open + (open.Length > 0 && trees.Length > 0 ? "\n" : "") + trees;
                _openSpace.gameObject.SetActive(_openSpace.text.Length > 0);
            }

            var removed = model.ExposureRemovedByMeasure();
            bool extra = model.Uses(Intervention.ShadeCanopy) || model.Uses(Intervention.StreetWatering);
            foreach (var go in _everywhereRows) go.SetActive(!extra);
            for (int k = 0; k < AllKinds.Length; k++)
            {
                if (k >= Kinds.Length) _measureBars[k].value.transform.parent.gameObject.SetActive(model.Uses(AllKinds[k]));
                float pct = before > 0f ? 100f * removed[k] / before : 0f;
                Bar(_measureBars[k], pct / 100f, removed[k] > 0.5f ? $"−{removed[k]:N0}" : "–");
            }

            // Depends only on today's data and the effects in use: recompute when the material
            // source or the roof coating changes.
            var key = (model.Source, model.Coating);
            if (_everywherePct == null || key != _everywhereKey)
                (_everywherePct, _everywhereKey) = (Kinds.Select(k =>
                    before > 0f ? 100f * (before - model.ExposureIfEverywhere(k)) / before : 0f).ToArray(), key);
            for (int k = 0; k < Kinds.Length; k++) Bar(_compareBars[k], _everywherePct[k] / 100f, $"−{_everywherePct[k]:0}%");
            Bar(_compareBars[4], RemovedPct / 100f, plan ? $"−{RemovedPct:0}%" : "0%");

            if (_riskiestShown) RefreshRiskiest();
        }

        // "Capital cost $1.2 M – $3.4 M (published unit costs)", or nothing without costs.
        string CostLine()
        {
            var s = PlanSummary.Of(_district.Model, "Current plan");
            var cost = s.HasCosts && s.HasPlan
                ? "\n" + (s.Waters ? L.F($"<color=#E6F1FF>Capital cost {s.CostText}</color> (street watering not priced)")
                                   : L.F($"<color=#E6F1FF>Capital cost {s.CostText}</color> (published unit costs, see Compare)")) : "";
            // Summer irrigation for the trees and parks; roofs and pavements need none.
            var water = s.HasWater && s.HasPlan
                ? "\n" + (s.Waters ? L.F($"<color=#E6F1FF>Summer water {s.WaterText}</color> (planting and watered streets)")
                                   : L.F($"<color=#E6F1FF>Summer water {s.WaterText}</color> (trees and parks; roofs and pavements need none)")) : "";
            string roof = s.RoofDelta < 0f
                ? "\n" + L.F($"<color=#4CD08A>Painted roofs themselves: about {-s.RoofDelta:0} °C cooler in full sun</color> (field trials; the figures above are block averages)") : "";
            string power = s.HasPower && s.HasPlan && s.PowerHigh >= 1f
                ? "\n" + L.F($"<color=#E6F1FF>Air-conditioning power saved {s.PowerText}</color> (if every top floor is cooled)") : "";
            string shade = s.Shades
                ? "\n" + L.F($"<color=#4CD08A>Ground under the canopies: {InterventionModel.ShadedGroundLow:0}–{InterventionModel.ShadedGroundHigh:0} °C cooler at the hottest hours</color> (Phoenix; not in the figures above)") : "";
            string wet = s.Waters ? "\n" + L.T("<color=#FF8A3D>Street watering cools only while the street is wet:</color> for heatwave days") : "";
            return roof + shade + wet + power + cost + water;
        }

        // Heat exposure removed with every effect weak / strong (the self-test reads them).
        public float RangeWeakPct { get; private set; }
        public float RangeStrongPct { get; private set; }

        // "−80 to −94%": exposure removed with every effect weak, then strong.
        public static string RangeText(float before, float weakExposure, float strongExposure)
        {
            float w = before > 0f ? 100f * (before - weakExposure) / before : 0f;
            float s = before > 0f ? 100f * (before - strongExposure) / before : 0f;
            return Mathf.RoundToInt(w) == Mathf.RoundToInt(s) ? $"−{w:0}%" : L.F($"−{w:0} to −{s:0}%");
        }

        void RefreshRiskiest()
        {
            var model = _district.Model;
            var d = _district.Data;
            _riskBlocks.Clear();
            _riskBlocks.AddRange(model.RiskiestBlocks(RiskRows));
            for (int i = 0; i < _riskRows.Count; i++)
            {
                bool has = i < _riskBlocks.Count;
                _riskRows[i].button.gameObject.SetActive(has);
                if (!has) continue;
                int b = _riskBlocks[i];
                _riskRows[i].text.text =
                    L.F($"<color=#4FD6FF>{i + 1:00}</color>  R{b / d.cols:00}·C{b % d.cols:00}   <color=#E6F1FF>{model.Exposure(b):N0}</color> person·°C   {model.Lst(b):0.0} °C   {model.Residents(b):N0} res.");
            }
        }

        static void Bar((RectTransform fill, TextMeshProUGUI value) bar, float fraction, string value)
        {
            bar.fill.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
            bar.value.text = value;
        }

        // ---------- building ----------

        void Build()
        {
            var root = (RectTransform)transform;

            // Toggle under the result cards, right-aligned with them.
            _toggle = MakeButton(root, ToggleName, L.T("▸  PLAN RESULTS"), 12, out _toggleLabel);
            var trt = (RectTransform)_toggle.transform;
            trt.anchorMin = trt.anchorMax = trt.pivot = new Vector2(1, 1);
            trt.anchoredPosition = new Vector2(-16, -16 - 56 - 14 - 112 - 10);
            trt.sizeDelta = new Vector2(190, 30);
            _toggle.onClick.AddListener(() => SetOpen(!Open));

            _panel = Glass(root, PanelName);
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(1, 1);
            _panel.anchoredPosition = new Vector2(-16, -16 - 56 - 14 - 112 - 10 - 30 - 8);
            _panel.sizeDelta = new Vector2(PanelWidth, 0);
            _panelGroup = _panel.gameObject.AddComponent<CanvasGroup>();
            Column(_panel.gameObject, new RectOffset(16, 16, 12, 14), 8, fit: true);

            var tabs = Row(_panel, "PlanTabs", 26, 6);
            _tabResults = MakeButton(tabs, TabResults, L.T("Results"), 11, out _);
            _tabBuild = MakeButton(tabs, TabBuild, L.T("Build"), 11, out _);
            _tabCompare = MakeButton(tabs, TabCompare, L.T("Compare"), 11, out _);
            _tabRiskiest = MakeButton(tabs, TabRiskiest, L.T("Riskiest"), 11, out _);
            Flex(_tabResults.gameObject);
            Flex(_tabBuild.gameObject);
            Flex(_tabCompare.gameObject);
            Flex(_tabRiskiest.gameObject);
            _tabResults.onClick.AddListener(() => ShowPage(Page.Results));
            _tabBuild.onClick.AddListener(() => ShowPage(Page.Build));
            _tabCompare.onClick.AddListener(() => ShowPage(Page.Compare));
            _tabRiskiest.onClick.AddListener(() => ShowPage(Page.Riskiest));

            BuildResults();
            BuildBuilder();
            BuildCompare();
            BuildRiskiest();
            BuilderDefaults();
            ShowPage(Page.Results);

            // Under the popup and the hover card, which stay on top of everything.
            foreach (var top in new[] { HudStyle.FigurePopup, HudStyle.Tooltip })
            {
                var t = root.Find(top);
                if (t != null) t.SetAsLastSibling();
            }
        }

        void BuildResults()
        {
            _resultsPage = MakePage("PlanResults");
            Section(_resultsPage, L.T("⌜ HEAT EXPOSURE REMOVED ⌝"));
            var head = Row(_resultsPage, "PlanHead", 44, 12);
            _headline = Label(head, HeadlineName, "0%", 34, HudStyle.Text, mono: true, bold: true);
            Fixed(_headline.gameObject, 112, 44);
            _headlineSub = Label(head, "PlanHeadSub", "", 11, HudStyle.Muted, mono: true, wrap: true);
            Flex(_headlineSub.gameObject);
            _treated = Label(_resultsPage, "PlanTreated", "", 11, HudStyle.Muted, wrap: true);
            _treated.richText = true;
            _openSpace = Label(_resultsPage, OpenSpaceName, "", 10, HudStyle.Muted, wrap: true);
            _openSpace.richText = true;

            var targeted = MakeButton(_resultsPage, TargetedName,
                L.F($"▶  Targeted plan: {_district.Model.TargetedPlanName} on the riskiest third"), 10, out var tl);
            tl.fontStyle = FontStyles.Normal;
            FitLine(tl);
            _targetedLabel = tl;
            Fixed(targeted.gameObject, -1, 28);
            targeted.onClick.AddListener(() => _district.Model.ApplyTargetedPlan());

            var lean = MakeButton(_resultsPage, LeanName, LeanText(_district.Model), 10, out var ll);
            ll.fontStyle = FontStyles.Normal;
            FitLine(ll);
            _leanLabel = ll;
            Fixed(lean.gameObject, -1, 28);
            lean.onClick.AddListener(() => _district.Model.ApplyLeanPlan());

            var maximum = MakeButton(_resultsPage, MaximumName, L.T("▶  Maximum cooling: cooling paint, shade and every lasting measure"), 10, out var ml);
            ml.fontStyle = FontStyles.Normal;
            FitLine(ml);
            Fixed(maximum.gameObject, -1, 28);
            maximum.onClick.AddListener(() => _district.Model.ApplyMaximumPlan());

            AddRoofPaint(_resultsPage);

            Divider(_resultsPage);
            Section(_resultsPage, L.T("YOUR PLAN · EXPOSURE REMOVED BY MEASURE"));
            for (int k = 0; k < AllKinds.Length; k++)
                _measureBars[k] = BarRow(_resultsPage, "PlanMeasure_" + AllKinds[k], L.T(MeasureNames[k]),
                                         TreatmentOverlay.Measures.First(m => m.kind == AllKinds[k]).color);   // the ring colours

            int everywhere = _resultsPage.childCount;
            Divider(_resultsPage);
            Section(_resultsPage, L.T("ONE MEASURE EVERYWHERE vs YOUR PLAN"));
            for (int k = 0; k < Kinds.Length; k++)
                _compareBars[k] = BarRow(_resultsPage, "PlanCompare_" + Kinds[k], L.T(MeasureNames[k]), HudStyle.Chrome);
            _compareBars[4] = BarRow(_resultsPage, "PlanCompare_Plan", L.T("Your plan"), HudStyle.Good, bold: true);
            for (int i = everywhere; i < _resultsPage.childCount; i++) _everywhereRows.Add(_resultsPage.GetChild(i).gameObject);
        }

        // A one-line button label that shrinks (down to 7 pt) instead of being cut off.
        static void FitLine(TextMeshProUGUI label)
        {
            label.enableAutoSizing = true;
            label.fontSizeMin = 7f;
            label.fontSizeMax = label.fontSize;
        }

        // The lean plan's button: the targeted plan on only the blocks with heat exposure today.
        static string LeanText(InterventionModel m) =>
            L.F($"▶  Lean plan: the same on the {m.LeanPlanBlocks().Count} of {m.TargetedPlanBlocks().Count} hot blocks");

        void BuildBuilder()
        {
            _buildPage = MakePage("PlanBuilder");
            Section(_buildPage, L.T("MEASURES"));
            var row = Row(_buildPage, "PlanBuildMeasures", 26, 6);
            var keys = new[] { L.T("Roofs"), L.T("Trees"), L.T("Roads"), L.T("Parks") };
            for (int k = 0; k < Kinds.Length; k++)
            {
                var kind = Kinds[k];
                var b = MakeButton(row, BuildMeasurePrefix + kind, keys[k], 10, out _);
                Flex(b.gameObject);
                b.onClick.AddListener(() => SetBuildMeasure(kind, !BuildMeasures[(int)kind]));
                _measureToggles[kind] = b;
            }
            row = Row(_buildPage, "PlanBuildScenarios", 26, 6);
            foreach (var kind in AllKinds.Skip(Kinds.Length))
            {
                var b = MakeButton(row, BuildMeasurePrefix + kind, kind == Intervention.ShadeCanopy ? L.T("Shade (scenario)") : L.T("Watering (scenario)"), 10, out _);
                Flex(b.gameObject);
                b.onClick.AddListener(() => SetBuildMeasure(kind, !BuildMeasures[(int)kind]));
                _measureToggles[kind] = b;
            }

            Section(_buildPage, L.T("RANK BLOCKS BY"));
            row = Row(_buildPage, "PlanBuildRank", 26, 6);
            var row2 = Row(_buildPage, "PlanBuildRank2", 26, 6);
            foreach (var (by, label) in new[] { (RankBy.HeatRisk, L.T("Heat risk")), (RankBy.Temperature, L.T("Hottest")), (RankBy.Residents, L.T("Residents")), (RankBy.CoolingPotential, L.T("Potential")), (RankBy.Weighted, L.T("Where first: weights")) })
            {
                var b = MakeButton(by >= RankBy.CoolingPotential ? row2 : row, BuildRankPrefix + by, label, 10, out _);
                Flex(b.gameObject);
                b.onClick.AddListener(() => SetBuildRank(by));
                _rankToggles[by] = b;
            }
            BuildWeights();

            var head = Row(_buildPage, "PlanBuildShareHead", 16, 6);
            Section(head, L.T("TARGET"));
            _shareLabel = Label(head, "PlanBuildShareLabel", "", 10, HudStyle.Text, mono: true, align: TextAlignmentOptions.MidlineRight);
            Flex(_shareLabel.gameObject);
            _shareSlider = CloneSlider(_buildPage, BuildShare, 5, 100, OnShareSlider);

            head = Row(_buildPage, "PlanBuildAdoptionHead", 16, 6);
            Section(head, L.T("ADOPTION"));
            _adoptionLabel = Label(head, "PlanBuildAdoptionLabel", "", 10, HudStyle.Text, mono: true, align: TextAlignmentOptions.MidlineRight);
            Flex(_adoptionLabel.gameObject);
            _adoptionSlider = CloneSlider(_buildPage, BuildAdoption, 5, 20, OnAdoptionSlider);   // 25..100% in 5% steps

            Divider(_buildPage);
            Section(_buildPage, L.T("THIS PLAN WOULD REMOVE"));
            var preview = Row(_buildPage, "PlanBuildPreviewRow", 44, 12);
            _previewPct = Label(preview, BuildPreview, "", 30, HudStyle.Good, mono: true, bold: true);
            Fixed(_previewPct.gameObject, 104, 44);
            _previewText = Label(preview, "PlanBuildPreviewText", "", 10, HudStyle.Muted, mono: true, wrap: true);
            Flex(_previewText.gameObject);

            row = Row(_buildPage, "PlanBuildActions", 28, 6);
            var apply = MakeButton(row, BuildApply, L.T("▶  Apply this plan"), 11, out _);
            Flex(apply.gameObject);
            apply.onClick.AddListener(ApplyBuilderPlan);
            var defaults = MakeButton(row, BuildDefaults, L.T("Report plan"), 10, out _);
            Fixed(defaults.gameObject, 110, 28);
            defaults.onClick.AddListener(BuilderDefaults);
            Label(_buildPage, "PlanBuildNote", L.T("Potential: blocks where these measures remove the most heat exposure (skips hot blocks with nothing to treat). Applying replaces the current plan; Undo takes it back."),
                  10, HudStyle.Muted, wrap: true);
        }

        // ---------- where to act first: weights (app v1.5) ----------

        void BuildWeights()
        {
            _weightsBox = new GameObject(WeightsBox, typeof(RectTransform)).GetComponent<RectTransform>();
            _weightsBox.SetParent(_buildPage, false);
            Column(_weightsBox.gameObject, new RectOffset(0, 0, 0, 0), 2, fit: false);
            var model = _district.Model;
            for (int k = 0; k < 4; k++)
            {
                int w = k;
                var r = Row(_weightsBox, "PlanWeightRow_" + k, 20, 8);
                var l = Label(r, "Name", L.T(InterventionModel.WeightNames[k]), 10, HudStyle.Muted, mono: true);
                Fixed(l.gameObject, 92, 20);
                var s = CloneSlider(r, WeightSliderPrefix + k, 0, 8, v => SetWeight(w, v / 4f));
                Flex(s.gameObject);
                _weightSliders[k] = s;
                _weightLabels[k] = Label(r, "Value", "", 10, HudStyle.Text, mono: true, align: TextAlignmentOptions.MidlineRight);
                Fixed(_weightLabels[k].gameObject, 44, 20);
                if (k == 2 && !model.HasVulnerability) s.interactable = false;
            }
            var foot = Row(_weightsBox, "PlanWeightsFoot", 30, 6);
            _weightsNote = Label(foot, "PlanWeightsNote", "", 10, HudStyle.Muted, wrap: true);
            Flex(_weightsNote.gameObject);
            var reset = MakeButton(foot, WeightsReset, L.T("Reset"), 10, out _);
            Fixed(reset.gameObject, 64, 22);
            reset.onClick.AddListener(() => { model.ResetWeights(); RefreshBuilder(); });
        }

        public void SetWeight(int k, float value)
        {
            _district.Model.Weights[k] = Mathf.Clamp(value, 0f, 2f);
            RefreshBuilder();
        }

        void RefreshWeights()
        {
            if (_weightsBox == null) return;
            var model = _district.Model;
            _weightsBox.gameObject.SetActive(BuildRank == RankBy.Weighted);
            for (int k = 0; k < 4; k++)
            {
                _weightSliders[k].SetValueWithoutNotify(Mathf.Round(model.Weights[k] * 4f));
                _weightLabels[k].text = model.Weights[k] == 0f ? L.T("off") : $"{model.Weights[k]:0.##}×";
            }
            if (BuildRank != RankBy.Weighted) return;
            var weighted = new HashSet<int>(model.PlanBlocks(RankBy.Weighted, BuildShareValue));
            var risk = model.PlanBlocks(RankBy.HeatRisk, BuildShareValue);
            int differ = risk.Count(b => !weighted.Contains(b));
            WeightsDifferFromRisk = differ;
            _weightsNote.text = (differ == 0
                ? L.T("Same blocks as Heat risk (heat × residents).")
                : L.F($"{differ} of {risk.Count} blocks differ from Heat risk.")) +
                (model.HasVulnerability ? "" : L.T(" Vulnerable: off, the age data hardly varies between blocks here."));
        }

        // Blocks of the Heat-risk selection that the weighted ranking leaves out (self-test).
        public int WeightsDifferFromRisk { get; private set; }

        // A copy of the HUD's brush slider, so the builder's sliders look and work the same.
        Slider CloneSlider(Transform parent, string name, float min, float max, UnityEngine.Events.UnityAction<float> onChange)
        {
            var source = transform.GetComponentsInChildren<Slider>(true).First(s => s.name == HudStyle.BrushSlider);
            var s = Instantiate(source, parent);
            s.name = name;
            s.onValueChanged.RemoveAllListeners();
            s.minValue = min;
            s.maxValue = max;
            s.wholeNumbers = true;
            s.onValueChanged.AddListener(onChange);
            return s;
        }

        void BuildRiskiest()
        {
            _riskPage = MakePage("PlanRiskiest");
            Section(_riskPage, L.T("RISKIEST BLOCKS NOW · CLICK TO FLY THERE"));
            for (int i = 0; i < RiskRows; i++)
            {
                int row = i;
                var b = MakeButton(_riskPage, RiskRowPrefix + i, "", 11, out var text);
                text.fontStyle = FontStyles.Normal;
                text.alignment = TextAlignmentOptions.MidlineLeft;
                text.richText = true;
                text.characterSpacing = 0;
                Fixed(b.gameObject, -1, 24);
                b.onClick.AddListener(() => { if (row < _riskBlocks.Count) FlyTo(_riskBlocks[row]); });
                _riskRows.Add((b, text));
            }
            Label(_riskPage, "PlanRiskNote", L.T("Ranked by heat exposure (residents × °C above the typical block). The list updates as you paint."),
                  10, HudStyle.Muted, wrap: true);
        }

        (RectTransform, TextMeshProUGUI) BarRow(Transform parent, string name, string label, Color color, bool bold = false)
        {
            var row = Row(parent, name, 16, 8);
            var l = Label(row, "Label", label, 11, bold ? HudStyle.Text : HudStyle.Muted, bold: bold);
            Fixed(l.gameObject, 100, 16);
            var track = Img(row, "Track", HudStyle.Track);
            Flex(track.gameObject);
            var fill = Img(track.transform, "Fill", color);
            var frt = fill.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = new Vector2(0f, 1f);
            frt.offsetMin = frt.offsetMax = Vector2.zero;
            var v = Label(row, "Value", "", 11, bold ? HudStyle.Good : HudStyle.Text, mono: true, bold: bold,
                          align: TextAlignmentOptions.MidlineRight);
            Fixed(v.gameObject, 62, 16);
            return (frt, v);
        }

        RectTransform MakePage(string name)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(_panel, false);
            Column(rt.gameObject, new RectOffset(0, 0, 0, 0), 6, fit: false);
            return rt;
        }

        internal void Tab(Button b, bool selected)
        {
            b.targetGraphic.color = selected ? HudStyle.Accent : HudStyle.Button;
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            label.color = selected ? HudStyle.AccentText : HudStyle.Text;
        }

        // ---------- primitives (as HudBuilder's, at runtime) ----------

        internal RectTransform Glass(Transform parent, string name)
        {
            var img = Img(parent, name, HudStyle.Glass, _solid);
            img.raycastTarget = true;   // no painting through the panel
            var frame = Img(img.transform, "Frame", HudStyle.Chrome, _frame);
            Overlay(frame.rectTransform);
            foreach (var c in new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) })
            {
                var br = Img(img.transform, "Bracket", HudStyle.ChromeBright, _bracket);
                br.type = Image.Type.Simple;
                var rt = br.rectTransform;
                rt.anchorMin = rt.anchorMax = c;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(12, 12);
                float sx = c.x == 0 ? 1 : -1, sy = c.y == 1 ? 1 : -1;
                rt.localScale = new Vector3(sx, sy, 1);
                rt.anchoredPosition = new Vector2(sx * 5f, -sy * 5f);
                Layout(br.gameObject).ignoreLayout = true;
            }
            return img.rectTransform;
        }

        internal Image Img(Transform parent, string name, Color color, Sprite sprite = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite ?? _solid;
            img.type = img.sprite != null && img.sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        internal Button MakeButton(Transform parent, string name, string text, float size, out TextMeshProUGUI label)
        {
            var img = Img(parent, name, HudStyle.Button);
            img.raycastTarget = true;
            var b = img.gameObject.AddComponent<Button>();
            var colors = b.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.7f, 1.7f, 1.7f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(1f, 1f, 1f, 0.35f);
            colors.fadeDuration = 0.08f;
            b.colors = colors;
            b.targetGraphic = img;
            var frame = Img(img.transform, "Frame", HudStyle.Chrome, _frame);
            Overlay(frame.rectTransform);
            label = Label(img.transform, "Label", text, size, HudStyle.Text, mono: true);
            label.fontStyle = FontStyles.UpperCase;
            label.alignment = TextAlignmentOptions.Center;
            label.characterSpacing = 1;
            var lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(8, 0);
            lr.offsetMax = new Vector2(-8, 0);
            img.gameObject.AddComponent<HudButtonFx>();
            return b;
        }

        internal TextMeshProUGUI Label(Transform parent, string name, string text, float size, Color color,
                              bool mono = false, bool bold = false, bool wrap = false,
                              TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.font = mono ? _mono : _sans;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.richText = true;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        internal void Section(Transform parent, string text)
        {
            var t = Label(parent, "Section", text, 10, HudStyle.ChromeBright, mono: true, bold: true);
            t.characterSpacing = 2;
            Fixed(t.gameObject, -1, 16);
        }

        internal void Divider(Transform parent) => Fixed(Img(parent, "Divider", HudStyle.Divider).gameObject, -1, 1);

        internal static RectTransform Row(Transform parent, string name, float height, float spacing)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            Fixed(rt.gameObject, -1, height);
            Layout(rt.gameObject).flexibleHeight = 0;
            return rt;
        }

        internal static void Column(GameObject go, RectOffset padding, float spacing, bool fit)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.padding = padding;
            v.spacing = spacing;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            if (fit) go.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        internal static void Overlay(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            Layout(rt.gameObject).ignoreLayout = true;
        }

        internal static void Fixed(GameObject go, float width, float height)
        {
            var le = Layout(go);
            if (width >= 0) { le.preferredWidth = width; le.minWidth = width; }
            if (height >= 0) { le.preferredHeight = height; le.minHeight = height; }
        }

        internal static void Flex(GameObject go) => Layout(go).flexibleWidth = 1;

        internal static LayoutElement Layout(GameObject go)
        {
            var le = go.GetComponent<LayoutElement>();
            return le != null ? le : go.AddComponent<LayoutElement>();
        }
    }
}
