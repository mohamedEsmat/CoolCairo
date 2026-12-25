using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace CoolCairo
{
    // Self-test of the Arabic version: CoolCairo.exe -selftest -lang ar.
    // The normal self-test checks English texts, so in Arabic it runs these checks instead:
    // the letter joiner and right-to-left order, the ASK questions in Arabic, and a walk
    // through the screens that lists every text still in English and every text the code
    // asked for that the tables do not have.
    public partial class SelfTest
    {
        // Latin words allowed inside Arabic: data sources, file formats, units, keys, names.
        static readonly HashSet<string> s_latinOk = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CoolCairo", "COOLCAIRO", "EnMAP", "Landsat", "Sentinel", "ECOSTRESS", "NASA", "ESA", "DLR", "USGS",
            "OpenStreetMap", "OSM", "WorldPop", "GHSL", "GHS", "POP", "Copernicus", "CMIP6", "ERA5", "Land",
            "Planet", "Tanager", "SkySat", "Google", "Microsoft", "Meta", "WRI", "Esri", "QGIS", "ArcGIS",
            "GeoTIFF", "DXF", "GeoJSON", "CSV", "JSON", "PDF", "AVI", "MP4", "PNG", "Windows", "Claude",
            "RMSE", "UTM", "EPSG", "CTRL", "ALT", "ESC", "SHIFT", "TAB", "ENTER", "SPACE", "F11", "WASD",
            "English", "UTC", "SDG", "MENA", "kWh", "MWh", "GWh", "UN", "Habitat", "HDR", "LST", "NDVI",
            "PRISMA", "EMIT", "USD", "macro", "F1", "GDAL", "Nominatim", "Santamouris", "Wang", "Open", "Buildings", "Temporal", "Overture", "Maps", "ODbL", "JRC", "Sentinel-2A", "WorldCover", "AVIRIS", "SWIR", "VNIR", "FCLS", "OLS", "WGS84", "SRTM", "DEM", "ALOS",
        };

        static readonly Regex s_latinWord = new Regex(@"[A-Za-z][A-Za-z]{2,}");

        // Mirrors TextMesh Pro's right-to-left layout: characters are laid from the right in the
        // order given, so reading the screen left to right is the string reversed.
        static string Visual(string s)
        {
            var (t, rtl) = ArabicText.ForTmp(s);
            if (!rtl) return s;
            var a = t.ToCharArray();
            Array.Reverse(a);
            return new string(a);
        }

        IEnumerator ArabicRun()
        {
            Debug.Log("[SelfTest] start (Arabic)");
            Shaper();

            IntroController intro = null;
            while ((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) yield return null;
            intro.ChooseMode(AppMode.Explore);
            intro.ChooseCity(0);
            DistrictView d = null;
            while ((d = FindFirstObjectByType<DistrictView>()) == null || d.Model == null) yield return null;
            yield return null;
            yield return null;

            var english = new Dictionary<string, string>();   // text -> where it was seen
            IEnumerator Look(string where)
            {
                yield return new WaitForSeconds(0.5f);
                foreach (var t in FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (!t.isActiveAndEnabled || t.GetComponentInParent<TMP_InputField>() != null) continue;
                    // The ticker ends with the data credits and licences, which stay in English.
                    if (t.name == "Footer") continue;
                    // What is drawn: a text placed in the scene is translated on its way to the screen.
                    string shown = L.TryExact(t.text ?? "", out var ar) ? ar : t.text ?? "";
                    string raw = Regex.Replace(shown, "<[^>]*>", " ");
                    var bad = s_latinWord.Matches(raw).Cast<Match>().Select(m => m.Value).Where(w => !s_latinOk.Contains(w)).Distinct().ToList();
                    string key = string.Join(" ", bad) + "  in: " + raw.Trim().Replace("\n", " / ");
                    if (bad.Count > 0 && !english.ContainsKey(key)) english[key] = $"{where} ({t.name})";
                }
            }

            foreach (ViewMode m in Enum.GetValues(typeof(ViewMode)))
            {
                if (m == ViewMode.Confidence && !d.Data.HasQuality) continue;
                d.SetMode(m);
                yield return Settle(d);
                yield return Look($"view {m}");
            }
            d.SetMode(ViewMode.Heat);
            d.SetNight(true);
            yield return Settle(d);
            yield return Look("night");
            d.SetNight(false);

            var dock = FindFirstObjectByType<GameDock>();
            foreach (GameDock.Panel p in Enum.GetValues(typeof(GameDock.Panel)))
            {
                dock?.Show(p);
                yield return Look($"dock {p}");
            }
            d.SetMode(ViewMode.Risk);
            d.Model.ApplyTargetedPlan();
            var dash = FindFirstObjectByType<PlanDashboard>();
            dash.SetOpen(true);
            yield return Look("plan results");
            dash.ShowCompare();
            dash.SavePlan(0);
            yield return Look("compare");
            dash.SetOpen(false);
            var drill = FindFirstObjectByType<KpiDrill>();
            foreach (KpiDrill.Card c in new[] { KpiDrill.Card.Temperature, KpiDrill.Card.Exposure, KpiDrill.Card.Residents })
            {
                drill?.Show(c);
                yield return Look($"card {c}");
            }
            drill?.Show(KpiDrill.Card.None);
            FindFirstObjectByType<LayerInfo>()?.SetOpen(true);
            yield return Look("colour key (i)");
            FindFirstObjectByType<LayerInfo>()?.SetOpen(false);
            FindFirstObjectByType<BlockDetails>()?.Show(d.Model.TargetedPlanBlocks()[0]);
            yield return Look("block card");
            var menu = FindFirstObjectByType<GameMenu>();
            if (menu != null)
            {
                menu.SetOpen(true);
                foreach (GameMenu.Tab tab in Enum.GetValues(typeof(GameMenu.Tab)))
                {
                    menu.Show(tab);
                    yield return Look($"menu {tab}");
                }
                menu.SetOpen(false);
            }
            var ask = FindFirstObjectByType<AssistantPanel>();
            if (ask != null)
            {
                ask.SetOpen(true);
                foreach (var (q, _) in AssistantBrain.ArabicRoutingSamples().Take(6)) ask.Ask(q);
                yield return Look("ASK");
                ask.SetOpen(false);
            }

            AskRouting();

            FindFirstObjectByType<BlockDetails>()?.Close();   // it would cover the label
            d.Model.Coating = RoofCoating.CoolingPaint;
            yield return RoofAndBlockLabel(d.Model, Enumerable.Range(0, d.Data.BlockCount).OrderByDescending(d.Model.RoofCoatedFrac).First());

            var shown = english.OrderBy(kv => kv.Value).Take(40).Select(kv => $"[{kv.Value}] {kv.Key}");
            Check("arabic: no text on the screens visited is still in English", english.Count == 0,
                  $"{english.Count} texts:\n  " + string.Join("\n  ", shown));
            var missing = L.Missing.OrderBy(s => s).ToList();
            Check("arabic: every text the app asked for has a translation", missing.Count == 0,
                  $"{missing.Count} missing:\n  " + string.Join("\n  ", missing.Take(60)));

            Debug.Log($"[SelfTest] SUMMARY {_passed} passed, {_failed} failed" +
                      (_failed > 0 ? ": " + string.Join("; ", _failures) : ""));
            Application.Quit(_failed > 0 ? 1 : 0);
        }

        void Shaper()
        {
            Check("arabic: tables loaded", L.TableSize > 1000, $"{L.TableSize} entries");

            string word = ArabicText.ForTmp("حرارة السطح").text;
            Check("arabic: letters are joined (no unjoined base letters left)",
                  word.All(c => c < '\u0621' || c > '\u064A'), word);
            Check("arabic: lam-alef becomes one letter", ArabicText.ForTmp("لا").text == "\uFEFB" && ArabicText.ForTmp("سلام").text.Contains('\uFEFC'),
                  ArabicText.ForTmp("سلام").text);
            Check("arabic: a text without Arabic stays left-to-right and unchanged",
                  ArabicText.ForTmp("45.9 °C") == ("45.9 °C", false));

            string v = Visual("المربع 412 من بيانات Landsat 9 و ECOSTRESS");
            Check("arabic: numbers and English names inside Arabic read left to right",
                  v.Contains("412") && v.Contains("Landsat 9") && v.Contains("ECOSTRESS"), v);
            Check("arabic: numbers with signs and decimals stay whole",
                  Visual("من 45.9 إلى 41.5 °م (-4.4)").Contains("45.9") && Visual("من 45.9 إلى 41.5 °م (-4.4)").Contains("-4.4"),
                  Visual("من 45.9 إلى 41.5 °م (-4.4)"));
            string br = Visual("(المربع)");
            Check("arabic: brackets are mirrored so they still enclose the word", br.StartsWith("(") && br.EndsWith(")"), br);
            string tagged = ArabicText.ForTmp("<color=#E6F1FF>تراجع</color> عن آخر رسم").text;
            Check("arabic: colour tags survive and stay balanced",
                  Regex.Matches(tagged, "<color=").Count == Regex.Matches(tagged, "</color>").Count && tagged.Contains("<color=#E6F1FF>"), tagged);

            // IMGUI lines: every line fits the width, and no letter is lost.
            string para = "يعرض هذا المخطط درجة حرارة السطح لكل مربع في الحي مع عدد السكان المعرضين للحرارة";
            var lines = ArabicText.ForLines(para, 120f, s => s.Length * 10f).Split('\n');
            int letters(string s) => s.Count(c => c != ' ' && c != '\n');
            Check("arabic: globe-screen lines wrap inside the width and keep every letter",
                  lines.Length > 2 && lines.All(l => l.Length * 10f <= 120f + 0.01f || !l.Contains(' ')) &&
                  letters(string.Concat(lines)) == letters(ArabicText.ForTmp(para).text),
                  string.Join(" | ", lines));
        }

        void AskRouting()
        {
            var wrong = new List<string>();
            int n = 0;
            foreach (var (q, topic) in AssistantBrain.ArabicRoutingSamples())
            {
                n++;
                string got = AssistantBrain.TopicOf(q);
                if (got != topic) wrong.Add($"{q} -> {got} (want {topic})");
            }
            Check("arabic: ASK understands the Arabic questions it suggests", n > 10 && wrong.Count == 0,
                  $"{n} samples, {wrong.Count} wrong:\n  " + string.Join("\n  ", wrong.Take(30)));
        }
    }
}
