using System.Collections;
using UnityEngine;

namespace CoolCairo
{
    // What the user came to do, chosen when the app opens: look at the heat of a built district and
    // plan measures (the app as it was), or review a plan for a future compound (Plan Review).
    public enum AppMode { Explore, Review }

    public static class AppModes
    {
        public static AppMode Current { get; set; } = AppMode.Explore;
        public const string ReviewCity = "newcairo";   // the only district with Plan Review data so far
    }

    // The globe screen's two questions: "What do you want to do?" and "Exit CoolCairo?".
    public partial class IntroController
    {
        public bool Choosing { get; private set; }
        public bool AskingExit { get; private set; }
        bool Modal => Choosing || AskingExit;
        static Rect ExitRect => new Rect(Screen.width - 136, Screen.height - 60, 120, 40);
        static Rect ModeRect => new Rect(Screen.width - 136 - 10 - 170, Screen.height - 60, 170, 40);

        // Explore leaves the globe open to pick a city; Review goes straight to the district that has it.
        public void ChooseMode(AppMode mode)
        {
            if (_phase != Phase.Globe) return;
            AppModes.Current = mode;
            Choosing = false;
            if (mode == AppMode.Review) StartCoroutine(OpenReview());
        }

        IEnumerator OpenReview()
        {
            _curtain = 0f;
            // The opening flight must be over before the city's loading screen takes the camera.
            while (!globeCamera.UserControl || globeCamera.Busy) { globeCamera.SkipFlight(); yield return null; }
            OnCityChosen(System.Array.FindIndex(Cities, c => c.Key == AppModes.ReviewCity));
        }

        public void AskExit(bool ask)
        {
            AskingExit = ask;
            if (ask) GUIUtility.keyboardControl = 0;
        }

        void DrawExitButton()
        {
            Panel(ExitRect, brackets: false);
            if (GUI.Button(ExitRect, "EXIT", _exitStyle)) AskExit(true);
        }

        void DrawModeButton()
        {
            Panel(ModeRect, brackets: false);
            if (GUI.Button(ModeRect, "CHANGE MODE", _exitStyle)) Choosing = true;
        }

        GUIStyle _cardText;

        void DrawChooser()
        {
            _cardText ??= new GUIStyle(_body) { fontSize = 16 };
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.01f, 0.015f, 0.03f, 0.72f));
            float w = Mathf.Min(1040f, Screen.width - 80f), cardW = (w - 24f) / 2f;
            const float h = 292f;
            float x = (Screen.width - w) / 2f, y = Mathf.Max(20f, (Screen.height - h - 110f) / 2f);
            GUI.Label(new Rect(x, y, w, 40), "COOLCAIRO <color=#4FD6FF>//</color> WHAT DO YOU WANT TO DO?", _title);
            y += 64f;
            ModeCard(new Rect(x, y, cardW, h), AppMode.Explore, "01 // EXISTING CITIES", "Explore a city",
                     "See how hot each block of a built district is and why. Paint trees, cool roofs and cool pavements, and see how much heat they remove.",
                     "Cairo, Casablanca, Algiers, Dubai, Riyadh, or search for another place.", "EXPLORE CITIES");
            ModeCard(new Rect(x + cardW + 24f, y, cardW, h), AppMode.Review, "02 // FUTURE COMPOUNDS  <color=#FFB547>IN DEVELOPMENT</color>", "Review a plan",
                     "Open your masterplan (DXF or GeoJSON) or draw one. Get a heat score out of 100, the hot spots, and changes with their cost and new score.",
                     "Works in New Cairo for now.", "REVIEW A PLAN");
            DrawExitButton();
        }

        void ModeCard(Rect r, AppMode mode, string tag, string title, string text, string where, string button)
        {
            bool over = GUI.enabled && r.Contains(Event.current.mousePosition);
            Panel(r, brackets: over);
            float w = r.width - 48f;
            GUI.Label(new Rect(r.x + 24, r.y + 20, w, 20), tag, _section);
            GUI.Label(new Rect(r.x + 24, r.y + 48, w, 40), title, _title);
            GUI.Label(new Rect(r.x + 24, r.y + 94, w, 88), text, _cardText);
            GUI.Label(new Rect(r.x + 24, r.y + 190, w, 34), where, _body);
            var b = new Rect(r.x + 24, r.yMax - 60, w, 40);
            Fill(b, over ? new Color(0.95f, 0.45f, 0.1f) : new Color(0.75f, 0.34f, 0.08f));
            GUI.Label(b, button, _exitStyle);
            if (GUI.Button(r, GUIContent.none, GUIStyle.none)) ChooseMode(mode);   // the whole card
        }

        void DrawExitQuestion()
        {
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.01f, 0.02f, 0.04f, 0.72f));
            var r = new Rect(Screen.width / 2f - 230, Screen.height / 2f - 85, 460, 170);
            Panel(r);
            GUI.Label(new Rect(r.x + 24, r.y + 18, 412, 38), ConfirmPopup.ExitTitle, _title);
            GUI.Label(new Rect(r.x + 24, r.y + 60, 412, 26), "The app will close.", _body);
            var no = new Rect(r.x + 24, r.yMax - 60, 201, 40);
            var yes = new Rect(no.xMax + 10, no.y, 201, 40);
            Panel(no, brackets: false);
            Fill(yes, new Color(0.75f, 0.34f, 0.08f));
            if (GUI.Button(no, ConfirmPopup.ExitNo.ToUpperInvariant(), _exitStyle)) AskExit(false);
            if (GUI.Button(yes, ConfirmPopup.ExitYes.ToUpperInvariant(), _exitStyle)) QuitGuard.Quit();
        }
    }
}
