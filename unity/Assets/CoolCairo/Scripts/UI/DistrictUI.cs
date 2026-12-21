using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CoolCairo
{
    // Behaviour for the district HUD built by HudBuilder (elements looked up by HudStyle names).
    // Every number shown comes from district.json (analysis notebooks) or the live InterventionModel.
    public partial class DistrictUI : MonoBehaviour
    {
        [SerializeField] DistrictView district;
        [SerializeField] InterventionBrush brush;
        [SerializeField] AnalysisFigure[] figures;   // the analysis maps per view (ProjectSetup)

        // True while the mouse is over any HUD element; the brush and camera ignore input then.
        public static bool PointerOverUI =>
            EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        // True while a text field (the ASK box) has the keyboard: the key shortcuts stand down.
        public static bool Typing
        {
            get
            {
                var sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                return sel != null && sel.GetComponent<TMP_InputField>() != null;
            }
        }

        readonly Dictionary<ViewMode, Button> _viewButtons = new Dictionary<ViewMode, Button>();
        readonly Dictionary<Intervention, Button> _toolButtons = new Dictionary<Intervention, Button>();
        readonly Dictionary<HeatPalette, Button> _paletteButtons = new Dictionary<HeatPalette, Button>();
        TextMeshProUGUI _viewHint, _toolHint, _brushValue, _legendTitle, _legendMin, _legendMax;
        TextMeshProUGUI _tooltipTitle, _tooltipBody;
        HudMotion _motion;

        // KPI readouts: the number glides to its new value and the card glows green when a
        // result improves (orange when it gets worse, e.g. while erasing).
        class Readout
        {
            public TextMeshProUGUI value, sub;
            public Image glow;
            public float shown, target, flash;
            public Color flashColor;
        }
        Readout _delta, _exposure, _residents;
        TextMeshProUGUI _kpiTitle;   // the temperature card's title: AVG, or TREATED with a plan
        float _beforeLst;
        bool _kpisReady;
        RawImage _legendRamp;
        GameObject _legendScale, _legendSwatches, _riskKeys, _growthKeys, _confidenceKeys, _legendPalettes, _treatmentKeys;
        RectTransform _tooltip, _canvas;
        Texture2D _rampTex;
        ViewMode _shownMode = (ViewMode)(-1);
        HeatPalette _shownPalette = (HeatPalette)(-1);
        MaterialSource _shownSource = (MaterialSource)(-1);

        // EnMAP / Sentinel-2 switch (built at runtime from the colour-scheme row): which data the
        // block materials and the cooling effects come from. Shown only where EnMAP exists.
        public const string SourceRow = "LegendSource";
        public const string SourceButtonPrefix = "SourceButton";
        readonly Dictionary<MaterialSource, Button> _sourceButtons = new Dictionary<MaterialSource, Button>();
        GameObject _legendSource;
        Intervention _shownTool = (Intervention)(-1);

        // Cool-roof coating switch (built at runtime like the source row): standard white 0.70 or a
        // high-performance (radiative-cooling) paint at 0.90, as a sensitivity test.
        public const string CoatingRow = "LegendCoating";
        public const string ClassRow = "LegendClasses", ClassButtonPrefix = "Classes_", ClassKeys = "RiskClassKeys";
        readonly Dictionary<RiskClassing, Button> _classButtons = new Dictionary<RiskClassing, Button>();
        GameObject _classRow, _classKeys;
        public const string DaysRow = "LegendDays", DaysButtonPrefix = "Days_", SpreadPlot = "SpreadPlot";
        readonly Button[] _daysButtons = new Button[3];
        GameObject _daysRow;
        bool _shownHotDays;
        RectTransform _spread, _spreadWhisker, _spreadBox, _spreadMedian, _spreadP95, _spreadShown;
        float _spreadLo, _spreadHi;
        RiskClassing _shownClassing;
        public const string CoatingButtonPrefix = "CoatingButton";
        public const string TreeAgeRow = "LegendTreeAge", TreeAgeButtonPrefix = "TreeAge_";
        readonly Dictionary<int, Button> _treeAgeButtons = new Dictionary<int, Button>();
        int _shownTreeYears = -1;
        readonly Dictionary<RoofCoating, Button> _coatingButtons = new Dictionary<RoofCoating, Button>();
        RoofCoating _shownCoating = (RoofCoating)(-1);

        // Analysis maps popup
        Button _figuresButton, _figurePrev, _figureNext, _undoButton;
        GameObject _figurePopup;
        ChartView _chart;
        TextMeshProUGUI _figureTag;

        // The hyperspectral caption from the chart's own numbers, so text and bars agree.
        string HyperspectralCaption(ChartData.Hyperspectral h)
        {
            var full = h.rows.FirstOrDefault(r => r.name == "EnMAP full spectrum");
            var s2 = h.rows.FirstOrDefault(r => r.name == "EnMAP reduced to Sentinel-2 bands");
            var hs = district.Data.hyperspectral;
            if (full == null || s2 == null || full.r2.Length == 0 || s2.r2.Length == 0 || hs == null) return null;
            return L.F($"How well each set of satellite data explains block surface temperature, tested on hidden 1, 2 and 3 km areas. On 1 km areas EnMAP's full spectrum reaches R² {full.r2[0]:0.00} vs {s2.r2[0]:0.00} for the same scene reduced to Sentinel-2's bands. One EnMAP scene, {hs.acquired}. {hs.attribution}.");
        }
        ChartData _charts;
        string _chartsFor;
        public ChartView Chart => _chart;
        public ChartData Charts
        {
            get
            {
                string key = CityCatalog.CairoSelected ? "cairo" : CityCatalog.Selected?.Key;
                if (_chartsFor != key) { _charts = key == null ? null : ChartData.Load(key); _chartsFor = key; }
                return _charts;
            }
        }
        public bool FiguresOpen => _figurePopup != null && _figurePopup.activeSelf;
        RectTransform _figureCard;
        RawImage _figureImage;
        AspectRatioFitter _figureFit;
        TextMeshProUGUI _figureTitle, _figureCount, _figureCaption, _figuresButtonLabel, _figureKeys;
        List<AnalysisFigure> _figuresShown = new List<AnalysisFigure>();
        int _figureIndex;

        void Start()
        {
            _canvas = (RectTransform)transform;
            foreach (ViewMode mode in System.Enum.GetValues(typeof(ViewMode)))
            {
                var b = Find<Button>(HudStyle.ViewButtonPrefix + mode);
                _viewButtons[mode] = b;
                b.onClick.AddListener(() => district.SetMode(mode));
            }
            // A district exported without growth data has no Growth view.
            _viewButtons[ViewMode.Growth].gameObject.SetActive(district.Data.HasGrowth);
            // An export without data-confidence labels has no Data confidence view (its row goes too).
            _viewButtons[ViewMode.Confidence].transform.parent.gameObject.SetActive(district.Data.HasQuality);
            AddScenarioTools();
            foreach (Intervention tool in System.Enum.GetValues(typeof(Intervention)))
            {
                var b = Find<Button>(HudStyle.ToolButtonPrefix + tool);
                _toolButtons[tool] = b;
                b.onClick.AddListener(() => brush.Tool = tool);
            }
            foreach (HeatPalette palette in System.Enum.GetValues(typeof(HeatPalette)))
            {
                var b = Find<Button>(HudStyle.PaletteButtonPrefix + palette);
                _paletteButtons[palette] = b;
                b.onClick.AddListener(() => district.SetPalette(palette));
            }
            _figuresButton = Find<Button>(HudStyle.FiguresButton);
            _figuresButtonLabel = _figuresButton.GetComponentInChildren<TextMeshProUGUI>();
            _figuresButton.onClick.AddListener(OpenFigures);
            _figurePopup = Find<RectTransform>(HudStyle.FigurePopup).gameObject;
            _figureCard = Find<RectTransform>(HudStyle.FigureCard);
            _figureImage = Find<RawImage>(HudStyle.FigureImage);
            _figureFit = _figureImage.GetComponent<AspectRatioFitter>();
            _figureTitle = Find<TextMeshProUGUI>(HudStyle.FigureTitle);
            _figureCount = Find<TextMeshProUGUI>(HudStyle.FigureCount);
            _figureCaption = Find<TextMeshProUGUI>(HudStyle.FigureCaption);
            _figureTag = Find<TextMeshProUGUI>("FigureTag");
            _figurePrev = Find<Button>(HudStyle.FigurePrev);
            _figureNext = Find<Button>(HudStyle.FigureNext);
            _figureKeys = Find<TextMeshProUGUI>(HudStyle.FigureKeys);
            _figurePrev.onClick.AddListener(() => ShowFigure(_figureIndex - 1));
            _figureNext.onClick.AddListener(() => ShowFigure(_figureIndex + 1));
            Find<Button>(HudStyle.FigureClose).onClick.AddListener(CloseFigures);
            _figurePopup.SetActive(false);
            var globeButton = Find<Button>(HudStyle.GlobeButton);
            // Exit sits right of GLOBE, styled like it; both ask first (ConfirmPopup).
            var exitButton = Instantiate(globeButton, globeButton.transform.parent);
            exitButton.name = HudStyle.ExitButton;
            exitButton.GetComponentInChildren<TextMeshProUGUI>().text = L.T("EXIT");
            exitButton.onClick.AddListener(AskExit);
            globeButton.onClick.AddListener(AskGlobe);
            Find<Button>(HudStyle.ResetButton).onClick.AddListener(() => district.Model.ResetAll());
            _undoButton = Find<Button>(HudStyle.UndoButton);
            _undoButton.onClick.AddListener(() => district.Model.Undo());
            var modelPanel = Find<RectTransform>(HudStyle.ModelPanel).gameObject;
            var modelButton = Find<Button>(HudStyle.ModelButton);
            modelButton.onClick.AddListener(() =>
            {
                modelPanel.SetActive(!modelPanel.activeSelf);
                modelButton.GetComponentInChildren<TextMeshProUGUI>().text = modelPanel.activeSelf ? "[−]" : "[+]";
            });
            var slider = Find<Slider>(HudStyle.BrushSlider);
            slider.SetValueWithoutNotify(brush.Radius);
            slider.onValueChanged.AddListener(v => { brush.Radius = Mathf.RoundToInt(v); ShowBrush(); });

            _viewHint = Find<TextMeshProUGUI>(HudStyle.ViewHint);
            _toolHint = Find<TextMeshProUGUI>(HudStyle.ToolHint);
            _brushValue = Find<TextMeshProUGUI>(HudStyle.BrushValue);
            _delta = Kpi(HudStyle.KpiDelta);
            _kpiTitle = FindIn<TextMeshProUGUI>(Find<RectTransform>(HudStyle.KpiDelta), "Title");
            _exposure = Kpi(HudStyle.KpiExposure);
            _residents = Kpi(HudStyle.KpiResidents);
            _legendTitle = Find<TextMeshProUGUI>(HudStyle.LegendTitle);
            _legendMin = Find<TextMeshProUGUI>(HudStyle.LegendMin);
            _legendMax = Find<TextMeshProUGUI>(HudStyle.LegendMax);
            _legendRamp = Find<RawImage>(HudStyle.LegendRamp);
            _legendScale = Find<RectTransform>(HudStyle.LegendScale).gameObject;
            _legendSwatches = Find<RectTransform>(HudStyle.LegendSwatches).gameObject;
            _legendPalettes = Find<RectTransform>(HudStyle.LegendPalettes).gameObject;
            BuildSourceRow();
            BuildCoatingRow();
            BuildTreeAgeRow();
            BuildClassRow();
            BuildDaysRow();
            BuildLayerRows();
            _tooltip =Find<RectTransform>(HudStyle.Tooltip);
            _tooltipTitle = Find<TextMeshProUGUI>(HudStyle.TooltipTitle);
            _tooltipBody = Find<TextMeshProUGUI>(HudStyle.TooltipBody);
            _tooltipBody.richText = true;
            BuildSpreadPlot();

            _rampTex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _legendRamp.texture = _rampTex;
            BuildSwatches();
            _riskKeys = BuildKeys("RiskKeys", _legendScale.transform.GetSiblingIndex() + 1,
                                  (L.T("No excess heat (at or below typical)"), DistrictView.NoExcessHeat),
                                  (L.T("No residents"), DistrictView.NoResidents));
            _growthKeys = BuildKeys("GrowthKeys", _legendScale.transform.GetSiblingIndex() + 1,
                                    district.GrowthLegend().ToArray());
            _confidenceKeys = BuildKeys("ConfidenceKeys", _legendScale.transform.GetSiblingIndex() + 1,
                                        district.ConfidenceLegend().ToArray());
            // Key to the rings around painted blocks, in every view once something is painted.
            _treatmentKeys = BuildKeys(HudStyle.TreatmentKeys, _legendPalettes.transform.GetSiblingIndex(),
                TreatmentOverlay.Measures.Select(m => (L.F($"Ring: {L.T(m.label).ToLowerInvariant()}"), m.color)).ToArray());
            _treatmentKeys.SetActive(false);
            Find<TextMeshProUGUI>(HudStyle.ModelText).text = ModelSummary();
            var d = district.Data;
            bool cairo = CityCatalog.CairoSelected;
            string place = cairo ? L.T("EAST CAIRO") : d.CityName.ToUpperInvariant();
            Find<TextMeshProUGUI>(HudStyle.Subtitle).text =
                L.F($"{place} · {d.rows}×{d.cols} BLOCKS @ {d.blockSize:0} M · SUMMER 2023–25 · <color={d.TrustColor}>{d.TrustLabel}</color>");
            // Top bar title names the district shown (built as "[ COOLCAIRO // NASR CITY ]").
            var title = FindIn<TextMeshProUGUI>(Find<RectTransform>(HudStyle.TopBar), "Title");
            if (title != null) title.text = $"[ COOLCAIRO <color=#4FD6FF>//</color> {L.Place(d.name).ToUpperInvariant()} ]";
            _motion = GetComponent<HudMotion>();
            _motion.SetTicker(Ticker());

            district.Model.Changed += RefreshKpis;
            ShowBrush();
            RefreshKpis();

            // Plan results panel (built at runtime in the same style); P opens it too.
            var controls = Find<TextMeshProUGUI>(HudStyle.Controls);
            // The key list placed in the scene, translated before more lines are added to it.
            if (L.TryExact(controls.text, out var keysAr)) controls.text = keysAr;
            controls.text += "\n" + L.T("<color=#E6F1FF>P          </color>plan results panel");
            controls.text += "\n" + L.T("<color=#E6F1FF>C          </color>roof coating: white / cooling paint");
            controls.text += "\n" + L.T("<color=#E6F1FF>H          </color>hide / show all panels");
            controls.text += "\n" + L.T("<color=#E6F1FF>B          </color>before / after view");
            controls.text += "\n" + L.T("<color=#E6F1FF>T          </color>flip sides (flip view)");
            var dash = gameObject.AddComponent<PlanDashboard>();
            dash.Init(district, _legendTitle.font, _tooltipBody.font, Find<RectTransform>(HudStyle.KpiDelta));
            _confirm = gameObject.AddComponent<ConfirmPopup>();
            _confirm.Init(dash);
            // ASK: offline questions about the district, the plan and the app (rule-based, no AI model).
            gameObject.AddComponent<AssistantPanel>().Init(district, dash, this, brush);
            // Before/after: today or a saved plan beside the plan on screen (rows on the colour key).
            gameObject.AddComponent<SwipeView>().Init(district, Find<RectTransform>(HudStyle.Legend), _tooltipBody.font,
                                                      GetComponent<CanvasScaler>());
            // I or DETAILS on a pinned card: everything about the block in a big window (v1.6).
            _details = gameObject.AddComponent<BlockDetails>();
            _details.Init(district, this, dash);
            if (_spread != null) _spread.gameObject.SetActive(false);
            _detailsButton = dash.MakeButton(_tooltip, "BlockCardDetails", L.T("DETAILS  ▸"), 10, out _);
            PlanDashboard.Fixed(_detailsButton.gameObject, -1, 24);
            _detailsButton.onClick.AddListener(() => { if (_pinned >= 0) _details.Show(_pinned); });
            _detailsButton.gameObject.SetActive(false);
            // Click a result card: what drives it (formula, histogram, the blocks behind it).
            gameObject.AddComponent<KpiDrill>().Init(district, dash);
            // TOOLS (before the folds, so its button moves with ASK and PLAN RESULTS): lasso selection, block filter, plan files, exports.
            gameObject.AddComponent<PlanTools>().Init(district, dash, this, brush);
            // Every panel folds to its title with [−] / [+]; H hides them all.
            gameObject.AddComponent<PanelFolds>().Init(modelButton, modelPanel, _tooltipBody.font);
            // (i) on the colour key: the shown layer's source, dates, resolution and known error.
            gameObject.AddComponent<LayerInfo>().Init(district, modelButton, _tooltip, Find<RectTransform>(HudStyle.Legend));
            controls.text += "\n" + L.T("<color=#E6F1FF>L          </color>lasso: select blocks (Tools)");
            // F5: present mode, the district's story step by step with the panels hidden.
            gameObject.AddComponent<PresentMode>().Init(district, _legendTitle.font, _tooltipBody.font, GetComponent<CanvasScaler>());
            controls.text += "\n" + L.T("<color=#E6F1FF>F5         </color>present mode");
            controls.text += "\n" + L.T("<color=#E6F1FF>1 / 2 / 3  </color>camera: 3D / top (north up) / low");
            controls.text += "\n" + L.T("<color=#E6F1FF>R          </color>residents as dots (Tools)");
            controls.text += "\n" + L.T("<color=#E6F1FF>M          </color>mouse drag: move the map / paint");
            // Spot check (v1.12): before the menu, which offers it and reads its tally.
            _spotCheck = gameObject.AddComponent<SpotCheck>();
            _spotCheck.Init(district, dash);
            // Plan Review (v1.13, in development): only where its data exists (New Cairo).
            gameObject.AddComponent<PlanReview>().Init(district, dash);
            // MENU (v1.6): data confidence, model notes, controls and settings leave the sidebar for one big window.
            gameObject.AddComponent<GameMenu>().Init(district, this, dash, GetComponent<PanelFolds>(),
                                                     Find<TextMeshProUGUI>(HudStyle.ModelText), controls);
            // Clean map + slim dock (v1.6): one panel at a time, opened from a column on the left edge.
            gameObject.AddComponent<GameDock>().Init(dash, GetComponent<PanelFolds>());
            BuildPhotoButton(dash);
            _figurePopup.transform.SetAsLastSibling();   // the analysis window covers the dock too
            _tooltip.SetAsLastSibling();
        }

        ConfirmPopup _confirm;

        // What would be lost by leaving, in plain words.
        string Unsaved()
        {
            var review = GetComponent<PlanReview>();
            bool drawn = review != null && review.Available && review.Model.Count > 0;
            return district.Model.HasPlan ? L.T("The plan on the map will be lost unless you saved it (Tools, Save plan).")
                 : drawn ? L.T("The compound you drew or opened will be cleared.") : L.T("Nothing on this map will be lost.");
        }

        void AskGlobe() => _confirm.Ask(L.T("Go back to the globe?"), L.F($"You will leave {district.Data.name}. {Unsaved()}"),
                                        L.T("Go to globe"), L.T("Stay here"), () => SceneManager.LoadScene(0));

        internal void AskExit() => _confirm.Ask(ConfirmPopup.ExitTitle, L.F($"The app will close. {Unsaved()}"),
                                                ConfirmPopup.ExitYes, ConfirmPopup.ExitNo, QuitGuard.Quit);

        void OnDestroy()
        {
            if (district != null && district.Model != null) district.Model.Changed -= RefreshKpis;
        }

        void Update()
        {
            SyncPhotoButton();
            if (district.Model.Source != _shownSource) ShowSource();
            if (district.Model.Coating != _shownCoating) ShowCoating();
            if (district.Model.TreeYears != _shownTreeYears) ShowTreeAge();
            if (district.Classing != _shownClassing || _classKeys == null) ShowClasses();
            if (district.HotDays != _shownHotDays) ShowDays();
            UpdateLayers();
            // Mode and tool can also change from code (e.g. the soak test), so poll them.
            if (district.Mode != _shownMode || district.Palette != _shownPalette) ShowView(district.Mode);
            if (brush.Tool != _shownTool) ShowTool(brush.Tool);
            if (_figurePopup.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) CloseFigures();
                if (Input.GetKeyDown(KeyCode.RightArrow)) ShowFigure(_figureIndex + 1);
                if (Input.GetKeyDown(KeyCode.LeftArrow)) ShowFigure(_figureIndex - 1);
            }
            else if (Typing) { }
            else if (Input.GetKeyDown(KeyCode.C))
                district.Model.Coating = district.Model.Coating == RoofCoating.Standard
                    ? RoofCoating.CoolingPaint : RoofCoating.Standard;
            else if (Input.GetKeyDown(KeyCode.Z) &&
                     (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                      Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)))
                district.Model.Undo();
            _undoButton.interactable = district.Model.CanUndo;
            AnimateKpis();
            UpdateTooltip();
        }

        // ---------- material source (EnMAP / Sentinel-2) ----------

        void BuildSourceRow()
        {
            _legendSource = Instantiate(_legendPalettes, _legendPalettes.transform.parent);
            _legendSource.name = SourceRow;
            _legendSource.transform.SetSiblingIndex(_legendPalettes.transform.GetSiblingIndex());
            var label = _legendSource.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel");
            label.text = L.T("DATA");
            var buttons = _legendSource.GetComponentsInChildren<Button>(true);
            var sources = new[] { (MaterialSource.Enmap, "EnMAP"), (MaterialSource.Sentinel2, "Sentinel-2") };
            for (int k = 0; k < buttons.Length; k++)
            {
                if (k >= sources.Length) { Destroy(buttons[k].gameObject); continue; }
                var (source, text) = sources[k];
                var b = buttons[k];
                b.name = SourceButtonPrefix + source;
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => district.Model.Source = source);
                b.GetComponentInChildren<TextMeshProUGUI>().text = text;
                _sourceButtons[source] = b;
            }
            _legendSource.SetActive(district.Data.HasEnmap);
        }

        // ---------- heat-risk classes (smooth / 5 fixed / equal count), app v1.5 ----------

        void BuildClassRow()
        {
            _classRow = Instantiate(_legendPalettes, _legendPalettes.transform.parent);
            _classRow.name = ClassRow;
            _classRow.transform.SetSiblingIndex(_legendPalettes.transform.GetSiblingIndex());
            _classRow.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel").text = L.T("CLASSES");
            var buttons = _classRow.GetComponentsInChildren<Button>(true);
            var options = new[] { (RiskClassing.Smooth, L.T("Smooth")), (RiskClassing.Fixed, L.T("5 steps")), (RiskClassing.EqualCount, L.T("Same count")) };
            for (int k = 0; k < buttons.Length; k++)
            {
                if (k >= options.Length) { Destroy(buttons[k].gameObject); continue; }
                var (c, text) = options[k];
                var b = buttons[k];
                b.name = ClassButtonPrefix + c;
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => district.SetRiskClassing(c));
                b.GetComponentInChildren<TextMeshProUGUI>().text = text;
                _classButtons[c] = b;
            }
            _classRow.SetActive(false);
        }

        // Typical (median) or hottest days (95th percentile) in the Surface heat view.
        void BuildDaysRow()
        {
            _daysRow = Instantiate(_legendPalettes, _legendPalettes.transform.parent);
            _daysRow.name = DaysRow;
            _daysRow.transform.SetSiblingIndex(_legendPalettes.transform.GetSiblingIndex() + 1);
            _daysRow.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel").text = L.T("DAYS");
            var buttons = _daysRow.GetComponentsInChildren<Button>(true);
            int pct = district.Data.hotDays?.percentile ?? 95;
            // v1.12: a third option steps through the clear summer scenes one by one.
            var options = new List<(int kind, string text)> { (0, L.T("Typical")), (1, L.F($"Hottest {100 - pct}%")) };
            if (district.Data.HasScenes) options.Add((2, L.T("Each scene")));
            for (int k = 0; k < buttons.Length; k++)
            {
                if (k >= options.Count) { Destroy(buttons[k].gameObject); continue; }
                var (kind, text) = options[k];
                var b = buttons[k];
                b.name = DaysButtonPrefix + (kind == 2 ? "Scene" : kind == 1 ? "Hottest" : "Typical");
                b.onClick.RemoveAllListeners();
                if (kind == 2) b.onClick.AddListener(() => district.SetScene(Mathf.Max(0, district.Scene)));
                else b.onClick.AddListener(() => district.SetHotDays(kind == 1));
                b.GetComponentInChildren<TextMeshProUGUI>().text = text;
                _daysButtons[k] = b;
            }
            _daysRow.SetActive(false);
        }

        void ShowDays()
        {
            _shownHotDays = district.HotDays;
            bool scene = district.Scene >= 0;
            Highlight(_daysButtons[0], !_shownHotDays && !scene);
            Highlight(_daysButtons[1], _shownHotDays && !scene);
            if (_daysButtons[2] != null) Highlight(_daysButtons[2], scene);
            ShowLegend(district.Mode);
        }

        // A small box plot in the block card: the block's temperature across the summer scenes
        // (whiskers min–max, box the middle half, white tick the median, orange the hottest days)
        // on the district's own scale.
        void BuildSpreadPlot()
        {
            var d = district.Data;
            if (!d.HasHotDays) return;
            var lo = new List<float>();
            var hi = new List<float>();
            for (int i = 0; i < d.BlockCount; i++)
                if (district.Model.IsValid(i) && d.blocks.lstMinC[i] > -100f) { lo.Add(d.blocks.lstMinC[i]); hi.Add(d.blocks.lstMaxC[i]); }
            lo.Sort(); hi.Sort();
            _spreadLo = Mathf.Floor(lo[(int)(0.02f * (lo.Count - 1))]);
            _spreadHi = Mathf.Ceil(hi[(int)(0.98f * (hi.Count - 1))]);
            var solid = _tooltip.GetComponent<Image>().sprite;
            RectTransform Bar(Transform parent, string name, Color c)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                var img = go.GetComponent<Image>();
                img.sprite = solid;
                img.type = Image.Type.Simple;
                img.color = c;
                img.raycastTarget = false;
                return (RectTransform)go.transform;
            }
            _spread = Bar(_tooltip, SpreadPlot, new Color(1f, 1f, 1f, 0.06f));
            var le = _spread.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = le.minHeight = 14;
            _spreadWhisker = Bar(_spread, "Whisker", new Color(0.56f, 0.64f, 0.75f));
            _spreadBox = Bar(_spread, "Box", new Color(0.31f, 0.84f, 1f, 0.55f));
            _spreadMedian = Bar(_spread, "Median", Color.white);
            _spreadP95 = Bar(_spread, "Hottest", new Color(1f, 0.54f, 0.24f));
            _spreadShown = Bar(_spread, "Shown", new Color(1f, 1f, 1f, 0f));
        }

        void PlaceSpread(RectTransform r, float a, float b, float y0, float y1)
        {
            float u0 = Mathf.InverseLerp(_spreadLo, _spreadHi, a), u1 = Mathf.InverseLerp(_spreadLo, _spreadHi, b);
            if (u1 - u0 < 0.008f) { float m = (u0 + u1) / 2f; u0 = m - 0.004f; u1 = m + 0.004f; }
            r.anchorMin = new Vector2(u0, y0);
            r.anchorMax = new Vector2(u1, y1);
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        // The card's spread line (text) and box plot, or nothing without per-scene data.
        public string SpreadText(int h)
        {
            var d = district.Data;
            bool has = d.HasHotDays && d.blocks.lstP95C[h] > -100f;
            if (_spread != null) _spread.gameObject.SetActive(has);
            if (!has) return "";
            var b = d.blocks;
            float shift = district.Model.DeltaLst(h);
            PlaceSpread(_spreadWhisker, b.lstMinC[h], b.lstMaxC[h], 0.45f, 0.55f);
            PlaceSpread(_spreadBox, b.lstP25C[h], b.lstP75C[h], 0.15f, 0.85f);
            PlaceSpread(_spreadMedian, b.lstC[h], b.lstC[h], 0f, 1f);
            PlaceSpread(_spreadP95, b.lstP95C[h], b.lstP95C[h], 0f, 1f);
            string head = shift < -0.05f
                ? L.F($"Hottest days <color=#FF8A3D>{b.lstP95C[h]:0.0} °C</color> ({d.hotDays.percentile}th pct. of {b.lstScenes[h]} clear scenes) · middle half {b.lstP25C[h]:0.0}–{b.lstP75C[h]:0.0} °C (before the plan; it cools each day by about {-shift:0.0} °C)")
                : L.F($"Hottest days <color=#FF8A3D>{b.lstP95C[h]:0.0} °C</color> ({d.hotDays.percentile}th pct. of {b.lstScenes[h]} clear scenes) · middle half {b.lstP25C[h]:0.0}–{b.lstP75C[h]:0.0} °C");
            return head + "\n" +
                   L.F($"<size=85%><color=#8FA3BF>Spread {_spreadLo:0}–{_spreadHi:0} °C: whiskers coolest–hottest scene, box middle half, white median, orange hottest days</color></size>");
        }

        void ShowClasses()
        {
            _shownClassing = district.Classing;
            foreach (var kv in _classButtons) Highlight(kv.Value, kv.Key == _shownClassing);
            if (_classKeys != null) Destroy(_classKeys);
            _classKeys = BuildKeys(ClassKeys, _legendScale.transform.GetSiblingIndex() + 1, district.RiskClassLegend().ToArray());
            ShowLegend(district.Mode);
        }

        // ---------- cool-roof coating (standard / high-performance) ----------

        void BuildCoatingRow()
        {
            var row = Instantiate(_legendPalettes, _legendPalettes.transform.parent);
            row.name = CoatingRow;
            row.transform.SetSiblingIndex(_legendPalettes.transform.GetSiblingIndex());
            var label = row.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel");
            label.text = L.T("ROOF COAT");
            var buttons = row.GetComponentsInChildren<Button>(true);
            var coatings = new[]
            {
                (RoofCoating.Standard, L.F($"White {InterventionModel.StandardCoatingAlbedo:0.00}")),
                (RoofCoating.HighPerformance, L.F($"White {InterventionModel.HighPerformanceCoatingAlbedo:0.00}")),
                (RoofCoating.CoolingPaint, L.T("Cooling")),
            };
            for (int k = 0; k < buttons.Length; k++)
            {
                if (k >= coatings.Length) { Destroy(buttons[k].gameObject); continue; }
                var (coating, text) = coatings[k];
                var b = buttons[k];
                b.name = CoatingButtonPrefix + coating;
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => district.Model.Coating = coating);
                b.GetComponentInChildren<TextMeshProUGUI>().text = text;
                _coatingButtons[coating] = b;
            }
        }

        // Tree age (v1.5): the plan's trees 1, 10 or 20 years after planting (20 = mature, the default).
        void BuildTreeAgeRow()
        {
            var row = Instantiate(_legendPalettes, _legendPalettes.transform.parent);
            row.name = TreeAgeRow;
            row.transform.SetSiblingIndex(_legendPalettes.transform.GetSiblingIndex());
            var label = row.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel");
            label.text = L.T("TREE AGE");
            var buttons = row.GetComponentsInChildren<Button>(true);
            var ages = InterventionModel.TreeAges;
            for (int k = 0; k < buttons.Length; k++)
            {
                if (k >= ages.Length) { Destroy(buttons[k].gameObject); continue; }
                int years = ages[k];
                var b = buttons[k];
                b.name = TreeAgeButtonPrefix + years;
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => district.Model.TreeYears = years);
                b.GetComponentInChildren<TextMeshProUGUI>().text =
                    years >= InterventionModel.MatureTreeYears ? L.T("Mature") : L.F($"{years} y");
                _treeAgeButtons[years] = b;
            }
        }

        static string TreeAgeNote(InterventionModel model) =>
            model.TreeYears >= InterventionModel.MatureTreeYears ? "" :
            " " + L.F($"<color=#FFB547>At {model.TreeYears} y: {model.TreeGrowth:P0} of mature shade (crown 1.2 → 6 m over 20 y, assumed).</color>");

        void ShowTreeAge()
        {
            _shownTreeYears = district.Model.TreeYears;
            foreach (var kv in _treeAgeButtons) Highlight(kv.Value, kv.Key == _shownTreeYears);
            ShowTool(brush.Tool);
        }

        void ShowCoating()
        {
            _shownCoating = district.Model.Coating;
            foreach (var kv in _coatingButtons) Highlight(kv.Value, kv.Key == _shownCoating);
            ShowTool(brush.Tool);
        }

        // The source changed (button or code): every text and key that names materials follows.
        void ShowSource()
        {
            _shownSource = district.Model.Source;
            foreach (var kv in _sourceButtons) Highlight(kv.Value, kv.Key == _shownSource);
            foreach (Transform row in _legendSwatches.transform) Destroy(row.gameObject);
            _legendSwatches.transform.DetachChildren();
            BuildSwatches();
            Find<TextMeshProUGUI>(HudStyle.ModelText).text = ModelSummary();
            _motion.SetTicker(Ticker());
            ShowView(district.Mode);
            ShowTool(brush.Tool);
        }

        // ---------- sidebar ----------

        void ShowView(ViewMode mode)
        {
            _shownMode = mode;
            _shownPalette = district.Palette;
            foreach (var kv in _viewButtons) Highlight(kv.Value, kv.Key == mode);
            foreach (var kv in _paletteButtons) Highlight(kv.Value, kv.Key == district.Palette);
            var m = district.Data.model;
            _viewHint.text = mode switch
            {
                ViewMode.Materials => district.Model.UsesEnmap
                    ? (district.Data.enmap.LibraryCheckedHere
                        ? L.F($"What surfaces are made of, per 90 m block, from hyperspectral EnMAP ({district.Data.enmap.acquired}): every pixel unmixed into sand, pale roof, dusty roof, asphalt, vegetation and shade with our spectral library ({district.Data.enmap.libraryPixels} pixels, each checked by eye).")
                        : L.F($"What surfaces are made of, per 90 m block, from hyperspectral EnMAP ({district.Data.enmap.acquired}): every pixel unmixed into sand, pale roof, dusty roof, asphalt, vegetation and shade with our spectral library borrowed from Cairo ({district.Data.enmap.libraryPixels} pixels checked by eye there; not yet checked here)."))
                    : L.T("What surfaces are made of, per 90 m block (Sentinel-2, summer 2023–25): dark vs pale roofs, asphalt, sand and greenery."),
                ViewMode.Heat => L.T("Land surface temperature per 90 m block: median of summer 2023–25 Landsat 8/9 scenes. Surface, not air, temperature."),
                ViewMode.Growth => GrowthHint(),
                ViewMode.Confidence => ConfidenceHint(district.Data),
                _ => L.F($"Heat exposure = residents × °C above {m.heatReferenceC:0.0} °C, the typical {(CityCatalog.CairoSelected ? L.T("east-Cairo") : district.Data.CityName)} block. Residents: {(district.Data.ResidentsFromGhsl ? "GHS-POP 2025" : "WorldPop 2024")}."),
            };
            ShowLegend(mode);

            int count = FiguresFor(mode).Count;
            _figuresButton.gameObject.SetActive(count > 0);
            _figuresButtonLabel.text = count == 1 ? L.T("Analysis map for this view  ›") : L.F($"Analysis maps for this view ({count})  ›");
        }

        // ---------- analysis maps ----------

        // Cairo's analysis maps come with the scene (the report's figures); every other city has
        // its own set in Resources/Districts/<key>/, drawn by the same code (city_figures.py).
        AnalysisFigure[] _cityFigures, _cairoFigures;

        // Maps drawn with both models come in twins, "<name>" (Sentinel-2) and "<name>_enmap"
        // (v1.4): each shows only while the materials button is on its model.
        List<AnalysisFigure> FiguresFor(ViewMode mode)
        {
            var all = CityCatalog.CairoSelected ? _cairoFigures ??= WithEnmapTwins(figures ?? new AnalysisFigure[0], "cairo", district.Data)
                    : _cityFigures ??= CityFigures(CityCatalog.Selected, district.Data);
            bool enmap = district.Model.UsesEnmap;
            var names = new HashSet<string>(all.Where(f => f.image != null).Select(f => f.image.name));
            bool Shown(AnalysisFigure f)
            {
                string n = f.image.name;
                if (n.EndsWith(EnmapSuffix)) return enmap;
                return !(enmap && names.Contains(n + EnmapSuffix));
            }
            var list = all.Where(f => f.view == mode && f.image != null && Shown(f)).ToList();
            // First page (v1.6): the district's satellite photo against this view's layer, swiped.
            var photo = DistrictPhoto;
            if (photo != null && mode != ViewMode.Confidence)
                list.Insert(0, new AnalysisFigure
                {
                    view = mode, image = photo,
                    title = L.F($"Satellite photo vs {ViewTitle(mode)}: drag to compare"),
                    caption = L.F($"Left of the line: Sentinel-2 photo of this district ({PhotoDate}, 10 m). Right: the app's {ViewTitle(mode).ToLowerInvariant()} layer as it is on the map now, one colour per 90 m block, with any plan you painted. Drag anywhere on the picture to move the line. Contains modified Copernicus Sentinel data."),
                });
            return list;
        }

        Texture2D _photo;
        string _photoFor;
        public const string PhotoButtonName = "PhotoGroundButton";
        Button _photoButton;
        TextMeshProUGUI _photoLabel;

        // Under "Analysis maps": the satellite photo as the ground, buildings keep the layer.
        void BuildPhotoButton(PlanDashboard dash)
        {
            var side = _figuresButton.transform.parent;
            _photoButton = dash.MakeButton(side, PhotoButtonName, "", 12, out _photoLabel);
            _photoButton.transform.SetSiblingIndex(_figuresButton.transform.GetSiblingIndex() + 1);
            PlanDashboard.Fixed(_photoButton.gameObject, -1, 34);
            _photoButton.gameObject.SetActive(false);
            _photoButton.onClick.AddListener(() => { district.SetPhotoGround(!district.PhotoGround); SyncPhotoButton(); });
            SyncPhotoButton();
        }

        // Called every frame; changes things only when the city or the toggle changed.
        void SyncPhotoButton()
        {
            if (_photoButton == null) return;
            var photo = DistrictPhoto;
            if (photo != _photoApplied)
            {
                district.SetPhotoTexture(photo);
                _photoApplied = photo;
                _photoButton.gameObject.SetActive(photo != null);
                _photoShownOn = null;
            }
            if (_photoShownOn == district.PhotoGround) return;
            _photoShownOn = district.PhotoGround;
            _photoLabel.text = district.PhotoGround ? L.T("Satellite photo ground: ON") : L.T("Satellite photo ground: OFF");
            _photoLabel.color = district.PhotoGround ? HudStyle.Accent : HudStyle.Text;
        }
        Texture2D _photoApplied;
        bool? _photoShownOn;
        Texture2D _layer;
        public Texture2D DistrictPhoto
        {
            get
            {
                string key = CityCatalog.CairoSelected ? "cairo" : CityCatalog.Selected?.Key;
                if (_photoFor != key)
                {
                    _photo = key == null ? null : Resources.Load<Texture2D>($"Districts/{key}/{ChartView.PhotoName}");
                    _photoFor = key;
                }
                return _photo;
            }
        }

        string PhotoDate => district.Data.flyIn != null && !string.IsNullOrEmpty(district.Data.flyIn.date) ? district.Data.flyIn.date : L.T("summer");

        public static string ViewTitle(ViewMode m) => m switch
        {
            ViewMode.Materials => L.T("Materials"), ViewMode.Heat => L.T("Surface heat"), ViewMode.Risk => L.T("Heat risk"),
            ViewMode.Growth => L.T("Growth"), _ => L.T("Data confidence"),
        };

        // The map's block colours as a texture, one pixel per block (row 0 = south, as the photo's bottom).
        Texture2D LayerTexture()
        {
            var d = district.Data;
            if (_layer == null || _layer.width != d.cols || _layer.height != d.rows)
                _layer = new Texture2D(d.cols, d.rows, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[d.BlockCount];
            for (int i = 0; i < px.Length; i++)
            {
                var c = district.GroundShown(i);
                px[i] = d.blocks.valid[i] == 1 ? new Color32(c.r, c.g, c.b, 255) : new Color32(0, 0, 0, 0);
            }
            _layer.SetPixels32(px);
            _layer.Apply();
            return _layer;
        }

        public const string EnmapSuffix = "_enmap";

        // The EnMAP model's model-fit and measures maps (report/enmap_figures.py), each placed
        // right after its Sentinel-2 twin.
        public static AnalysisFigure[] WithEnmapTwins(AnalysisFigure[] list, string key, DistrictData d)
        {
            if (!d.HasEnmap) return list;
            var e = d.enmap;
            Texture2D Img(string file) => Resources.Load<Texture2D>($"Districts/{key}/{file}");
            string borrowed = e.LibraryCheckedHere ? L.F($"its own library of {e.libraryPixels} pixels, each checked by eye")
                                                   : L.F($"Cairo's library ({e.libraryPixels} pixels checked by eye in Cairo, not yet here)");
            var twins = new Dictionary<string, AnalysisFigure>
            {
                ["fig3_model_fit"] = new AnalysisFigure
                {
                    view = ViewMode.Heat, image = Img("fig3_model_fit_enmap"),
                    title = L.F($"Heat model v{Mathf.Max(e.modelVersion, 2)} (EnMAP): tested on areas it never saw"),
                    caption = L.F($"Measured vs predicted block surface temperature, with whole 1 km areas hidden while the model learned. Inputs: EnMAP material fractions{(e.UsesSpectrum ? L.T(", the full EnMAP spectrum") : "")} and three SWIR absorption depths, seen through Landsat's ~100 m thermal footprint, plus roof cover and building height. R² {e.r2Enmap:0.00} vs {e.r2Sentinel2:0.00} for the first Sentinel-2 model on the same {e.modelBlocks:N0} blocks. Materials from {borrowed}. Contains modified EnMAP data © DLR [{e.acquired.Substring(0, 4)}]."),
                },
                ["fig5_interventions"] = new AnalysisFigure
                {
                    view = ViewMode.Risk, image = Img("fig5_interventions_enmap"),
                    title = L.T("What each cooling measure would do (EnMAP model)"),
                    caption = L.F($"Change in {L.Place(d.name)}'s heat exposure with the EnMAP model. Blue: each measure at full adoption in every block. Orange: {L.Place(e.targetedMeasures)} on only the riskiest third of blocks; the black line runs from weak to strong evidence (every effect at the low and the high end of its range)."),
                },
            };
            var result = new List<AnalysisFigure>();
            foreach (var f in list)
            {
                result.Add(f);
                if (f.image != null && twins.TryGetValue(f.image.name, out var t) && t.image != null) result.Add(t);
            }
            return result.ToArray();
        }

        public static AnalysisFigure[] CityFigures(CityCatalog.City city, DistrictData d)
        {
            Texture2D Img(string file) => Resources.Load<Texture2D>($"Districts/{city.Key}/{file}");
            AnalysisFigure F(ViewMode view, string file, string title, string caption) =>
                new AnalysisFigure { view = view, image = Img(file), title = title, caption = caption };
            string district = L.F($"{L.Place(d.name)} from the analysis: (a) Sentinel-2 summer photo, (b) surface materials at 10 m, (c) summer surface temperature per 90 m block, (d) heat risk: residents × °C above the typical block. White blocks in (d) are cooler than typical.");
            // With EnMAP (v1.4) the app's model is the EnMAP one; these two maps still show the
            // first, Sentinel-2 model, and say so.
            bool s2 = d.HasEnmap;
            var list = new List<AnalysisFigure>
            {
                F(ViewMode.Materials, "fig2_district", L.F($"{L.Place(d.name)}: photo, materials, heat and risk"), district),
                F(ViewMode.Heat, "fig1_study_area", L.F($"{city.Name}: summer surface temperature"),
                  L.F($"The model area around {L.Place(d.name)}. (a) Sentinel-2 summer photo; (b) Landsat summer surface temperature per 90 m block, centred on the typical urban block. The box is the district shown in this app.")),
                F(ViewMode.Heat, "fig3_model_fit", s2 ? L.T("Heat model (first model, Sentinel-2 materials): tested on areas it never saw") : L.T("Heat model: tested on areas it never saw"),
                  L.T("Measured vs predicted block surface temperature, with whole 1 km areas hidden while the model learned (spatial cross-validation). Same pipeline and settings as Cairo; a test run, not yet validated on the ground.")),
                F(ViewMode.Risk, "fig2_district", L.F($"{L.Place(d.name)}: photo, materials, heat and risk"), district),
                F(ViewMode.Risk, "fig5_interventions", s2 ? L.T("What each cooling measure would do (first model, Sentinel-2 materials)") : L.T("What each cooling measure would do"),
                  L.F($"Change in {L.Place(d.name)}'s heat exposure. Blue: each measure at full adoption in every block. Orange: cool roofs and pocket parks on only the riskiest third of blocks.")),
            };
            var hs = d.hyperspectral;
            if (hs != null && hs.available == 1)   // after the heat model, as for Cairo
                list.Insert(3, F(ViewMode.Heat, "fig4_hyperspectral", L.T("Does hyperspectral data help?"),
                    hs.r2SpectraFull > 0f
                        ? L.F($"How well each set of satellite bands explains block surface temperature, tested on hidden 1, 2 and 3 km areas: R² {hs.r2SpectraFull:0.00} with EnMAP's full spectrum vs {hs.r2SpectraS2Bands:0.00} for the same scene at Sentinel-2's bands. One EnMAP scene, {hs.acquired}. {hs.attribution}.")
                        : L.F($"How well each set of satellite bands explains block surface temperature, tested on hidden 1, 2 and 3 km areas: R² {hs.r2Hyperspectral:0.00} with EnMAP vs {hs.r2Multispectral:0.00} with Sentinel-2 (our features + spectra). One EnMAP scene, {hs.acquired}. {hs.attribution}.")));
            if (d.HasGrowth)
                list.Add(F(ViewMode.Growth, "fig6_growth", L.F($"Urban growth {d.growth.firstYear}–{d.growth.lastYear}"),
                    L.T("From Google Open Buildings Temporal: (a) block classes, same colours as this view; (b) building footprint area per year; (c) mean summer surface temperature of blocks built before, built since and still open.")));
            return WithEnmapTwins(list.Where(f => f.image != null).ToArray(), city.Key, d);
        }

        void OpenFigures()
        {
            _figuresShown = FiguresFor(district.Mode);
            if (_figuresShown.Count == 0) return;
            _figurePopup.SetActive(true);
            _motion.PopIn(_figureCard, _figurePopup.GetComponent<CanvasGroup>());
            ShowFigure(0);
        }

        void CloseFigures() => _figurePopup.SetActive(false);

        void ShowFigure(int index)
        {
            if (_figuresShown.Count == 0) return;
            _figureIndex = Mathf.Clamp(index, 0, _figuresShown.Count - 1);
            var f = _figuresShown[_figureIndex];
            // Charts are drawn here from the analysis numbers (v1.6); maps stay pictures.
            var kind = ChartView.KindFor(f.image.name, Charts);
            if (kind == ChartView.Kind.InterventionsEnmap && !district.Data.HasEnmap) kind = ChartView.Kind.None;
            _chart ??= new ChartView(_figureImage.rectTransform, _legendTitle.font, _tooltipBody.font);
            if (kind == ChartView.Kind.Swipe)
            {
                _figureImage.enabled = false;
                _figureFit.aspectRatio = 1f;
                _chart.ShowSwipe(f.image, LayerTexture(), L.F($"SENTINEL-2 PHOTO · {PhotoDate}"), L.F($"{ViewTitle(district.Mode).ToUpperInvariant()} LAYER"));
                if (_figureTag != null) _figureTag.text = L.T("COMPARE");
            }
            else if (kind != ChartView.Kind.None)
            {
                _figureImage.enabled = false;
                _figureFit.aspectRatio = ChartView.Aspect(kind);
                _chart.Show(kind, Charts, district.Data, f.image);
                if (_figureTag != null) _figureTag.text = L.T("ANALYSIS CHART");
            }
            else
            {
                _chart.Hide();
                if (_figureTag != null) _figureTag.text = L.T("ANALYSIS MAP");
                _figureImage.enabled = true;
                _figureImage.texture = f.image;
                _figureFit.aspectRatio = f.image.width / (float)f.image.height;   // keep the figure's shape
            }
            // Cairo's maps carry their texts from the scene (ProjectSetup): translated by exact match;
            // the other cities' texts were already translated where they were built.
            string Exact(string s) => L.TryExact(s, out var ar) ? ar : s;
            _figureTitle.text = Exact(f.title);
            _figureCaption.text = kind == ChartView.Kind.Hyperspectral ? HyperspectralCaption(Charts.hyperspectral) ?? Exact(f.caption) : Exact(f.caption);
            _figureCount.text = $"{_figureIndex + 1} / {_figuresShown.Count}";
            SetPageable(_figurePrev, _figureIndex > 0);
            SetPageable(_figureNext, _figureIndex < _figuresShown.Count - 1);
            // A single map has nowhere to page to: no Previous / Next, only how to close.
            bool many = _figuresShown.Count > 1;
            _figurePrev.gameObject.SetActive(many);
            _figureNext.gameObject.SetActive(many);
            _figureKeys.text = many ? L.T("← → TO PAGE · ESC TO CLOSE") : L.T("ESC TO CLOSE");
        }

        // A page button with nowhere to go is switched off and faded, label included (the button
        // style's disabled tint alone looked the same as an active button).
        public static void SetPageable(Button b, bool can)
        {
            b.interactable = can;
            var g = b.GetComponent<CanvasGroup>();
            if (g == null) g = b.gameObject.AddComponent<CanvasGroup>();
            g.alpha = can ? 1f : 0.3f;
        }

        string GrowthHint()
        {
            var g = district.Data.growth;
            if (g == null || g.available != 1) return "";
            return L.F($"Building cover per block, {g.firstYear} → {g.lastYear} (Google Open Buildings Temporal): {g.builtFirstKm2:0.00} → {g.builtLastKm2:0.00} km²; {g.newBlocks} new, {g.denserBlocks} denser blocks.");
        }

        // SHADE and WATER, beside the four tools of the scene and in their style.
        void AddScenarioTools()
        {
            var park = Find<Button>(HudStyle.ToolButtonPrefix + Intervention.PocketPark);
            foreach (var (kind, key, name) in new[] { (Intervention.ShadeCanopy, L.T("SHADE"), L.T("canopies")), (Intervention.StreetWatering, L.T("WATER"), L.T("wet streets")) })
            {
                var b = Instantiate(park, park.transform.parent);
                b.name = HudStyle.ToolButtonPrefix + kind;
                b.GetComponentInChildren<TextMeshProUGUI>().text = $"[{key}]\n<size=70%><alpha=#B0>{name}</size>";
            }
            var column = park.transform.parent.parent.GetComponent<LayoutElement>();
            if (column != null)
            {
                if (column.minWidth > 0f) column.minWidth += 2 * (112 + 8);
                column.preferredWidth += 2 * (112 + 8);
            }
        }

        static string ScenarioHint(Intervention tool, InterventionModel model) => tool == Intervention.ShadeCanopy
            ? L.F($"Light canopies over up to {InterventionModel.ShadeMaxShare:P0} of a block's asphalt: the ground below is about {InterventionModel.ShadedGroundLow:0}–{InterventionModel.ShadedGroundHigh:0} °C cooler at the hottest hours. The satellite sees only their tops, so the block average falls by {-model.ShadeDelta:0.0} °C per unit of area. <color=#FF8A3D>Scenario</color> from tests in Phoenix; not tested in Cairo.")
            : L.F($"Wet the asphalt nothing else covers on heatwave days: {Minus(model.StreetWateringDelta)} °C while it is wet (range {Minus(InterventionModel.WateringDeltaWeak)} to {Minus(InterventionModel.WateringDeltaStrong)} °C), and at least 3.2 litres per m² a day. <color=#FF8A3D>Scenario</color> from tests in Paris; not tested in Cairo.");

        void ShowTool(Intervention tool)
        {
            _shownTool = tool;
            foreach (var kv in _toolButtons) Highlight(kv.Value, kv.Key == tool);
            var m = district.Data.model;
            var model = district.Model;
            var e = district.Data.enmap;
            // How to use it first, then what it does.
            _toolHint.text = L.T("<color=#E6F1FF>Drag over blocks to paint, right-drag to erase.</color>") + " " + (tool == Intervention.CoolRoof && model.UsesCoolingPaint ? CoolingPaintHint(model)
                : tool >= Intervention.ShadeCanopy ? ScenarioHint(tool, model)
                : model.UsesEnmap ? tool switch
            {
                Intervention.CoolRoof when model.Coating == RoofCoating.HighPerformance =>
                    L.F($"Coat every roof with high-performance paint (albedo {model.CoatingAlbedo:0.00}): {Minus(model.CoolRoofDarkDelta)} °C per unit of area on dusty roofs, {Minus(model.CoolRoofPaleDelta)} °C on pale roofs.") + CoatingNote(model),
                Intervention.CoolRoof =>
                    L.F($"Coat every roof in a block white. Roof materials from EnMAP; per unit of area coated: {Minus(model.CoolRoofDarkDelta)} °C on dusty roofs, {Minus(model.CoolRoofPaleDelta)} °C on pale roofs (albedo {e.albedoDustyRoof:0.00} and {e.albedoPaleRoof:0.00} measured from the spectra → {model.CoatingAlbedo:0.00})."),
                Intervention.Trees =>
                    L.F($"Plant street trees on up to {model.TreeMaxShare:P0} of a block's asphalt: {Minus(e.treesDeltaC)} °C per unit of area planted (our EnMAP heat model; range {Minus(e.treesDeltaCWeak)} to {Minus(e.treesDeltaCStrong)} °C).") +
                    TreeAgeNote(model),
                Intervention.CoolPavement =>
                    L.F($"Coat asphalt with reflective paint: {Minus(e.coolPavementDeltaC)} °C per unit of area coated (albedo {e.albedoAsphalt:0.00} measured by EnMAP → 0.40).") + " " +
                    GlareNote,
                _ =>
                    L.F($"Turn up to {model.ParkMaxShare:P0} of a block's bare sand into a small park: {Minus(e.pocketParkDeltaC)} °C per unit of area greened (our EnMAP heat model; range {Minus(e.pocketParkDeltaCWeak)} to {Minus(e.pocketParkDeltaCStrong)} °C)."),
            } : tool switch
            {
                Intervention.CoolRoof =>
                    L.F($"Coat every roof in a block white. Per unit of area coated: {Minus(model.CoolRoofDarkDelta)} °C on dark roofs, {Minus(model.CoolRoofPaleDelta)} °C on pale roofs (published values, coating albedo {model.CoatingAlbedo:0.00}).") +
                    CoatingNote(model),
                Intervention.Trees =>
                    L.F($"Plant street trees on up to {model.TreeMaxShare:P0} of a block's dark ground. Effect estimated from our own data.") +
                    TreeAgeNote(model),
                Intervention.CoolPavement =>
                    L.F($"Coat asphalt and dark paving with reflective paint: {Minus(m.coolPavementDeltaC)} °C per unit of area coated (published values, conservative).") + " " +
                    GlareNote,
                _ =>
                    L.F($"Turn up to {model.ParkMaxShare:P0} of a block's bare sand into a small park: {Minus(m.pocketParkDeltaC)} °C per unit of area greened (our own data)."),
            });
        }

        // City of Phoenix and ASU, Cool Pavement Phase 2 (October 2024): 5.5 °F more heat felt at noon and in the afternoon.
        static string GlareNote => L.T("It reflects sun onto people: in Phoenix, walkers felt about 3 °C more heat by day.");

        static string CoolingPaintHint(InterventionModel model)
        {
            float pale = model.CoatingAlbedo - model.PaleRoofAlbedo, dark = model.CoatingAlbedo - model.DarkRoofAlbedo;
            float trial = -InterventionModel.RoofTrialDtsPerAlbedo;
            return L.F($"Cooling paint on every roof: about {trial * pale:0}–{trial * dark:0} °C cooler on the roof itself in full sun; the block average falls by its roof share × {-model.CoolRoofPaleDelta:0}–{-model.CoolRoofDarkDelta:0} °C. <color=#FF8A3D>Scenario</color> from field trials, dust counted; not tested in Cairo.");
        }

        // Shown only with the high-performance coating: what the scenario assumes.
        static string CoatingNote(InterventionModel model) =>
            model.Coating == RoofCoating.HighPerformance
                ? " " + L.T("<color=#FF8A3D>Sensitivity test:</color> assumes it stays at 0.90; Cairo dust lowers it.")
                : "";

        // How many blocks one dab covers away from the edges (1, 5, 13, 29, ...).
        void ShowBrush()
        {
            var d = district.Data;
            int n = brush.Footprint(d.rows / 2 * d.cols + d.cols / 2).Count;
            _brushValue.text = n == 1 ? L.T("1 block") : L.F($"{n} blocks");
        }

        internal static void Highlight(Button b, bool selected)
        {
            b.targetGraphic.color = selected ? HudStyle.Accent : HudStyle.Button;
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            label.color = selected ? HudStyle.AccentText : HudStyle.Text;
            // Tool sub-labels are dimmed with an alpha tag; on the orange fill dimmed dark text
            // turned brown and unreadable, so a selected button shows it at full strength.
            label.text = selected ? label.text.Replace("<alpha=#B0>", "<alpha=#FF>")
                                  : label.text.Replace("<alpha=#FF>", "<alpha=#B0>");
            label.fontStyle = FontStyles.UpperCase | (selected ? FontStyles.Bold : FontStyles.Normal);
        }

        // ---------- result cards ----------

        // Lasso selection (PlanTools, app v1.5): while set, the three result cards count only
        // these blocks. Null = the whole district (the default).
        public IReadOnlyList<int> Scope { get; private set; }

        public void SetScope(IReadOnlyList<int> blocks)
        {
            Scope = blocks != null && blocks.Count > 0 ? blocks.ToList() : null;
            RefreshKpis();
        }

        void RefreshScopedKpis()
        {
            var model = district.Model;
            var sel = Scope.Where(model.IsValid).ToList();
            if (sel.Count == 0) sel = Scope.ToList();
            _beforeLst = sel.Average(model.BaselineLst);
            _kpiTitle.text = L.T("⌜ SURFACE TEMP · SELECTION ⌝");
            _delta.sub.text = L.F($"{Scope.Count} blocks selected · Esc clears");
            Retarget(_delta, sel.Average(model.Lst), lowerIsBetter: true);
            float e0 = Scope.Sum(b => model.Exposure(b, false)), e1 = Scope.Sum(b => model.Exposure(b));
            _exposure.sub.text = e1 < e0 - 0.5f
                ? L.F($"person·°C · selection · {Minus(e0 > 0f ? 100f * (e1 - e0) / e0 : 0f, "0")}%")
                : L.T("person·°C · in the selection");
            Retarget(_exposure, e1, lowerIsBetter: true);
            _residents.sub.text = L.F($"of {Scope.Sum(model.Residents):N0} in the selection");
            Retarget(_residents, Scope.Where(b => model.DeltaLst(b) < -0.01f).Sum(model.Residents), lowerIsBetter: false);
            _kpisReady = true;
        }

        // Before -> after shown on the exposure card is relative to these (self-test).
        public float ScopedExposureBefore => Scope == null ? district.Model.TotalExposure(false) : Scope.Sum(b => district.Model.Exposure(b, false));

        void RefreshKpis()
        {
            var model = district.Model;
            bool plan = Enumerable.Range(0, district.Data.BlockCount).Any(b =>
                TreatmentOverlay.Measures.Any(m => model.Share(m.kind, b) >= 0.01f));
            _treatmentKeys.SetActive(plan);
            if (Scope != null) { RefreshScopedKpis(); return; }
            // Before -> after, so the change reads as real temperatures, not an abstract delta.
            // With a plan: the blocks it treats (the district mean also counts every untreated
            // block, so it moves far less; the plan panel shows it). Without: the district mean.
            var treated = model.TreatedCooling();
            int blocks = Enumerable.Range(0, district.Data.BlockCount).Count(model.IsValid);
            float after;
            if (treated.blocks > 0)
            {
                _beforeLst = treated.before;
                after = treated.after;
                _kpiTitle.text = L.T("⌜ SURFACE TEMP · TREATED ⌝");
                _delta.sub.text = treated.blocks == 1
                    ? L.F($"{treated.blocks} block · up to {Minus(treated.maxCooling)} °C")
                    : L.F($"{treated.blocks} blocks · up to {Minus(treated.maxCooling)} °C");
            }
            else
            {
                _beforeLst = model.MeanLst(false);
                after = model.MeanLst();
                _kpiTitle.text = L.T("⌜ SURFACE TEMP · AVG ⌝");
                _delta.sub.text = L.F($"today · mean of {blocks} blocks");
            }
            Retarget(_delta, after, lowerIsBetter: true);

            float baseRisk = model.TotalExposure(false), nowRisk = model.TotalExposure();
            float pct = baseRisk > 0f ? 100f * (nowRisk - baseRisk) / baseRisk : 0f;
            string range = "";
            if (plan && model.HasRanges && nowRisk < baseRisk - 0.5f)
            {
                var (weak, strong) = model.ExposureRange();
                // A range only when its ends differ (what RangeText writes as "a to b"); decided from
                // the numbers, not the text, which may be translated.
                float w = 100f * (baseRisk - weak) / baseRisk, s = 100f * (baseRisk - strong) / baseRisk;
                if (Mathf.RoundToInt(w) != Mathf.RoundToInt(s))
                    range = PlanDashboard.RangeText(baseRisk, weak, strong).Replace("%", "");   // no range: just the figure
            }
            // With a range the card is full: "person·°C · −94% (−80 to −95)"; else "… vs today".
            string unit = model.IsScenario ? L.T("<color=#FF8A3D>scenario</color>") : L.T("person·°C");
            _exposure.sub.text = !plan ? L.T("person·°C · no plan yet")
                : range.Length > 0 ? L.F($"{unit} · {Minus(pct, "0")}% ({range})")
                : L.F($"{unit} · {Minus(pct, "0")}% vs today");
            Retarget(_exposure, nowRisk, lowerIsBetter: true);

            _residents.sub.text = L.F($"of {model.TotalResidents():N0} residents");
            Retarget(_residents, model.ResidentsInCooledBlocks(), lowerIsBetter: false);
            _kpisReady = true;
        }

        // New target for a readout; flash only on real changes after the first fill.
        void Retarget(Readout r, float target, bool lowerIsBetter)
        {
            if (_kpisReady && Mathf.Abs(target - r.target) > 1e-4f)
            {
                bool better = lowerIsBetter ? target < r.target : target > r.target;
                r.flash = 1f;
                r.flashColor = better ? HudStyle.Good : HudStyle.Accent;
            }
            r.target = target;
        }

        // Numbers glide (count up on arrival), glows fade out.
        void AnimateKpis()
        {
            float dt = Time.unscaledDeltaTime;
            float k = 1f - Mathf.Exp(-dt * 7f);
            foreach (var (r, eps) in new[] { (_delta, 0.005f), (_exposure, 0.5f), (_residents, 0.5f) })
            {
                r.shown = Mathf.Abs(r.target - r.shown) < eps ? r.target : Mathf.Lerp(r.shown, r.target, k);
                r.flash = Mathf.Max(0f, r.flash - dt / 0.7f);
                var c = r.flashColor;
                c.a = 0.3f * r.flash * r.flash;
                r.glow.color = c;
            }
            bool cooler = _delta.target < _beforeLst - 0.005f;
            _delta.value.text = cooler ? L.F($"{_beforeLst:0.0} → {_delta.shown:0.0} °C") : L.F($"{_delta.shown:0.0} °C");
            _delta.value.color = cooler ? HudStyle.Good : HudStyle.Text;
            float baseRisk = ScopedExposureBefore;   // the selection's own today when lassoed
            _exposure.value.text = $"{_exposure.shown:N0}";
            _exposure.value.color = _exposure.target < baseRisk * 0.995f ? HudStyle.Good : HudStyle.Text;
            _residents.value.text = $"{_residents.shown:N0}";
            _residents.value.color = _residents.target > 0f ? HudStyle.Good : HudStyle.Text;
        }

        // Values shown in the KPI cards right now (the self-test checks they settle).
        public (float delta, float exposure, float residents) ShownKpis => (_delta.shown, _exposure.shown, _residents.shown);

        // Proper minus sign (U+2212) and an explicit plus for positive changes.
        static string Minus(float v, string format = "0.0") =>
            v < 0f ? "−" + (-v).ToString(format) : v > 0f ? "+" + v.ToString(format) : v.ToString(format);

        Readout Kpi(string card)
        {
            var root = Find<RectTransform>(card);
            var r = new Readout
            {
                value = FindIn<TextMeshProUGUI>(root, HudStyle.KpiValue),
                sub = FindIn<TextMeshProUGUI>(root, HudStyle.KpiSub),
                glow = FindIn<Image>(root, HudStyle.KpiFlash),
            };
            // Values shrink to fit the card rather than being cut off ("44.8 → 44.0 °C").
            r.value.enableAutoSizing = true;
            r.value.fontSizeMin = 16;
            r.value.fontSizeMax = 30;
            return r;
        }

        // ---------- legend ----------

        void ShowLegend(ViewMode mode)
        {
            bool classes = mode == ViewMode.Risk && district.Classing != RiskClassing.Smooth;
            bool scale = mode == ViewMode.Heat || mode == ViewMode.Risk && !classes;
            if (_classRow != null) _classRow.SetActive(mode == ViewMode.Risk);
            if (_classKeys != null) _classKeys.SetActive(classes);
            _legendScale.SetActive(scale);
            _legendSwatches.SetActive(mode == ViewMode.Materials && district.MaterialLayer == MaterialLayer.Materials);
            _riskKeys.SetActive(mode == ViewMode.Risk);
            _growthKeys.SetActive(mode == ViewMode.Growth);
            _confidenceKeys.SetActive(mode == ViewMode.Confidence && district.ConfidenceLayer == ConfidenceLayer.Inputs);
            ShowLayerRows(mode);
            _legendPalettes.SetActive(mode == ViewMode.Heat);
            if (_daysRow != null) _daysRow.SetActive(mode == ViewMode.Heat && district.Data.HasHotDays && !district.Night);
            if (mode == ViewMode.Materials)
            {
                _legendTitle.text = LayerTitle(mode) ?? L.T("Surface materials (share per block)");
                return;
            }
            if (mode == ViewMode.Confidence)
            {
                _legendTitle.text = LayerTitle(mode) ?? L.T("Data confidence (inputs per block)");
                return;
            }
            if (mode == ViewMode.Growth)
            {
                var g = district.Data.growth;
                _legendTitle.text = L.F($"Urban growth {g.firstYear}–{g.lastYear}");
                return;
            }
            var px = new Color[_rampTex.width];
            for (int i = 0; i < px.Length; i++)
            {
                float t = i / (px.Length - 1f);
                px[i] = mode == ViewMode.Heat
                    ? district.HeatColor(Mathf.Lerp(district.HeatMin, district.HeatMax, t))
                    : district.RiskColor(t * district.RiskMax);
            }
            _rampTex.SetPixels(px);
            _rampTex.Apply(false);
            if (mode == ViewMode.Heat)
            {
                string days = district.Scene >= 0 ? L.F($", scene {district.SceneDate}")
                            : district.HotDays ? L.F($", hottest days ({district.Data.hotDays.percentile}th pct.)") : "";
                if (district.Model.Future && !district.Night) days += L.T(", summers ~2045");
                string what = district.Night ? L.T("Night surface temperature, summer") : L.T("Land surface temperature");
                _legendTitle.text = district.Palette == HeatPalette.Report
                    ? L.F($"{what}{days} (grey = {(district.Night ? L.T("middle") : L.T("typical"))} block, {district.HeatReference:0.0} °C)")
                    : what + days;
                string f = district.Night ? "0.0" : "0";   // the whole night scale is about 1 °C wide
                _legendMin.text = L.F($"{district.HeatMin.ToString(f)} °C");
                _legendMax.text = L.F($"{district.HeatMax.ToString(f)} °C");
            }
            else
            {
                _legendTitle.text = classes
                    ? L.F($"Heat exposure (person·°C per block), {(district.Classing == RiskClassing.Fixed ? L.T("5 fixed steps") : L.T("5 groups, same block count"))}")
                    : L.T("Heat exposure (person·°C per block)");
                if (district.Model.Future) _legendTitle.text += L.T(", summers ~2045");
                _legendMin.text = "> 0";
                _legendMax.text = $"{district.RiskMax:N0}+";
            }
        }

        void BuildSwatches()
        {
            foreach (var (label, color) in district.MaterialLegend()) SwatchRow(_legendSwatches.transform, label, color);
        }

        // Extra legend rows next to the colour scale (heat-risk view: zero-risk / no-residents).
        GameObject BuildKeys(string name, int siblingIndex, params (string label, Color color)[] keys)
        {
            var box = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
            box.transform.SetParent(_legendSwatches.transform.parent, false);
            box.transform.SetSiblingIndex(siblingIndex);
            var v = box.GetComponent<VerticalLayoutGroup>();
            v.spacing = 4;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandHeight = false;
            foreach (var (label, color) in keys) SwatchRow(box.transform, label, color);
            return box;
        }

        void SwatchRow(Transform parent, string label, Color color)
        {
            var font = _legendTitle.font;
            var row = new GameObject(label, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            row.GetComponent<LayoutElement>().preferredHeight = 18;
            var h = row.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 8;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = false;

            var sw = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            sw.transform.SetParent(row.transform, false);
            sw.GetComponent<Image>().color = color;
            sw.GetComponent<Image>().raycastTarget = false;
            var le = sw.GetComponent<LayoutElement>();
            le.preferredWidth = le.minWidth = 14;

            var text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            text.transform.SetParent(row.transform, false);
            var t = text.GetComponent<TextMeshProUGUI>();
            t.font = font;
            t.fontSize = 12;
            t.color = HudStyle.Muted;
            t.text = label;
            t.raycastTarget = false;
            t.alignment = TextAlignmentOptions.MidlineLeft;
        }

        // ---------- hover card ----------

        // A block chosen in the plan panel's riskiest list: outlined and its card kept open, next
        // to the block, until another is chosen, Esc is pressed or the map is clicked.
        int _pinned = -1;
        SpotCheck _spotCheck;
        public int PinnedBlock => _pinned;
        BlockDetails _details;
        Button _detailsButton;
        public BlockDetails Details => _details;

        // The block's surfaces, largest first, in the shown model's classes (card and details window).
        public static List<(string name, float share)> Materials(DistrictData d, InterventionModel model, int h)
        {
            var b = d.blocks;
            var list = model.UsesEnmap
                ? new List<(string, float)> { ("Pale roof", b.enmapPaleRoof[h]), ("Dusty roof", b.enmapDustyRoof[h]),
                                              ("Asphalt", b.enmapAsphalt[h]), ("Sand", b.enmapSand[h]),
                                              ("Green", b.enmapVegetation[h]), ("Shade", b.enmapShade[h]) }
                : new List<(string, float)> { ("Dark roof", b.darkRoofFrac[h]), ("Pale roof", b.paleRoofFrac[h]),
                                              ("Dark ground", b.darkGroundFrac[h]), ("Sand", b.soilFrac[h]),
                                              ("Green", b.vegFrac[h]) };
            return list.OrderByDescending(x => x.Item2).ToList();
        }

        // The hottest-days box plot lives in the details window (v1.6), under the heat text.
        public void PlaceSpreadIn(Transform parent, int index)
        {
            if (_spread == null) return;
            if (_spread.parent != parent) _spread.SetParent(parent, false);
            _spread.SetSiblingIndex(Mathf.Min(index, parent.childCount - 1));
        }

        public void PinBlock(int block)
        {
            _pinned = block;
            FindFirstObjectByType<BlockHighlight>()?.Focus(block, float.PositiveInfinity);
        }

        public void Unpin()
        {
            if (_pinned < 0) return;
            _pinned = -1;
            FindFirstObjectByType<BlockHighlight>()?.ClearFocus();
        }

        void UpdateTooltip()
        {
            int h = brush.HoverBlock;
            var model = district.Model;
            // No block card during a spot check (v1.12): it would give the answer away.
            bool spotCheck = _spotCheck != null && _spotCheck.Running;
            bool hovering = h >= 0 && model.IsValid(h) && !PointerOverUI && !spotCheck;
            if (_pinned >= 0 && (Input.GetKeyDown(KeyCode.Escape) || (hovering && Input.GetMouseButtonDown(0)))) Unpin();
            // While a block is pinned its card stays, whatever the mouse hovers.
            bool pinnedCard = _pinned >= 0;
            if (pinnedCard) h = _pinned;
            bool show = (hovering || pinnedCard) && !spotCheck;
            if (_tooltip.gameObject.activeSelf != show) _tooltip.gameObject.SetActive(show);
            if (!show) return;

            var b = district.Data.blocks;
            float t0 = model.BaselineLst(h), t1 = model.Lst(h);
            float e0 = model.Exposure(h, false), e1 = model.Exposure(h);
            string temp = L.F($"{t0:0.0} °C");
            if (t1 < t0 - 0.01f)
            {
                temp = L.F($"{t0:0.0} °C → <color=#4CD08A>{t1:0.0} °C</color>");
                if (model.HasRanges)   // every effect weak – strong
                {
                    var (dw, ds) = model.DeltaRange(h);
                    if (Mathf.Abs(dw - ds) >= 0.05f) temp += $" <color=#8FA3BF>({t0 + dw:0.0}–{t0 + ds:0.0})</color>";
                }
            }
            string expo = e1 < e0 - 0.5f ? $"{e0:N0} → <color=#4CD08A>{e1:N0}</color>" : $"{e0:N0}";
            _tooltipTitle.text = L.F($"⌜ BLOCK {h:0000} ⌝   R{h / district.Data.cols:00} · C{h % district.Data.cols:00}");
            // Short card (v1.6): five or six lines; I opens everything else in a big window.
            string mostly = string.Join(L.T(", "), Materials(district.Data, model, h).Take(2)
                                                  .Select(m => $"<color=#E8EEF6>{L.T(m.name).ToLower()} {m.share:P0}</color>"));
            var lines = new List<string>
            {
                $"{(district.Mode == ViewMode.Heat && district.Night ? L.T("Morning surface (10:30)") : L.T("Surface temperature"))}  <color=#E8EEF6>{temp}</color>",
                CompareText(h, shortForm: true),
                L.F($"Residents <color=#E8EEF6>{model.Residents(h):N0}</color>  ·  heat exposure <color=#E8EEF6>{expo}</color>"),
                L.F($"Mostly {mostly}"),
            };
            string layer = LayerCardLine(h);
            if (layer.Length > 0) lines.Add(layer);
            string trust = ConfidenceText(district.Data, h);
            if (trust.Length > 0) lines.Add(trust.Split('\n')[0]);
            if (TreatNote(model, district.Data, h).Length > 0)
                lines.Add(L.T("<color=#FFB84D>Little to treat here</color>"));
            lines.Add(pinnedCard ? L.T("<size=90%><color=#8FA3BF>DETAILS or I · all about this block</color></size>")
                                 : L.T("<size=90%><color=#8FA3BF>Press I for all about this block</color></size>"));
            _tooltipBody.text = string.Join("\n", lines);
            if (_detailsButton != null) _detailsButton.gameObject.SetActive(pinnedCard);
            if (Input.GetKeyDown(KeyCode.I) && !Typing) _details.Show(h);

            if (pinnedCard) _tooltipTitle.text += "   " + L.T("<color=#FF8A3D>PINNED · ESC</color>");

            // Follow the mouse (or sit next to the pinned block), flipping sides near the screen edges.
            Vector2 anchor = Input.mousePosition;
            if (pinnedCard && Camera.main != null)
                anchor = Camera.main.WorldToScreenPoint(district.Data.BlockCentre(h));
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, anchor, null, out var local);
            var size = _canvas.rect.size;
            var pos = local + size / 2f + new Vector2(18f, -18f);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_tooltip);
            var tip = _tooltip.rect.size;
            if (pos.x + tip.x > size.x - 8f) pos.x -= tip.x + 36f;
            if (pos.y - tip.y < 8f) pos.y += tip.y + 36f;
            _tooltip.anchoredPosition = pos;
        }

        // Block vs the typical block (the heat-exposure reference: median surface temperature of the
        // area's urban blocks) and its rank among this district's blocks, so 46 °C reads as hot or
        // not at a glance. With a plan painted, the treated difference follows the arrow.
        float[] _districtLst;
        DistrictData _districtLstFor;
        // shortForm: the block card's shorter "vs typical" (the details window says "vs typical block").
        public string CompareText(int h, bool shortForm = false)
        {
            var d = district.Data;
            var model = district.Model;
            if (_districtLstFor != d)
            {
                _districtLst = Enumerable.Range(0, d.BlockCount).Where(model.IsValid).Select(model.BaselineLst).ToArray();
                _districtLstFor = d;
            }
            float r = d.model.heatReferenceC, t0 = model.BaselineLst(h), t1 = model.Lst(h);
            static string Diff(float x)
            {
                string hex = x > 0.5f ? "#FF8A3D" : x < -0.5f ? "#6FC3FF" : "#E8EEF6";
                return L.F($"<color={hex}>{x:+0.0;−0.0;0.0} °C</color>");
            }
            string diff = Diff(t0 - r);
            if (t1 < t0 - 0.01f) diff += " → " + Diff(t1 - r);
            int n = _districtLst.Length, hotter = _districtLst.Count(v => v < t0), cooler = _districtLst.Count(v => v > t0);
            string rank = hotter >= cooler
                ? L.F($"hotter than {hotter * 100 / n} %")
                : L.F($"cooler than {cooler * 100 / n} %");
            return shortForm ? L.F($"{diff} vs typical {r:0.0} °C  ·  {rank}")
                             : L.F($"{diff} vs typical block {r:0.0} °C  ·  {rank}");
        }

        // Heat-island index (app v1.5): how much hotter the block is than the district's own cool
        // spots, the mean of its coolest tenth of blocks (parks, open ground). Answers "how much
        // heat island is here" without the city-wide reference.
        float _coolTenth = float.NaN;
        DistrictData _coolTenthFor;
        public float CoolTenthC
        {
            get
            {
                var d = district.Data;
                if (_coolTenthFor != d)
                {
                    var v = Enumerable.Range(0, d.BlockCount).Where(district.Model.IsValid).Select(district.Model.BaselineLst)
                                      .OrderBy(x => x).ToArray();
                    int n = Mathf.Max(1, v.Length / 10);
                    _coolTenth = v.Length == 0 ? 0f : v.Take(n).Average();
                    _coolTenthFor = d;
                }
                return _coolTenth;
            }
        }

        public string HeatIslandText(int h)
        {
            var model = district.Model;
            float c = CoolTenthC, i0 = model.BaselineLst(h) - c, i1 = model.Lst(h) - c;
            string v = L.F($"<color=#E8EEF6>{i0:+0.0;−0.0;0.0} °C</color>");
            if (i1 < i0 - 0.05f) v += " → " + L.F($"<color=#4CD08A>{i1:+0.0;−0.0;0.0} °C</color>");
            return L.F($"Heat-island index {v} over the district's coolest tenth of blocks ({c:0.0} °C)");
        }

        // Heat-vulnerable residents (app v1.5): under-5s and 65+, and the block's 1-5 score among
        // the district's populated blocks. Empty without the data.
        static readonly string[] VulnerabilityHex = { "#8FA3BF", "#9FD3C7", "#C9D98B", "#F2C14E", "#F28C3B", "#E6544A" };
        // Street-tree spots and open space in the block (v1.5).
        public static string RoomText(DistrictData d, int block)
        {
            var parts = new List<string>();
            if (d.HasTreeSpots) parts.Add(L.F($"room for <color=#E8EEF6>{d.TreeSpots(block)}</color> street trees"));
            if (d.HasOpenSpace && d.blocks.openSpaceM2[block] >= 1f) parts.Add(L.F($"open space <color=#E8EEF6>{d.blocks.openSpaceM2[block]:N0} m²</color>"));
            string joined = string.Join("  ·  ", parts);
            string room = parts.Count == 0 ? "" : L.F($"Streets: {joined} <color=#8FA3BF>(OSM)</color>");
            if (d.HasHelpPlaces)
                room += (room.Length > 0 ? "\n" : "") +
                        L.F($"Walk to a clinic <color=#E8EEF6>{Walk(d.blocks.clinicWalkM[block])}</color>  ·  a cool public place <color=#E8EEF6>{Walk(d.blocks.coolWalkM[block])}</color> <color=#8FA3BF>(OSM network)</color>");
            return room;
        }

        static string Walk(float m) => m >= 5000f ? L.T("over 5 km") : m >= 1000f ? L.F($"{m / 1000f:0.0} km") : L.F($"{Mathf.Round(m / 10f) * 10f:0} m");

        public static string VulnerabilityText(DistrictData d, int block)
        {
            if (!d.HasVulnerability || block < 0 || block >= d.BlockCount || d.blocks.valid[block] != 1) return "";
            var b = d.blocks;
            int s = Mathf.Clamp(b.vulnerability[block], 0, 5);
            string counts = L.F($"Vulnerable residents <color=#E8EEF6>{b.under5[block]:N0}</color> under 5 · <color=#E8EEF6>{b.over65[block]:N0}</color> aged 65+");
            if (!d.VulnerabilityScored)
                return L.F($"{counts} ({b.vulnerableShare[block]:P0})\n<size=85%><color=#8FA3BF>No 1–5 score: the age mix in this data is nearly the same in every block ({d.vulnerability.shareP10:P1}–{d.vulnerability.shareP90:P1})</color></size>");
            if (s == 0) return L.F($"{counts} · <color=#8FA3BF>too few residents to score</color>");
            return L.F($"{counts} ({b.vulnerableShare[block]:P0}) · score <color={VulnerabilityHex[s]}>{s} of 5</color>");
        }

        // A block the four measures can hardly change (under 5% of it is roofs, asphalt or the park
        // share of sand): say so, and name the likely cause when people live there but no roofs
        // are mapped, so a tiny effect is explained before anyone asks.
        public static string TreatNote(InterventionModel model, DistrictData d, int block)
        {
            if (!model.IsValid(block)) return "";
            float treatable = model.TreatableShare(block);
            if (treatable >= 0.05f) return "";
            string cause = d.blocks.roofFrac[block] <= 0f && model.Residents(block) >= 1f
                ? L.T("No roofs mapped, though residents live here (likely an OpenStreetMap gap).")
                : L.T("Mostly pale paving and greenery, which these measures do not change.");
            return L.F($"<color=#FFB84D>Little to treat: {cause} The measures can change at most {treatable:P0} of this block.</color>");
        }

        // ---------- data confidence ----------

        public static readonly string[] ConfidenceNames = { "LOW", "MEDIUM", "HIGH" };
        static readonly string[] ConfidenceHex = { "#E6544A", "#F2B84A", "#5EA6DB" };
        static readonly string[] ConfidenceCause = { "footprints missing", "heights estimated", "residents estimated" };

        // Two card lines: the block's label (and the check that set it), then where each input
        // comes from. Empty for an export without labels.
        public static string ConfidenceText(DistrictData d, int block)
        {
            if (!d.HasQuality || block < 0 || block >= d.BlockCount) return "";
            var b = d.blocks;
            int c = Mathf.Clamp(b.confidence[block], 0, 2), why = b.confidenceReason[block];
            // The names and causes stay English in the arrays (the self-test reads them); shown translated.
            string head = L.F($"Data confidence  <color={ConfidenceHex[c]}>{L.T(ConfidenceNames[c])}</color>") +
                          (c < 2 && why >= 0 && why < 3 ? "  ·  " + L.T(ConfidenceCause[why]) : "");
            float fc = b.footprintCompleteness[block];
            string footprints = fc < 0f ? L.T("little built-up area") : L.F($"{fc:P0} of built-up area mapped");
            float filled = b.footprintFilledShare != null && b.footprintFilledShare.Length == d.BlockCount
                ? b.footprintFilledShare[block] : 0f;
            if (filled >= 0.005f) footprints += " " + L.F($"({filled:P0} from Google / Microsoft outlines)");
            float hm = b.heightMeasuredShare[block], hg = b.heightGhslShare[block];
            string heights;
            if (hm < 0f) heights = L.T("no buildings");
            else
            {
                var parts = new List<string> { L.F($"{hm:P0} measured") };
                if (hg >= 0.005f) parts.Add(L.F($"{hg:P0} GHSL 100 m"));
                float guessed = 1f - hm - Mathf.Max(0f, hg);
                if (guessed >= 0.005f) parts.Add(L.F($"{guessed:P0} default"));
                heights = string.Join(L.T(", "), parts);
            }
            string residents = d.ResidentsFromGhsl ? "GHS-POP" : "WorldPop";
            return head + "\n" + L.F($"<size=90%>Footprints {footprints} · heights {heights} · residents {residents}</size>");
        }

        public static string ConfidenceHint(DistrictData d)
        {
            if (!d.HasQuality) return "";
            var q = d.dataQuality;
            string reference = string.IsNullOrEmpty(q.footprintReference) ? L.T("satellite built-up area") : q.footprintReference;
            return L.F($"How far each block's numbers can be trusted, from its inputs: OpenStreetMap footprints vs the built-up area seen from space ({reference}), measured building heights, and the residents layer.") + " " +
                   (q.footprintsFilled > 0f ? L.F($"{q.footprintsFilled:P0} of buildings fill OpenStreetMap gaps with Google / Microsoft outlines.") + " " : "") +
                   L.F($"Low means under {q.footprintMedium:P0} of buildings mapped or heights mostly guessed. In this district: {q.high:P0} high, {q.medium:P0} medium, {q.low:P0} low.");
        }

        // ---------- texts from district.json ----------

        string ModelSummary()
        {
            var d = district.Data;
            var m = d.model;
            string text;
            if (district.Model.UsesEnmap)
            {
                var e = d.enmap;
                string lib = e.LibraryCheckedHere
                    ? L.F($"{e.libraryPixels} library pixels checked by eye")
                    : L.F($"Cairo's library ({e.libraryPixels} pixels checked by eye in Cairo, not yet here)");
                // The model's extra inputs (v2, v3) as one phrase after "EnMAP fractions".
                string v2 = e.modelVersion >= 3
                    ? L.F($" plus three SWIR band depths, seen through Landsat's {e.footprintFwhmM:0} m thermal footprint, the same surfaces in rings 0-150, 150-300 and 300-500 m around the block, terrain height, distance to open desert and the block's share in building shadow at the satellite's 10:30 pass (heat model v{e.modelVersion}: one smooth curve per input, more plants or shade never warm; v2 straight lines: R² {e.r2EnmapV2:0.00})")
                    : e.modelVersion >= 2
                    ? L.F($" plus three SWIR band depths, seen through Landsat's {e.footprintFwhmM:0} m thermal footprint")
                    : "";
                int n = e.modelBlocks > 0 ? e.modelBlocks : m.nBlocks;
                text = L.F($"Block-level (90 m) land surface temperature. Materials: EnMAP ({e.acquired}), unmixed with {lib}. Heat model on EnMAP fractions{v2}: spatial cross-validated R² {e.r2Enmap:0.00} (first Sentinel-2 model: {e.r2Sentinel2:0.00}), error ±{e.maeEnmap:0.0} °C, same {n:N0} urban blocks.");
                if (e.UsesSpectrum)
                    text += " " + L.F($"The full EnMAP spectrum ({e.spectrumComponents} components) is one of its inputs: R² {e.r2EnmapV3:0.00} without it. Planting trees in a plan moves a block's spectrum from asphalt towards vegetation.");
            }
            else
                text = L.F($"Block-level (90 m) land surface temperature. Heat model: spatial cross-validated R² {m.r2SpatialCv:0.00}, error ±{m.maeSpatialCv:0.0} °C, {m.nBlocks:N0} urban blocks.");
            if (district.Model.UsesEnmap) text += EffectNotes(d.enmap);
            text = d.TrustLine + "\n" + text;
            var h = d.hyperspectral;
            if (h != null && h.available == 1)
                text += h.r2SpectraFull > 0f
                    ? "\n" + L.F($"Hyperspectral EnMAP ({h.acquired}): the full spectrum explains heat at R² {h.r2SpectraFull:0.00} vs {h.r2SpectraS2Bands:0.00} for the same scene at Sentinel-2's bands.")
                    : "\n" + L.F($"Hyperspectral EnMAP ({h.acquired}) explains heat at R² {h.r2Hyperspectral:0.00} vs {h.r2Multispectral:0.00} with Sentinel-2.");
            // Satellites measure surfaces, not air; give the air effect only as a cited city-wide range.
            text += "\n" + L.T("<b>Surface ≠ air temperature.</b> Studies suggest city-wide cool roofs lower air temperature by ~0.1–0.33 °C per +0.1 roof albedo (Santamouris 2014, cited in Wang et al. 2020); the effect on air is smaller than on surfaces and spreads beyond the district.");
            return text;
        }

        // v1.10 notes: plans outside the model's data, borrowed or capped effects, literature span.
        static string EffectNotes(EnmapInfo e)
        {
            string t = "";
            if (e.HasAoa)
                t += "\n" + (e.aoaPlanOutside == 0
                    ? e.aoaOutsideToday > 0
                        ? L.F($"Plan within the model's data: after the targeted plan, all {e.aoaPlanTreated} treated blocks still look like blocks the model learned from ({e.aoaOutsideToday} of {e.aoaBlocks} blocks are unusual already today).")
                        : L.F($"Plan within the model's data: after the targeted plan, all {e.aoaPlanTreated} treated blocks still look like blocks the model learned from.")
                    : L.F($"<color=#FFB547>Plan partly outside the model's data:</color> after the targeted plan, {e.aoaPlanOutside} of {e.aoaPlanTreated} treated blocks have inputs unlike any block the model learned from ({e.aoaPlanOutsideBefore} already today); their tree cooling is less certain."));
            if (e.TreesFromCairo)
                t += "\n" + L.F($"Street trees: only {e.treesEligibleBlocks} blocks here have enough paving to plant, too few to measure; Cairo's value is used.");
            if (e.ParksFromCairo)
                t += "\n" + L.F($"Pocket parks: only {e.pocketParkEligibleBlocks} blocks here have enough bare ground, too few to measure; Cairo's value is used.");
            if (e.treesCapped == 1 || e.pocketParkCapped == 1)
            {
                string capped = e.treesCapped == 1 && e.pocketParkCapped == 1 ? L.T("street trees and pocket parks.") : e.treesCapped == 1 ? L.T("street trees.") : L.T("pocket parks.");
                t += "\n" + L.F($"Capped at {e.effectCapC:0} °C per unit area, just beyond Cairo's strongest estimate: {capped}");
            }
            if (e.dtsPerAlbedoLiteratureWeak < 0f)
                t += "\n" + L.F($"Cool roofs and pavements: {e.dtsPerAlbedoWeak:0} to {e.dtsPerAlbedoStrong:0} K per unit albedo here; published studies span {e.dtsPerAlbedoLiteratureWeak:0} to {e.dtsPerAlbedoLiteratureStrong:0} K, so the stronger published values would cool more.");
            return t;
        }

        // The scrolling "downlink" along the bottom: every scene set the analysis used, the model's
        // skill, then the required credits.
        string Ticker()
        {
            var d = district.Data;
            var parts = new List<string>();
            foreach (var src in d.sources ?? new SourceInfo[0])
            {
                int n = src.sceneIds?.Length ?? 0;
                string dates = src.firstDate == src.lastDate ? src.firstDate : $"{src.firstDate} → {src.lastDate}";
                parts.Add(n == 1
                    ? L.F($"<color=#4FD6FF>></color> {src.satellite.ToUpperInvariant()} · {n} SCENE · {dates} · {L.Place(src.use).ToUpperInvariant()}")
                    : L.F($"<color=#4FD6FF>></color> {src.satellite.ToUpperInvariant()} · {n} SCENES · {dates} · {L.Place(src.use).ToUpperInvariant()}"));
            }
            var m = d.model;
            if (district.Model.UsesEnmap)
                parts.Add(L.F($"<color=#4FD6FF>></color> HEAT MODEL · ENMAP {(d.enmap.UsesSpectrum ? L.T("MATERIALS + FULL SPECTRUM") : L.T("MATERIAL FRACTIONS"))} · R² {d.enmap.r2Enmap:0.00} SPATIAL CV (SENTINEL-2 {d.enmap.r2Sentinel2:0.00}) · ±{d.enmap.maeEnmap:0.0} °C · {(d.enmap.modelBlocks > 0 ? d.enmap.modelBlocks : m.nBlocks):N0} BLOCKS"));
            else
                parts.Add(L.F($"<color=#4FD6FF>></color> HEAT MODEL · R² {m.r2SpatialCv:0.00} SPATIAL CV · ±{m.maeSpatialCv:0.0} °C · {m.nBlocks:N0} BLOCKS"));
            parts.Add(L.F($"<color=#4FD6FF>></color> {(d.ResidentsFromGhsl ? "GHS-POP 2025" : "WORLDPOP 2024")} · {district.Model.TotalResidents():N0} RESIDENTS IN THIS DISTRICT"));
            if (d.HasQuality)
                parts.Add(L.F($"<color=#4FD6FF>></color> DATA CONFIDENCE · {d.dataQuality.high:P0} HIGH · {d.dataQuality.medium:P0} MEDIUM · {d.dataQuality.low:P0} LOW"));
            parts.Add(L.F($"<color=#4FD6FF>></color> CREDITS · {Credits()}"));
            return string.Join("      ", parts);
        }

        string Credits()
        {
            var parts = new List<string>
            {
                "Landsat 8/9 surface temperature: USGS",
                "Contains modified Copernicus Sentinel data [2023–2025]",
            };
            var h = district.Data.hyperspectral;
            if (h != null && h.available == 1) parts.Add(h.attribution);
            parts.Add(district.Data.ResidentsFromGhsl
                ? "Residents: GHSL GHS-POP 2025, European Commission JRC (CC BY 4.0)"
                : "Residents: WorldPop 2024 (CC BY 4.0)");
            var hs = district.Data.heightSources;
            if (district.Data.HasHeightSources && hs.ghsl > 0f || district.Data.HasQuality &&
                (district.Data.dataQuality.footprintReference ?? "").StartsWith("GHSL"))
                parts.Add("GHSL built-up height and surface R2023A, European Commission JRC (CC BY 4.0)");
            if (district.Data.HasQuality && district.Data.dataQuality.footprintsFilled > 0f)
                parts.Add("Footprints where OSM has none: Overture Maps (Google Open Buildings, Microsoft ML Buildings; ODbL)");
            bool openBuildings = !district.Data.HasHeightSources || hs.openBuildings > 0f || district.Data.HasGrowth;
            parts.Add(openBuildings
                ? "Buildings and growth: © OpenStreetMap contributors, Google Open Buildings 2.5D Temporal (CC BY 4.0)"
                : "Buildings: © OpenStreetMap contributors (heights from OSM tags, else 5 storeys)");
            parts.Add("Data access: Microsoft Planetary Computer, DLR EOC Geoservice");
            return string.Join("  ·  ", parts);
        }

        // ---------- lookup ----------

        T Find<T>(string name) where T : Component => FindIn<T>(transform, name);

        static T FindIn<T>(Transform root, string name) where T : Component
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                {
                    var c = t.GetComponent<T>();
                    if (c != null) return c;
                }
            Debug.LogError($"HUD element '{name}' ({typeof(T).Name}) not found; rebuild the scene with CoolCairo/Setup.");
            return null;
        }
    }
}
