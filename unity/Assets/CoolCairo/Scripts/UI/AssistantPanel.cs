using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // ASK: a chat beside PLAN RESULTS that answers questions about the district, the plan and the
    // app (AssistantBrain). Offline and rule-based: no language model. Opening it closes the plan
    // panel and the other way round; both sit in the same place, over the colour key.
    // Built at runtime with PlanDashboard's primitives, so it matches the HUD and needs no scene change.
    public class AssistantPanel : MonoBehaviour
    {
        public const string ToggleName = "AskToggle", PanelName = "AskPanel", InputName = "AskInput",
                            SendName = "AskSend", ChipPrefix = "AskChip_", MessagesName = "AskMessages";
        public const string ShowBlockChip = "Show me that block";
        // The chip as shown (the brain offers it translated); ShowBlockChip stays English for tests.
        static string ShowBlockText => L.T("Show me that block");
        const float PanelWidth = 360f, PanelHeight = 540f;
        const int Chips = 4;

        DistrictView _district;
        PlanDashboard _dash;
        DistrictUI _ui;
        OrbitCamera _camera;
        RectTransform _panel, _content;
        ScrollRect _scroll;
        TMP_InputField _input;
        Button _toggle;
        TextMeshProUGUI _toggleLabel;
        GameObject _legend;
        readonly List<(Button button, TextMeshProUGUI label)> _chips = new List<(Button, TextMeshProUGUI)>();
        bool _greeted, _busy;

        public AssistantBrain Brain { get; private set; }
        public bool Open => _panel != null && _panel.gameObject.activeSelf;
        public bool Busy => _busy;
        public AssistantAnswer LastAnswer { get; private set; }
        public int Messages => _content == null ? 0 : _content.childCount;
        public IEnumerable<string> ChipTexts => _chips.Where(c => c.button.gameObject.activeSelf).Select(c => c.label.text);
        // Tests and screenshots: answers appear at once, without the thinking pause or the typing.
        public bool Instant { get; set; }

        public void Init(DistrictView district, PlanDashboard dash, DistrictUI ui, InterventionBrush brush)
        {
            _district = district;
            _dash = dash;
            _ui = ui;
            _camera = FindFirstObjectByType<OrbitCamera>();
            _legend = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == HudStyle.Legend)?.gameObject;
            Brain = new AssistantBrain(district, () => ui.PinnedBlock, () => brush != null ? brush.HoverBlock : -1, () => dash);
            Instant = System.Environment.GetCommandLineArgs().Any(a => a == "-selftest" || a == "-demoshot");
            Build();
            SetOpen(false);
        }

        void Build()
        {
            var root = (RectTransform)transform;
            const float top = -16 - 56 - 14 - 112 - 10;   // the PLAN RESULTS button's row

            // Left of PLAN RESULTS, same row and style.
            _toggle = _dash.MakeButton(root, ToggleName, L.T("▸  ASK"), 12, out _toggleLabel);
            var trt = (RectTransform)_toggle.transform;
            trt.anchorMin = trt.anchorMax = trt.pivot = new Vector2(1, 1);
            trt.anchoredPosition = new Vector2(-16 - 190 - 8, top);
            trt.sizeDelta = new Vector2(96, 30);
            _toggle.onClick.AddListener(() => SetOpen(!Open));

            _panel = _dash.Glass(root, PanelName);
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(1, 1);
            _panel.anchoredPosition = new Vector2(-16, top - 30 - 8);
            _panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            PlanDashboard.Column(_panel.gameObject, new RectOffset(16, 16, 12, 14), 8, fit: false);

            _dash.Section(_panel, L.T("⌜ ASK ABOUT THIS DISTRICT ⌝"));
            var note = _dash.Label(_panel, "AskNote",
                L.T("Offline · answers from this district's data and your plan · no AI model yet"), 10, HudStyle.Muted, wrap: true);
            PlanDashboard.Fixed(note.gameObject, -1, 14);

            BuildMessages();

            var chipRows = new[] { PlanDashboard.Row(_panel, "AskChips1", 24, 6), PlanDashboard.Row(_panel, "AskChips2", 24, 6) };
            for (int i = 0; i < Chips; i++)
            {
                var b = _dash.MakeButton(chipRows[i / 2], ChipPrefix + i, "", 10, out var label);
                label.font = note.font;   // the sans face: narrower than the buttons' mono
                label.fontStyle = FontStyles.Normal;
                label.characterSpacing = 0;
                label.enableAutoSizing = true;
                label.fontSizeMin = 8f;
                label.fontSizeMax = 11f;
                label.color = HudStyle.ChromeBright;
                PlanDashboard.Flex(b.gameObject);
                b.onClick.AddListener(() => Chip(label.text));
                _chips.Add((b, label));
            }

            var inputRow = PlanDashboard.Row(_panel, "AskInputRow", 30, 6);
            _input = MakeInput(inputRow);
            PlanDashboard.Flex(_input.gameObject);
            var send = _dash.MakeButton(inputRow, SendName, L.T("SEND"), 11, out _);
            PlanDashboard.Fixed(send.gameObject, 64, 30);
            send.onClick.AddListener(() => Ask(_input.text));
            _input.onSubmit.AddListener(q => { Ask(q); _input.ActivateInputField(); });

            SetChips(AssistantBrain.Starters);

            // Under the popup and the hover card, which stay on top of everything.
            foreach (var name in new[] { HudStyle.FigurePopup, HudStyle.Tooltip })
                root.Find(name)?.SetAsLastSibling();
        }

        void BuildMessages()
        {
            var view = new GameObject("AskScroll", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            view.transform.SetParent(_panel, false);
            view.GetComponent<Image>().color = new Color(0, 0, 0, 0);   // catches the scroll wheel
            var le = PlanDashboard.Layout(view);
            le.flexibleHeight = 1;
            le.minHeight = 120;

            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            viewport.SetParent(view.transform, false);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = viewport.offsetMax = Vector2.zero;

            _content = new GameObject(MessagesName, typeof(RectTransform)).GetComponent<RectTransform>();
            _content.SetParent(viewport, false);
            _content.anchorMin = new Vector2(0, 1);
            _content.anchorMax = new Vector2(1, 1);
            _content.pivot = new Vector2(0.5f, 1);
            _content.offsetMin = _content.offsetMax = Vector2.zero;
            PlanDashboard.Column(_content.gameObject, new RectOffset(0, 6, 0, 4), 6, fit: true);

            _scroll = view.GetComponent<ScrollRect>();
            _scroll.viewport = viewport;
            _scroll.content = _content;
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 24f;
        }

        TMP_InputField MakeInput(Transform parent)
        {
            var go = new GameObject(InputName, typeof(RectTransform), typeof(Image));
            go.SetActive(false);   // wire everything before the field's OnEnable
            go.transform.SetParent(parent, false);
            var bg = go.GetComponent<Image>();
            bg.color = HudStyle.Button;
            var frame = _dash.Img(go.transform, "Frame", HudStyle.Chrome);
            PlanDashboard.Overlay(frame.rectTransform);
            frame.sprite = _panel.Find("Frame").GetComponent<Image>().sprite;
            frame.type = Image.Type.Sliced;

            var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            area.SetParent(go.transform, false);
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = new Vector2(10, 2);
            area.offsetMax = new Vector2(-10, -2);

            TextMeshProUGUI Text(string name, string text, Color color)
            {
                var t = _dash.Label(area, name, text, 12, color);
                var rt = t.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                t.overflowMode = TextOverflowModes.Overflow;
                return t;
            }
            var placeholder = Text("Placeholder", L.T("Ask about this district…"), HudStyle.Muted);
            placeholder.fontStyle = FontStyles.Italic;
            var text = Text("Text", "", HudStyle.Text);
            text.richText = false;

            var input = go.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.fontAsset = text.font;
            input.pointSize = 12;
            input.richText = false;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = 200;
            input.caretColor = HudStyle.Accent;
            input.customCaretColor = true;
            input.selectionColor = new Color(1f, 0.54f, 0.24f, 0.35f);
            input.targetGraphic = bg;
            go.SetActive(true);
            return input;
        }

        void Update()
        {
            if (!Open) return;
            // PLAN RESULTS opened (its button or P): it takes the place.
            if (_dash.Open) { SetOpen(false); return; }
            if (_legend != null && _legend.activeSelf) _legend.SetActive(false);
            if (Input.GetKeyDown(KeyCode.Escape) && !DistrictUI.Typing && _ui.PinnedBlock < 0) SetOpen(false);
        }

        public void SetOpen(bool open)
        {
            if (open && _dash.Open) _dash.SetOpen(false);
            _panel.gameObject.SetActive(open);
            if (_legend != null) _legend.SetActive(!open && !_dash.Open);
            _toggleLabel.text = open ? L.T("▾  ASK") : L.T("▸  ASK");
            _toggle.targetGraphic.color = open ? HudStyle.Accent : HudStyle.Button;
            _toggleLabel.color = open ? HudStyle.AccentText : HudStyle.Text;
            if (!open) return;
            if (!_greeted)
            {
                _greeted = true;
                var hello = Brain.Ask("hi");
                Add(false, hello.Text);
                SetChips(hello.FollowUps);
            }
            if (!Instant) _input.ActivateInputField();
        }

        // A suggestion: a question to ask, or the map action of the last answer.
        void Chip(string text)
        {
            if (text == ShowBlockText) ShowBlock(LastAnswer?.Block ?? -1);
            else Ask(text);
        }

        public void ShowBlock(int block)
        {
            if (block < 0 || _district == null) return;
            _ui.PinBlock(block);
            _camera?.FocusOn(_district.Data.BlockCentre(block));
        }

        public void Ask(string question)
        {
            question = question?.Trim();
            if (_busy || string.IsNullOrEmpty(question)) return;
            if (!Open) SetOpen(true);
            _input.text = "";
            Add(true, question);
            if (Instant) Answer(Brain.Ask(question), Add(false, ""), instant: true);
            else StartCoroutine(Reply(question));
        }

        IEnumerator Reply(string question)
        {
            _busy = true;
            var label = Add(false, "·");
            float until = Time.unscaledTime + 0.45f;
            while (Time.unscaledTime < until)
            {
                label.text = new string('·', 1 + (int)(Time.unscaledTime * 6f) % 3);
                yield return null;
            }
            var answer = Brain.Ask(question);
            Answer(answer, label, instant: false);
            label.ForceMeshUpdate();
            int total = label.textInfo.characterCount;
            float shown = 0f;
            while (shown < total)
            {
                shown += Time.unscaledDeltaTime * 520f;
                label.maxVisibleCharacters = Mathf.Min(total, (int)shown);
                ScrollToEnd();
                yield return null;
            }
            label.maxVisibleCharacters = 99999;
            ScrollToEnd();
            _busy = false;
        }

        void Answer(AssistantAnswer answer, TextMeshProUGUI label, bool instant)
        {
            LastAnswer = answer;
            label.text = answer.Text;
            label.maxVisibleCharacters = instant ? 99999 : 0;
            var next = answer.FollowUps.Where(f => f != ShowBlockText || answer.Block >= 0).ToList();
            SetChips(next.Count > 0 ? next : AssistantBrain.Starters.ToList());
            ScrollToEnd();
        }

        void SetChips(IEnumerable<string> texts)
        {
            var list = texts.Take(Chips).ToList();
            for (int i = 0; i < _chips.Count; i++)
            {
                bool has = i < list.Count;
                _chips[i].button.gameObject.SetActive(has);
                if (has) _chips[i].label.text = list[i];
            }
            // An empty second row would leave a gap: hide it.
            _chips[2].button.transform.parent.gameObject.SetActive(list.Count > 2);
        }

        // One message: a tinted card with who said it and the text.
        TextMeshProUGUI Add(bool user, string text)
        {
            var bubble = _dash.Img(_content, user ? "AskUser" : "AskBot",
                                   user ? new Color(1f, 0.54f, 0.24f, 0.12f) : new Color(0.31f, 0.84f, 1f, 0.06f));
            var v = bubble.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = user ? new RectOffset(40, 10, 6, 7) : new RectOffset(10, 10, 6, 7);
            v.spacing = 2;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            var who = _dash.Label(bubble.transform, "Who", user ? L.T("YOU") : L.T("COOLCAIRO · OFFLINE"), 9,
                                  user ? HudStyle.Accent : HudStyle.ChromeBright, mono: true, bold: true,
                                  align: user ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
            who.characterSpacing = 2;
            var body = _dash.Label(bubble.transform, "Text", text, 11.5f, HudStyle.Text, wrap: true,
                                   align: user ? TextAlignmentOptions.TopRight : TextAlignmentOptions.TopLeft);
            body.overflowMode = TextOverflowModes.Overflow;
            body.lineSpacing = 4;
            ScrollToEnd();
            return body;
        }

        void ScrollToEnd()
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            _scroll.verticalNormalizedPosition = 0f;
        }
    }
}
