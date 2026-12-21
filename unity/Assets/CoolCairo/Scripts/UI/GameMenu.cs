using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace CoolCairo
{
    // ☰ MENU (app v1.6): data confidence, model notes, controls and settings in one large window,
    // out of the sidebar. The MENU button in the top bar or Esc (when nothing else is open) opens
    // it; Esc, × or a click outside closes it.
    [DefaultExecutionOrder(-500)]   // reads Esc before the panels that close on it
    public class GameMenu : MonoBehaviour
    {
        public enum Tab { Confidence, Notes, Controls, Settings }
        public const string ButtonName = "MenuButton", PanelName = "GameMenu", CloseName = "GameMenuClose",
                            TabPrefix = "MenuTab_", PagePrefix = "MenuPage_", ShowConfidenceName = "MenuShowConfidence",
                            SettingPrefix = "MenuSetting_";
        static readonly string[] TabNames = { L.T("DATA CONFIDENCE"), L.T("MODEL NOTES"), L.T("CONTROLS"), L.T("SETTINGS") };

        DistrictView _district;
        DistrictUI _ui;
        PlanDashboard _dash;
        PanelFolds _folds;
        RectTransform _backdrop;
        readonly Dictionary<Tab, Button> _tabs = new Dictionary<Tab, Button>();
        readonly Dictionary<Tab, GameObject> _pages = new Dictionary<Tab, GameObject>();
        readonly Dictionary<string, TextMeshProUGUI> _settingLabels = new Dictionary<string, TextMeshProUGUI>();
        TextMeshProUGUI _confidenceText;
        TextMeshProUGUI _spotText;

        // The Cairo blind check (150 points, 16 Dec 2026) and the user's own spot checks.
        public string SpotText()
        {
            var spot = _ui.GetComponent<SpotCheck>();
            string s = L.T("The app shows random blocks from straight above on the satellite photo, buildings hidden, and you pick what covers most of each.") + " " +
                       L.T("It compares your answer with the materials map's largest share and keeps the tally.");
            if (_district.Data.Tested)
                s += "\n" + L.T("<color=#E6F1FF>Cairo blind check:</color> 150 points rated from high-resolution photos without seeing the map: macro-F1 0.47 (sand 0.71, green 0.72, roofs and asphalt 0.30–0.33); strict agreement 31%, 40% without the 68 borderline points.");
            string mine = spot != null ? spot.Summary() : "";
            s += mine.Length > 0 ? "\n" + L.F($"<color=#4CD08A>So far, {mine}.</color>") : "\n" + L.T("No spot check yet in this city.");
            return s;
        }

        public bool Open => _backdrop != null && _backdrop.gameObject.activeSelf;
        public Tab Shown { get; private set; } = Tab.Notes;

        public void Init(DistrictView district, DistrictUI ui, PlanDashboard dash, PanelFolds folds,
                         TextMeshProUGUI modelText, TextMeshProUGUI controls)
        {
            _district = district;
            _ui = ui;
            _dash = dash;
            _folds = folds;
            BuildButton();
            Build(modelText, controls);
            SlimSidebar();
            _backdrop.gameObject.SetActive(false);
        }

        // MENU sits left of ‹ GLOBE in the top bar, styled like it, with a drawn ☰ icon.
        void BuildButton()
        {
            var globe = _ui.transform.GetComponentsInChildren<Button>(true).First(b => b.name == HudStyle.GlobeButton);
            var b = Instantiate(globe, globe.transform.parent);
            b.name = ButtonName;
            b.transform.SetSiblingIndex(globe.transform.GetSiblingIndex());
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(() => SetOpen(!Open));
            var label = b.GetComponentInChildren<TextMeshProUGUI>();
            label.text = L.T("MENU");
            label.margin = new Vector4(18, 0, 0, 0);
            var le = b.GetComponent<LayoutElement>();
            if (le != null) { le.preferredWidth = le.minWidth = 104; }
            for (int i = 0; i < 3; i++)   // ☰
            {
                var bar = _dash.Img(b.transform, "MenuIconBar", HudStyle.Text).rectTransform;
                bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0, 0.5f);
                bar.sizeDelta = new Vector2(14, 2);
                bar.anchoredPosition = new Vector2(16, 5 - i * 5);
                PlanDashboard.Layout(bar.gameObject).ignoreLayout = true;
            }
        }

        void Build(TextMeshProUGUI modelText, TextMeshProUGUI controls)
        {
            _backdrop = BlockDetails.Modal(_dash, transform, PanelName + "Backdrop", 110, () => SetOpen(false));
            var panel = _dash.Glass(_backdrop, PanelName);
            panel.GetComponent<Image>().color = new Color(0.035f, 0.06f, 0.09f, 0.98f);
            panel.gameObject.AddComponent<ClickSink>();
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(940, 600);

            var head = Strip(panel, "GameMenuHead", new Vector2(24, -16), new Vector2(-24, -16), 28);
            var title = _dash.Label(head, "GameMenuTitle", L.T("MENU"), 15, HudStyle.ChromeBright, mono: true, bold: true);
            title.characterSpacing = 3;
            PlanDashboard.Flex(title.gameObject);
            var keys = _dash.Label(head, "GameMenuKeys", L.T("ESC TO CLOSE"), 10, HudStyle.Muted, mono: true,
                                   align: TextAlignmentOptions.MidlineRight);
            PlanDashboard.Fixed(keys.gameObject, 120, 28);
            var close = _dash.MakeButton(head, CloseName, "×", 14, out _);
            PlanDashboard.Fixed(close.gameObject, 32, 28);
            close.onClick.AddListener(() => SetOpen(false));

            // Tabs down the left, the page on the right.
            var tabs = new GameObject("GameMenuTabs", typeof(RectTransform)).GetComponent<RectTransform>();
            tabs.SetParent(panel, false);
            tabs.anchorMin = new Vector2(0, 0);
            tabs.anchorMax = new Vector2(0, 1);
            tabs.pivot = new Vector2(0, 1);
            tabs.offsetMin = new Vector2(24, 24);
            tabs.offsetMax = new Vector2(24 + 200, -60);
            PlanDashboard.Column(tabs.gameObject, new RectOffset(0, 0, 0, 0), 8, fit: false);
            tabs.GetComponent<VerticalLayoutGroup>().childForceExpandHeight = false;
            foreach (Tab t in System.Enum.GetValues(typeof(Tab)))
            {
                var b = _dash.MakeButton(tabs, TabPrefix + t, TabNames[(int)t], 12, out _);
                PlanDashboard.Fixed(b.gameObject, -1, 40);
                var tab = t;
                b.onClick.AddListener(() => Show(tab));
                _tabs[t] = b;
            }
            if (!_district.Data.HasQuality) _tabs[Tab.Confidence].gameObject.SetActive(false);

            var pages = new GameObject("GameMenuPages", typeof(RectTransform)).GetComponent<RectTransform>();
            pages.SetParent(panel, false);
            pages.anchorMin = Vector2.zero;
            pages.anchorMax = Vector2.one;
            pages.offsetMin = new Vector2(24 + 200 + 24, 24);
            pages.offsetMax = new Vector2(-24, -60);
            var div = _dash.Img(pages, "PagesDivider", HudStyle.Divider).rectTransform;
            div.anchorMin = Vector2.zero;
            div.anchorMax = new Vector2(0, 1);
            div.sizeDelta = new Vector2(1, 0);
            div.anchoredPosition = new Vector2(-12, 0);

            // DATA CONFIDENCE: what the labels mean for this district, and a button to see them on the map.
            var conf = Page(pages, Tab.Confidence);
            _dash.Section(conf, L.T("HOW MUCH TO TRUST EACH BLOCK"));
            _confidenceText = Body(conf, "MenuConfidenceText");
            var show = _dash.MakeButton(conf, ShowConfidenceName, L.T("SHOW CONFIDENCE ON THE MAP"), 12, out _);
            PlanDashboard.Fixed(show.gameObject, -1, 38);
            show.onClick.AddListener(() =>
            {
                _district.SetMode(ViewMode.Confidence);
                SetOpen(false);
            });

            // MODEL NOTES: the sidebar's notes text, larger.
            var notes = Page(pages, Tab.Notes);
            _dash.Section(notes, L.T("HOW THE MODEL WORKS AND HOW WELL IT FITS"));
            Adopt(modelText, notes);

            // Spot check (v1.12): on the confidence page, or under the notes where a city has none.
            var spotPage = _district.Data.HasQuality ? conf : notes;
            _dash.Section(spotPage, L.T("CHECK THE MATERIALS MAP YOURSELF"));
            _spotText = Body(spotPage, "MenuSpotCheckText");
            var spotButton = _dash.MakeButton(spotPage, SpotCheck.StartName, L.F($"SPOT-CHECK {SpotCheck.Blocks} RANDOM BLOCKS"), 12, out _);
            PlanDashboard.Fixed(spotButton.gameObject, -1, 38);
            spotButton.onClick.AddListener(() =>
            {
                SetOpen(false);
                _ui.GetComponent<SpotCheck>().Begin();
            });

            // CONTROLS: the sidebar's key list, larger.
            var keysPage = Page(pages, Tab.Controls);
            _dash.Section(keysPage, L.T("MOUSE AND KEYS"));
            Adopt(controls, keysPage);
            controls.lineSpacing = 14;
            controls.text += "\n" + L.T("<color=#E6F1FF>I          </color>all about the block under the mouse") +
                             "\n" + L.T("<color=#E6F1FF>ESC        </color>close a window · open this menu");

            // SETTINGS: display and layout switches.
            var settings = Page(pages, Tab.Settings);
            _dash.Section(settings, L.T("DISPLAY"));
            // Screen.fullScreen changes a frame later, so the label follows the wish.
            bool full = Screen.fullScreen;
            Setting(settings, "Fullscreen", L.T("Window or full screen (F11)"), () => full ? L.T("FULL SCREEN") : L.T("WINDOW"),
                    () => { full = !Screen.fullScreen; Screen.fullScreen = full; });
            Setting(settings, "Ticker", L.T("Scrolling satellite-data ticker at the bottom"),
                    () => _folds.IsFolded(PanelFolds.TickerFold) ? L.T("HIDDEN") : L.T("SHOWN"),
                    () => _folds.Toggle(PanelFolds.TickerFold));
            Setting(settings, "HidePanels", L.T("Hide every panel, map only (H)"), () => L.T("HIDE"),
                    () => { SetOpen(false); _folds.SetHudHidden(true); });
            Setting(settings, "OpenPanels", L.T("Unfold every panel that was folded"), () => L.T("UNFOLD"),
                    () => { foreach (var f in _folds.Folds.ToList()) _folds.Set(f, false); });
            _dash.Section(settings, L.T("SESSION"));
            Setting(settings, "Globe", L.T("Back to the globe to pick another city"), () => L.T("‹ GLOBE"),
                    () => _ui.transform.GetComponentsInChildren<Button>(true).First(b => b.name == HudStyle.GlobeButton).onClick.Invoke());
            Setting(settings, "Exit", L.T("Close CoolCairo"), () => L.T("EXIT"), _ui.AskExit);
            // Language (v1.13): the button names the other language in that language's own
            // letters, so it is not translated. In English the menu font has no Arabic letters
            // and nothing joins them, so the label gets the Arabic font and pre-joined letters.
            string other = L.Arabic ? "English" : ArabicText.ForLines("العربية", 100000f, w => 0f);
            Setting(settings, LanguageKey, L.T("Language of the app (CoolCairo starts again)"), () => other, _ui.AskLanguage);
            if (!L.Arabic)
            {
                var font = ArabicFontForEnglish();
                if (font != null) _settingLabels[LanguageKey].font = font;
            }

            Show(_district.Data.HasQuality ? Tab.Confidence : Tab.Notes);
        }

        // The sidebar keeps the view buttons and analysis maps; the rest moved here.
        void SlimSidebar()
        {
            var side = _ui.transform.GetComponentsInChildren<RectTransform>(true).First(t => t.name == HudStyle.Sidebar);
            bool afterView = false;
            foreach (Transform c in side)
            {
                if (c.name == "Divider") afterView = true;
                if (afterView) c.gameObject.SetActive(false);
            }
            // The data-confidence view is opened from the menu now.
            var confRow = side.GetComponentsInChildren<Button>(true)
                              .FirstOrDefault(b => b.name == HudStyle.ViewButtonPrefix + ViewMode.Confidence)?.transform.parent;
            if (confRow != null) confRow.gameObject.SetActive(false);
        }

        RectTransform Strip(RectTransform parent, string name, Vector2 left, Vector2 right, float h)
        {
            var row = PlanDashboard.Row(parent, name, h, 8);
            row.anchorMin = new Vector2(0, 1);
            row.anchorMax = new Vector2(1, 1);
            row.pivot = new Vector2(0.5f, 1);
            row.offsetMin = new Vector2(left.x, left.y - h);
            row.offsetMax = new Vector2(right.x, right.y);
            PlanDashboard.Layout(row.gameObject).ignoreLayout = true;
            return row;
        }

        // A page: a scrolling column filling the right side.
        RectTransform Page(RectTransform pages, Tab tab)
        {
            var view = new GameObject(PagePrefix + tab, typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            view.SetParent(pages, false);
            PlanDashboard.Overlay(view);
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(view, false);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            PlanDashboard.Column(content.gameObject, new RectOffset(0, 12, 0, 0), 12, fit: true);
            var hit = view.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            _pages[tab] = view.gameObject;
            return content;
        }

        TextMeshProUGUI Body(Transform parent, string name)
        {
            var t = _dash.Label(parent, name, "", 15, HudStyle.Text, wrap: true, align: TextAlignmentOptions.TopLeft);
            t.lineSpacing = 8;
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        static void Adopt(TextMeshProUGUI t, Transform page)
        {
            t.transform.SetParent(page, false);
            t.gameObject.SetActive(true);
            t.fontSize = 15;
            t.color = HudStyle.Text;
            t.lineSpacing = 8;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Overflow;
            var le = PlanDashboard.Layout(t.gameObject);
            le.preferredHeight = le.minHeight = -1;
            le.ignoreLayout = false;
        }

        void Setting(Transform page, string key, string text, System.Func<string> state, System.Action act)
        {
            var row = PlanDashboard.Row(page, SettingPrefix + key, 40, 16);
            var label = _dash.Label(row, "Name", text, 14, HudStyle.Text);
            PlanDashboard.Flex(label.gameObject);
            var b = _dash.MakeButton(row, "Button", state(), 12, out var value);
            PlanDashboard.Fixed(b.gameObject, 140, 34);
            b.onClick.AddListener(() => { act(); RefreshSettings(); });
            _settingLabels[key] = value;
            _settingStates[key] = state;
        }

        public const string LanguageKey = "Language";   // SettingPrefix + this names the row
        static TMP_FontAsset s_arabicFont;

        // Noto Sans Arabic for the one Arabic word shown in English mode (in Arabic mode
        // ArabicTmp adds it as a fallback for every text).
        static TMP_FontAsset ArabicFontForEnglish()
        {
            if (s_arabicFont != null) return s_arabicFont;
            var font = Resources.Load<Font>("Lang/NotoSansArabic-Regular");
            if (font == null) { Debug.LogWarning("Arabic font missing"); return null; }
            s_arabicFont = TMP_FontAsset.CreateFontAsset(font, 72, 8, GlyphRenderMode.SDFAA, 1024, 1024,
                                                         AtlasPopulationMode.Dynamic, true);
            s_arabicFont.name = "NotoSansArabic SDF (menu)";
            return s_arabicFont;
        }

        readonly Dictionary<string, System.Func<string>> _settingStates = new Dictionary<string, System.Func<string>>();

        void RefreshSettings()
        {
            foreach (var kv in _settingStates) _settingLabels[kv.Key].text = kv.Value();
        }

        public void Show(Tab tab)
        {
            Shown = tab;
            foreach (var kv in _pages) kv.Value.SetActive(kv.Key == tab);
            foreach (var kv in _tabs) _dash.Tab(kv.Value, kv.Key == tab);
            if (tab == Tab.Confidence)
                _confidenceText.text = DistrictUI.ConfidenceHint(_district.Data) + "\n\n" +
                    L.T("<color=#8FA3BF>Each block is labelled HIGH, MEDIUM or LOW from three inputs: how much of its built-up area has mapped building outlines, how many building heights are measured rather than estimated, and where the resident counts come from. Hover a block to see its label; press I for the details.</color>");
            if (tab == Tab.Settings) RefreshSettings();
            if (_spotText != null) _spotText.text = SpotText();
        }

        public void SetOpen(bool open)
        {
            _backdrop.gameObject.SetActive(open);
            if (open) Show(Shown);
        }

        // Esc opens the menu only when it would close nothing else.
        void Update()
        {
            if (!Input.GetKeyDown(KeyCode.Escape) || DistrictUI.Typing || ConfirmPopup.HasKeys) return;
            if (Open) { SetOpen(false); return; }
            if (!SomethingOpen()) SetOpen(true);
        }

        bool SomethingOpen()
        {
            var drill = GetComponent<KpiDrill>();
            var tools = GetComponent<PlanTools>();
            var ask = GetComponent<AssistantPanel>();
            var info = GetComponent<LayerInfo>();
            var present = GetComponent<PresentMode>();
            var review = GetComponent<PlanReview>();
            return _ui.PinnedBlock >= 0 || _ui.FiguresOpen || (_ui.Details != null && _ui.Details.Open) ||
                   (drill != null && drill.Shown != KpiDrill.Card.None) ||
                   (tools != null && (tools.LassoArmed || tools.Selection.Count > 0)) ||
                   (ask != null && ask.Open) || (info != null && info.Open) || (present != null && present.Active) ||
                   (review != null && review.Running);
        }
    }
}
