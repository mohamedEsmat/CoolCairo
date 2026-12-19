using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Every HUD panel folds to its title with a [−] / [+] button, like the model notes: the view
    // buttons, the controls list, the result cards, the measure dock, the colour key and the ticker.
    // H hides the whole HUD for a clean look at the map (H again brings it back).
    // Folds are remembered between runs, except in test, screenshot and recording runs, which
    // always start with everything open so their output does not depend on the last session.
    public class PanelFolds : MonoBehaviour
    {
        public const string ViewFold = "Fold_View", ControlsFold = "Fold_Controls", ResultsFold = "Fold_Results",
                            ToolsFold = "Fold_Intervention", LegendFold = "Fold_Legend", TickerFold = "Fold_Ticker";
        public const string HiddenHint = "HudHiddenHint";
        const string PrefPrefix = "CoolCairo.fold.";
        const string NotesPref = "notes";
        const float KpiFoldShift = 70f;   // card height 112 → 42 (padding 24 + title 18)

        class Fold
        {
            public Button button;
            public TextMeshProUGUI label;
            public System.Action<bool> apply;
            public bool folded;
        }

        readonly Dictionary<string, Fold> _folds = new Dictionary<string, Fold>();
        Button _template;
        CanvasGroup _hudGroup;
        TextMeshProUGUI _hint;
        float _hintUntil;

        public bool HudHidden { get; private set; }
        List<(RectTransform rt, Vector2 home)> _movers = new List<(RectTransform, Vector2)>();
        // The slim dock (v1.6) moves the panels to the left: they no longer follow the result cards.
        public void ClearMovers() => _movers.Clear();
        // A real run (not a test) with no choice saved yet for this fold.
        public static bool Unsaved(string id) => Remember && !PlayerPrefs.HasKey(PrefPrefix + id);
        public bool IsFolded(string id) => _folds[id].folded;
        public Button FoldButton(string id) => _folds.TryGetValue(id, out var f) ? f.button : null;
        public IEnumerable<string> Folds => _folds.Keys;

        public void Init(Button modelButton, GameObject modelPanel, TMP_FontAsset mono)
        {
            _template = modelButton;

            FoldSidebar();
            FoldResults();
            FoldDock();
            FoldLegend();
            FoldTicker();

            // The model notes already fold; remember them too.
            if (Remembered(NotesPref) && !modelPanel.activeSelf)
                modelButton.onClick.Invoke();
            modelButton.onClick.AddListener(() => Save(NotesPref, modelPanel.activeSelf));

            foreach (var kv in _folds)
                Set(kv.Key, Remembered(kv.Key), save: false);

            _hudGroup = GetComponent<CanvasGroup>();
            if (_hudGroup == null) _hudGroup = gameObject.AddComponent<CanvasGroup>();
            BuildHint(mono);
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.H) && !DistrictUI.Typing) SetHudHidden(!HudHidden);
            if (_hint != null)
            {
                // "H · show panels" stays a few seconds after hiding, then fades to a faint reminder.
                float left = _hintUntil - Time.unscaledTime;
                _hint.alpha = HudHidden && !ShowMode.Presenting ? Mathf.Lerp(0.25f, 1f, Mathf.Clamp01(left)) : 0f;
            }
        }

        public void Toggle(string id) => Set(id, !_folds[id].folded);

        public void Set(string id, bool folded, bool save = true)
        {
            var f = _folds[id];
            f.folded = folded;
            f.apply(folded);
            f.label.text = folded ? "[+]" : "[−]";
            if (save) Save(id, folded);
        }

        public void SetHudHidden(bool hidden)
        {
            HudHidden = hidden;
            _hudGroup.alpha = hidden ? 0f : 1f;
            _hudGroup.blocksRaycasts = _hudGroup.interactable = !hidden;
            _hintUntil = Time.unscaledTime + 3f;
        }

        // Remembered folds, shared with the globe page. Test, screenshot and recording runs
        // neither read nor write them, so they always start fully open.
        static bool Remember => !DemoRecorder.Recording && !System.Environment.GetCommandLineArgs()
            .Any(a => a == "-selftest" || a == "-autotest" || a == "-demoshot" || a == "-screenshots" || a == "-record");

        public static bool Remembered(string id) => Remember && PlayerPrefs.GetInt(PrefPrefix + id, 0) == 1;

        public static void Save(string id, bool on)
        {
            if (!Remember) return;
            PlayerPrefs.SetInt(PrefPrefix + id, on ? 1 : 0);
            PlayerPrefs.Save();
        }

        // ---------- panels ----------

        // 01 // VIEW folds the view buttons, hint and analysis-maps button; 04 // CONTROLS the key list.
        void FoldSidebar()
        {
            var side = Child(transform, HudStyle.Sidebar);
            var layout = side.GetComponent<VerticalLayoutGroup>();
            int view = Index(side, "Section_01 // VIEW");
            int divider = Enumerable.Range(view + 1, side.childCount - view - 1).First(i => side.GetChild(i).name == "Divider");
            var viewBody = Body(side, "ViewBody", view + 1, divider, layout);
            Add(ViewFold, side.GetChild(view), new Vector2(1, 0.5f), new Vector2(1, 0.5f), Vector2.zero,
                folded => viewBody.gameObject.SetActive(!folded));

            int controls = Index(side, "Section_04 // CONTROLS");
            var controlsBody = Body(side, "ControlsBody", controls + 1, side.childCount, layout);
            Add(ControlsFold, side.GetChild(controls), new Vector2(1, 0.5f), new Vector2(1, 0.5f), Vector2.zero,
                folded => controlsBody.gameObject.SetActive(!folded));
        }

        // The three result cards fold to their titles; the PLAN RESULTS button moves up with them.
        void FoldResults()
        {
            var kpis = Child(transform, HudStyle.Kpis);
            var row = kpis.GetComponent<HorizontalLayoutGroup>();
            row.childForceExpandHeight = false;
            row.childAlignment = TextAnchor.UpperRight;
            var hidden = new List<GameObject>();
            foreach (Transform card in kpis)
                foreach (var name in new[] { HudStyle.KpiValue, HudStyle.KpiSub })
                {
                    var t = card.Find(name);
                    if (t != null) hidden.Add(t.gameObject);
                }
            _movers = new[] { PlanDashboard.ToggleName, PlanDashboard.PanelName, AssistantPanel.ToggleName, AssistantPanel.PanelName,
                                 PlanTools.ToggleName, PlanTools.PanelName }
                .Select(n => transform.Find(n) as RectTransform).Where(t => t != null)
                .Select(t => (rt: t, home: t.anchoredPosition)).ToList();
            Add(ResultsFold, kpis, new Vector2(0, 1), new Vector2(1, 1), new Vector2(-8, 0), folded =>
            {
                foreach (var go in hidden) go.SetActive(!folded);
                foreach (var (rt, home) in _movers) rt.anchoredPosition = home + new Vector2(0, folded ? KpiFoldShift : 0);
            });
        }

        // 03 // INTERVENTION folds the measure buttons, their hint and the brush column.
        void FoldDock()
        {
            var dock = Child(transform, HudStyle.Dock);
            var column = Child(dock, "ToolColumn");
            var header = Child(column, "ToolHeader");
            var body = Body(column, "ToolBody", 1, column.childCount, column.GetComponent<VerticalLayoutGroup>());
            var rest = new[] { "Rule", "BrushColumn" }.Select(n => dock.Find(n)).Where(t => t != null)
                                                       .Select(t => t.gameObject).ToArray();
            Add(ToolsFold, header, new Vector2(1, 0.5f), new Vector2(1, 0.5f), Vector2.zero, folded =>
            {
                body.gameObject.SetActive(!folded);
                foreach (var go in rest) go.SetActive(!folded);
            });
        }

        // The colour key folds to its title; the button sits in the top-right corner.
        void FoldLegend()
        {
            var legend = Child(transform, HudStyle.Legend);
            var title = Child(legend, HudStyle.LegendTitle).GetComponent<TextMeshProUGUI>();
            title.margin = new Vector4(0, 0, 52, 0);   // room for the button
            var body = Body(legend, "LegendBody", title.transform.GetSiblingIndex() + 1, legend.childCount,
                            legend.GetComponent<VerticalLayoutGroup>());
            Add(LegendFold, legend, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-12, -10),
                folded => body.gameObject.SetActive(!folded));
        }

        // The DOWNLINK tag is the ticker's button: folded, only the tag stays and the map
        // underneath can be painted.
        void FoldTicker()
        {
            var ticker = Child(transform, HudStyle.Ticker);
            var bar = ticker.GetComponent<Image>();
            var parts = new[] { "Line", "Viewport" }.Select(n => ticker.Find(n)).Where(t => t != null)
                                                     .Select(t => t.gameObject).ToArray();
            var tag = Child(ticker, "Tag");
            // The scrolling text starts after the button now.
            var viewport = ticker.Find("Viewport") as RectTransform;
            if (viewport != null) viewport.offsetMin += new Vector2(50, 0);
            Add(TickerFold, tag, new Vector2(1, 0.5f), new Vector2(0, 0.5f), new Vector2(6, 0), folded =>
            {
                bar.enabled = !folded;
                foreach (var go in parts) go.SetActive(!folded);
            });
        }

        // ---------- helpers ----------

        void Add(string id, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, System.Action<bool> apply)
        {
            var b = Instantiate(_template, parent);
            b.name = id;
            b.onClick.RemoveAllListeners();
            var le = b.GetComponent<LayoutElement>();
            if (le == null) le = b.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            var rt = (RectTransform)b.transform;
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.sizeDelta = new Vector2(44, 22);
            rt.anchoredPosition = pos;
            var f = new Fold { button = b, label = b.GetComponentInChildren<TextMeshProUGUI>(), apply = apply };
            _folds[id] = f;
            b.onClick.AddListener(() => Toggle(id));
        }

        // Moves children [from, to) of parent into a new column at their place, so one SetActive
        // folds them while other code keeps showing and hiding the children inside as before.
        static RectTransform Body(Transform parent, string name, int from, int to, VerticalLayoutGroup like)
        {
            // Frame brackets and other overlays (ignoreLayout) stay where they are.
            var kids = Enumerable.Range(from, to - from).Select(parent.GetChild)
                .Where(k => { var le = k.GetComponent<LayoutElement>(); return le == null || !le.ignoreLayout; }).ToList();
            var body = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            body.SetParent(parent, false);
            body.SetSiblingIndex(kids.Count > 0 ? kids[0].GetSiblingIndex() : from);
            var v = body.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = like != null ? like.spacing : 8;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = like == null || like.childForceExpandWidth;
            v.childForceExpandHeight = false;
            foreach (var k in kids) k.SetParent(body, false);
            return body;
        }

        static int Index(Transform parent, string name) =>
            Enumerable.Range(0, parent.childCount).First(i => parent.GetChild(i).name == name);

        static Transform Child(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t == null) Debug.LogError($"PanelFolds: '{name}' not found under '{parent.name}'");
            return t;
        }

        // A separate overlay canvas, so the hint stays visible while the HUD's own group is hidden.
        void BuildHint(TMP_FontAsset mono)
        {
            var go = new GameObject(HiddenHint, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var mine = GetComponent<CanvasScaler>();
            var scaler = go.GetComponent<CanvasScaler>();
            if (mine != null)
            {
                scaler.uiScaleMode = mine.uiScaleMode;
                scaler.referenceResolution = mine.referenceResolution;
                scaler.matchWidthOrHeight = mine.matchWidthOrHeight;
            }
            var t = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            t.transform.SetParent(go.transform, false);
            t.font = mono;
            t.fontSize = 13;
            t.characterSpacing = 2;
            t.color = HudStyle.ChromeBright;
            t.text = "H · SHOW PANELS";
            t.alignment = TextAlignmentOptions.Bottom;
            t.raycastTarget = false;
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0);
            rt.anchorMax = new Vector2(0.5f, 0);
            rt.pivot = new Vector2(0.5f, 0);
            rt.sizeDelta = new Vector2(400, 24);
            rt.anchoredPosition = new Vector2(0, 18);
            t.alpha = 0f;
            _hint = t;
        }
    }
}
