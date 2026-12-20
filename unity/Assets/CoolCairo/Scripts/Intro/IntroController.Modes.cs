using UnityEngine;

namespace CoolCairo
{
    // The globe screen's question before leaving: "Exit CoolCairo?".
    public partial class IntroController
    {
        public bool AskingExit { get; private set; }
        bool Modal => AskingExit;
        static Rect ExitRect => new Rect(Screen.width - 136, Screen.height - 60, 120, 40);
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
