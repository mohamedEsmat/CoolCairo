namespace CoolCairo
{
    // Closes the app. Callers ask first: ConfirmPopup in a district, IntroController on the globe.
    public static class QuitGuard
    {
        public static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            UnityEngine.Application.Quit();
#endif
        }
    }
}
