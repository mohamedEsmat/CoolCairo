using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // "Are you sure?" window for the district HUD: GLOBE and EXIT ask here before leaving.
    // Esc, the second button or a click outside keeps the user where they are.
    // The globe screen draws its own in the same words (IntroController.Modes.cs).
    public class ConfirmPopup : MonoBehaviour
    {
        public const string BackdropName = "ConfirmBackdrop", TitleName = "ConfirmTitle", BodyName = "ConfirmBody",
                            YesName = "ConfirmYes", NoName = "ConfirmNo";
        // Shown texts (not const, so they can be translated; the language is fixed for the run).
        public static readonly string ExitTitle = L.T("Exit CoolCairo?"), ExitYes = L.T("Exit"), ExitNo = L.T("Stay");

        RectTransform _backdrop;
        TextMeshProUGUI _title, _body, _yes, _no;
        System.Action _onYes;

        public bool Open => _backdrop != null && _backdrop.gameObject.activeSelf;

        // Open now, or closed during this frame: the Esc that closes it must not also close
        // what is behind it or open the menu.
        static int s_frame = -1;
        public static bool HasKeys => Time.frameCount <= s_frame;

        public void Init(PlanDashboard dash)
        {
            // Above the menu (110), which can also ask.
            _backdrop = BlockDetails.Modal(dash, transform, BackdropName, 130, Cancel);
            var panel = dash.Glass(_backdrop, "ConfirmPanel");
            panel.GetComponent<Image>().color = new Color(0.035f, 0.06f, 0.09f, 0.98f);
            panel.gameObject.AddComponent<ClickSink>();
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(460, 0);
            PlanDashboard.Column(panel.gameObject, new RectOffset(24, 24, 20, 20), 12, fit: true);
            _title = dash.Label(panel, TitleName, "", 18, HudStyle.Text, bold: true);
            _body = dash.Label(panel, BodyName, "", 13, HudStyle.Muted, wrap: true, align: TextAlignmentOptions.TopLeft);
            _body.overflowMode = TextOverflowModes.Overflow;
            var row = PlanDashboard.Row(panel, "ConfirmButtons", 38, 10);
            var no = dash.MakeButton(row, NoName, "", 12, out _no);
            no.onClick.AddListener(Cancel);
            var yes = dash.MakeButton(row, YesName, "", 12, out _yes);
            yes.onClick.AddListener(Accept);
            dash.Tab(yes, true);
            foreach (var b in new[] { no, yes })
            {
                PlanDashboard.Layout(b.gameObject).preferredWidth = 0;
                PlanDashboard.Flex(b.gameObject);
            }
            _backdrop.gameObject.SetActive(false);
        }

        public void Ask(string title, string body, string yes, string no, System.Action onYes)
        {
            _title.text = title;
            _body.text = body;
            _yes.text = yes;
            _no.text = no;
            _onYes = onYes;
            _backdrop.gameObject.SetActive(true);
            s_frame = Time.frameCount + 1;
        }

        void Accept()
        {
            Cancel();
            _onYes?.Invoke();
        }

        public void Cancel() => _backdrop.gameObject.SetActive(false);

        void Update()
        {
            if (!Open) return;
            s_frame = Time.frameCount + 1;
            if (Input.GetKeyDown(KeyCode.Escape)) { s_frame = Time.frameCount; Cancel(); }
        }
    }
}
