using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // The app's language: English (the default) or Arabic.
    //   L.T("Surface heat")              a fixed text
    //   L.F($"{n:N0} residents cooled")  a text with values: the table holds "{0:N0} residents cooled"
    // In English both return the text unchanged. In Arabic they look it up in the tables in
    // Resources/Lang/ar/*.json ({"items":[{"en": ..., "ar": ...}]}) and fall back to English
    // for anything not yet translated. Joining the letters and right-to-left order happen
    // later, where the text is drawn (ArabicTmp for TextMesh Pro, ArabicGui for IMGUI), so
    // what these return is plain Arabic that can also go into files.
    //
    // The choice is saved and takes effect when the app starts (SwitchTo restarts it);
    // -lang ar / -lang en on the command line override it for one run.
    public static class L
    {
        public const string PrefKey = "CoolCairo.Language";

        public static readonly bool Arabic = Decide();

        static Dictionary<string, string> s_ar, s_arSpaced;
        static readonly HashSet<string> s_missing = new HashSet<string>();

        static bool Decide()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-lang");
            if (i >= 0 && i + 1 < args.Length) return args[i + 1].Equals("ar", StringComparison.OrdinalIgnoreCase);
            try { return PlayerPrefs.GetString(PrefKey, "en") == "ar"; }
            catch (UnityException) { return false; }   // read off the main thread before start-up: English
        }

        public static string T(string en)
        {
            if (!Arabic || string.IsNullOrEmpty(en)) return en;
            return Lookup(en) ?? en;
        }

        public static string F(FormattableString fs)
        {
            if (fs == null) return null;
            if (!Arabic) return fs.ToString();
            string ar = Lookup(fs.Format);
            if (ar == null) return fs.ToString();
            try { return string.Format(ar, fs.GetArguments()); }
            catch (FormatException) { return fs.ToString(); }
        }

        // A text that is already finished (set in the scene, or built elsewhere): translated
        // only if the table has exactly this text.
        public static bool TryExact(string en, out string ar)
        {
            ar = null;
            if (!Arabic || string.IsNullOrEmpty(en)) return false;
            Load();
            // Scene texts: the table keys are read from the scene file, where long lines are
            // wrapped and a run of spaces can come out shorter, so also try with runs collapsed.
            if (s_ar.TryGetValue(en, out ar) || s_arSpaced.TryGetValue(Collapse(en), out ar)) return true;
            // The selected tool's label is the scene text made brighter (DistrictUI.ShowSelected).
            if (en.Contains("<alpha=#FF>") && TryExact(en.Replace("<alpha=#FF>", "<alpha=#B0>"), out ar))
            {
                ar = ar.Replace("<alpha=#B0>", "<alpha=#FF>");
                return true;
            }
            return false;
        }

        static string Collapse(string s) => System.Text.RegularExpressions.Regex.Replace(s, " {2,}", " ");

        // A name that comes from data (a district, a city, a data source): translated if the
        // tables know it, otherwise shown as it is (places analysed from inside the app).
        public static string Place(string en) => TryExact(en, out var ar) ? ar : en;

        // Texts asked for in Arabic that the tables do not have (for the self-test).
        public static IReadOnlyCollection<string> Missing { get { lock (s_missing) return s_missing.ToList(); } }
        public static int TableSize { get { Load(); return s_ar.Count; } }

        static string Lookup(string en)
        {
            Load();
            if (s_ar.TryGetValue(en, out var ar)) return ar;
            lock (s_missing) s_missing.Add(en);
            return null;
        }

        [Serializable] class Item { public string en, ar; }
        [Serializable] class Table { public Item[] items; }

        public static void Load()
        {
            if (s_ar != null) return;
            var d = new Dictionary<string, string>();
            foreach (var asset in Resources.LoadAll<TextAsset>("Lang/ar").OrderBy(a => a.name))
            {
                var table = JsonUtility.FromJson<Table>(asset.text);
                if (table?.items == null) continue;
                foreach (var it in table.items)
                    if (!string.IsNullOrEmpty(it.en) && !string.IsNullOrEmpty(it.ar) && !d.ContainsKey(it.en)) d[it.en] = it.ar;
            }
            var spaced = new Dictionary<string, string>();
            foreach (var kv in d) spaced[Collapse(kv.Key)] = kv.Value;
            s_arSpaced = spaced;
            s_ar = d;
        }

        // Save the choice and start the app again in that language.
        public static void SwitchTo(bool arabic)
        {
            PlayerPrefs.SetString(PrefKey, arabic ? "ar" : "en");
            PlayerPrefs.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            try
            {
                string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
            }
            catch (Exception e) { Debug.LogWarning("Could not restart: " + e.Message); }
            Application.Quit();
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            if (!Arabic) return;
            Load();
            ArabicTmp.Boot();
        }
    }
}
