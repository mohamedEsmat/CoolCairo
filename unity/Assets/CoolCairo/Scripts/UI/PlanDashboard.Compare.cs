using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Planner tools (app v1.4), the plan panel's COMPARE page:
    //   - a locked TODAY column (the district as measured, no measures) next to the saved plans, so
    //     every plan is read against today, not only against the other plan;
    //   - save the current plan as A or B, see both side by side (exposure removed with its range,
    //     residents, blocks, areas, trees, capital cost from published unit costs), load either back;
    //   - export: a summary CSV (current plan, A, B, unit costs and sources), a per-block CSV of the
    //     current plan, and a one-page report as PNG and PDF.
    public partial class PlanDashboard
    {
        public const string TabCompare = "PlanTab_Compare";
        public const string SaveA = "PlanSaveA", SaveB = "PlanSaveB", LoadA = "PlanLoadA", LoadB = "PlanLoadB";
        public const string ExportCsv = "PlanExportCsv", ExportPage = "PlanExportPage", ExportOpen = "PlanExportOpen";
        public const string CompareRowPrefix = "PlanCompareRow_";

        // Where exports go: Documents\CoolCairo\exports (the self-test points it elsewhere).
        public static string ExportDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CoolCairo", "exports");

        static readonly string[] ShortMeasures = { "roofs", "trees", "roads", "parks", "shade", "water" };

        RectTransform _comparePage;
        readonly InterventionModel.Snapshot[] _saved = new InterventionModel.Snapshot[2];
        readonly PlanSummary[] _savedSummary = new PlanSummary[2];
        readonly List<(TextMeshProUGUI today, TextMeshProUGUI a, TextMeshProUGUI b)> _compareCells =
            new List<(TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)>();
        Button _loadA, _loadB, _openFolder;
        TextMeshProUGUI _exportStatus;

        public PlanSummary SavedA => _savedSummary[0];
        public PlanSummary SavedB => _savedSummary[1];
        // The saved plan itself (0 = A, 1 = B), for the before/after swipe; null until saved.
        public InterventionModel.Snapshot SavedPlan(int slot) => _saved[slot];
        public string LastExportPng { get; private set; }
        public string LastExportPdf { get; private set; }
        public string LastExportSummaryCsv { get; private set; }
        public string LastExportBlocksCsv { get; private set; }
        public bool Exporting { get; private set; }

        static readonly (string label, Func<PlanSummary, string> value)[] CompareRows =
        {
            ("Measures", MeasuresCell),
            ("Materials", p => p.Source == MaterialSource.Enmap ? "EnMAP" : "Sentinel-2"),
            ("Exposure removed", p => p.HasPlan ? $"−{p.Pct:0}%" : "0%"),
            ("  weak – strong", p => p.RangeText),
            ("Heat exposure", p => $"{p.ExposureAfter:N0}"),
            ("Mean surface", p => L.F($"{p.MeanAfter:0.0} °C")),
            ("Above-typical heat", p => L.F($"{p.AboveAfter:N0} res.")),
            ("Blocks treated", p => $"{p.TreatedBlocks}"),
            ("Roofs coated", p => Area(p.AreaM2[0])),
            ("  paint", p => p.PaintText),
            ("Street trees", p => p.Trees >= 0.5f ? $"{p.Trees:N0}" : "–"),
            ("Pavement coated", p => Area(p.AreaM2[2])),
            ("Parks greened", p => Area(p.AreaM2[3])),
            ("Shade canopies", p => Area(p.AreaM2[4])),
            ("Streets watered", p => Area(p.AreaM2[5])),
            ("Capital cost", p => p.CostText),
            ("  per resident", p => p.CostPerResident > 0f ? PlanSummary.Money(p.CostPerResident) : "–"),
            ("Summer water", p => p.WaterCell),
            ("AC power saved", p => p.PowerText),
        };

        // "roofs·parks"; three or four do not fit the cell ("3 of 4", "all four"): the rows below list them.
        static string MeasuresCell(PlanSummary p)
        {
            if (!p.HasPlan) return L.T("none");
            var used = Enumerable.Range(0, p.AreaM2.Length).Where(k => p.AreaM2[k] > 0.5f).Select(k => L.T(ShortMeasures[k])).ToList();
            if (used.Count > 2 && (p.Shades || p.Waters)) return L.F($"{used.Count} measures");
            return used.Count == 4 ? L.T("all four") : used.Count == 3 ? L.T("3 of 4") : string.Join("·", used);
        }

        // Rows that have a value today; the rest (what a plan does or costs) read "–" there.
        static readonly string[] TodayRows = { "Heat exposure", "Mean surface", "Above-typical heat" };

        static string TodayCell(string label, PlanSummary today) =>
            label == "Measures" ? L.T("none")
            : label == "Materials" ? L.T("measured")
            : TodayRows.Contains(label) ? CompareRows.First(r => r.label == label).value(today)
            : "–";

        static string Area(float m2) => m2 < 0.5f ? "–" : m2 >= 1e4f ? L.F($"{m2 / 1e4f:0.0} ha") : L.F($"{m2:N0} m²");

        // ---------- save / load ----------

        public void SavePlan(int slot)
        {
            var model = _district.Model;
            _saved[slot] = model.Capture();
            _savedSummary[slot] = PlanSummary.Of(model, slot == 0 ? "Plan A" : "Plan B");
            RefreshCompare();
        }

        public void LoadPlan(int slot)
        {
            if (_saved[slot] == null) return;
            _district.Model.Restore(_saved[slot]);
            RefreshCompare();
        }

        void RefreshCompare()
        {
            if (_comparePage == null) return;
            var today = PlanSummary.Today(_district.Model);
            for (int r = 0; r < CompareRows.Length; r++)
            {
                _compareCells[r].today.text = TodayCell(CompareRows[r].label, today);
                _compareCells[r].a.text = _savedSummary[0] != null ? CompareRows[r].value(_savedSummary[0]) : "–";
                _compareCells[r].b.text = _savedSummary[1] != null ? CompareRows[r].value(_savedSummary[1]) : "–";
            }
            _loadA.interactable = _saved[0] != null;
            _loadB.interactable = _saved[1] != null;
            _openFolder.interactable = LastExportSummaryCsv != null;
        }

        // ---------- page ----------

        void BuildCompare()
        {
            _comparePage = MakePage("PlanCompare");
            Section(_comparePage, L.T("SAVE THE CURRENT PLAN AS"));
            var row = Row(_comparePage, "PlanSaveRow", 26, 6);
            var a = MakeButton(row, SaveA, L.T("Plan A"), 10, out _);
            var b = MakeButton(row, SaveB, L.T("Plan B"), 10, out _);
            Flex(a.gameObject); Flex(b.gameObject);
            a.onClick.AddListener(() => SavePlan(0));
            b.onClick.AddListener(() => SavePlan(1));

            var head = Row(_comparePage, "PlanCompareHead", 16, 6);
            Fixed(Label(head, "Blank", "", 10, HudStyle.Muted).gameObject, 92, 16);
            var ht = Label(head, "Today", L.T("TODAY"), 10, HudStyle.Muted, mono: true, bold: true, align: TextAlignmentOptions.MidlineRight);
            Fixed(ht.gameObject, 66, 16);
            var ha = Label(head, "A", L.T("PLAN A"), 10, HudStyle.ChromeBright, mono: true, bold: true, align: TextAlignmentOptions.MidlineRight);
            var hb = Label(head, "B", L.T("PLAN B"), 10, HudStyle.ChromeBright, mono: true, bold: true, align: TextAlignmentOptions.MidlineRight);
            Flex(ha.gameObject); Flex(hb.gameObject);
            for (int r = 0; r < CompareRows.Length; r++)
            {
                var line = Row(_comparePage, CompareRowPrefix + r, 15, 6);
                var l = Label(line, "Label", L.T(CompareRows[r].label), 10, HudStyle.Muted);
                Fixed(l.gameObject, 92, 15);
                string label = CompareRows[r].label;
                bool key = label == "Exposure removed" || label == "Capital cost";
                var ct = Label(line, "Today", "–", 10, HudStyle.Muted, mono: true, align: TextAlignmentOptions.MidlineRight);
                Fixed(ct.gameObject, 66, 15);
                var ca = Label(line, "A", "–", 10, key ? HudStyle.Good : HudStyle.Text, mono: true, bold: key, align: TextAlignmentOptions.MidlineRight);
                var cb = Label(line, "B", "–", 10, key ? HudStyle.Good : HudStyle.Text, mono: true, bold: key, align: TextAlignmentOptions.MidlineRight);
                if (r == 0 || label == "Capital cost" || label == "Summer water" || label == "AC power saved") ca.fontSize = cb.fontSize = 9;   // "roofs·trees", "$13.5–46.6 M"
                Flex(ca.gameObject); Flex(cb.gameObject);
                _compareCells.Add((ct, ca, cb));
            }
            row = Row(_comparePage, "PlanLoadRow", 24, 6);
            _loadA = MakeButton(row, LoadA, L.T("Load A"), 10, out _);
            _loadB = MakeButton(row, LoadB, L.T("Load B"), 10, out _);
            Flex(_loadA.gameObject); Flex(_loadB.gameObject);
            _loadA.onClick.AddListener(() => LoadPlan(0));
            _loadB.onClick.AddListener(() => LoadPlan(1));

            Divider(_comparePage);
            Section(_comparePage, L.T("EXPORT"));
            row = Row(_comparePage, "PlanExportRow", 26, 6);
            var csv = MakeButton(row, ExportCsv, "CSV", 10, out _);
            var page = MakeButton(row, ExportPage, L.T("Report PNG + PDF"), 10, out _);
            _openFolder = MakeButton(row, ExportOpen, L.T("Folder"), 10, out _);
            Fixed(csv.gameObject, 64, 26); Flex(page.gameObject); Fixed(_openFolder.gameObject, 76, 26);
            csv.onClick.AddListener(() => ExportCsvFiles());
            page.onClick.AddListener(() => { if (!Exporting) StartCoroutine(ExportReport()); });
            _openFolder.onClick.AddListener(() => Application.OpenURL("file:///" + ExportDir.Replace('\\', '/')));
            _exportStatus = Label(_comparePage, "PlanExportStatus", "", 10, HudStyle.Muted, wrap: true);
            var c = UnitCosts.Load();
            Label(_comparePage, "PlanCostNote",
                  L.F($"TODAY is the district as measured, with no measures; it stays fixed. Capital cost from published unit costs ({c.PriceText}), low to high; no maintenance. Summer water: irrigation for trees and parks (evaporation × plant factor × area), low to high; roofs and pavements need none. AC power saved by lighter roofs, if every top floor is cooled: insulated to poorly insulated roofs. Sources are listed in the CSV and the report. Loading a plan replaces the current one; Undo takes it back."),
                  10, HudStyle.Muted, wrap: true);
            RefreshCompare();
        }

        // ---------- export ----------

        string Stamp() => $"{_district.Data.name.Replace(' ', '_')}_{DateTime.Now:yyyyMMdd_HHmmss}";

        IEnumerable<PlanSummary> ExportPlans()
        {
            yield return PlanSummary.Of(_district.Model, "Current plan");
            foreach (var s in _savedSummary) if (s != null) yield return s;
        }

        public void ExportCsvFiles()
        {
            try
            {
                Directory.CreateDirectory(ExportDir);
                string stamp = Stamp();
                LastExportSummaryCsv = Path.Combine(ExportDir, $"CoolCairo_{stamp}_summary.csv");
                LastExportBlocksCsv = Path.Combine(ExportDir, $"CoolCairo_{stamp}_blocks.csv");
                // UTF-8 with BOM so Excel shows °C, m² and the minus signs.
                var utf8 = new System.Text.UTF8Encoding(true);
                File.WriteAllText(LastExportSummaryCsv, PlanSummary.SummaryCsv(_district.Data, ExportPlans().ToArray()), utf8);
                File.WriteAllText(LastExportBlocksCsv, PlanSummary.BlocksCsv(_district.Model, _district.Data), utf8);
                _exportStatus.text = L.F($"<color=#4CD08A>Saved</color> {Path.GetFileName(LastExportSummaryCsv)} and _blocks.csv\nin {ExportDir}");
            }
            catch (Exception e)
            {
                _exportStatus.text = L.F($"<color=#FFB547>Could not save: {e.Message}</color>");
            }
            RefreshCompare();
        }

        // One-page report: the 3D view with the plan (HUD hidden), then a page built over it with
        // the numbers, captured as PNG and wrapped as a one-page PDF. CSVs go out with it.
        IEnumerator ExportReport()
        {
            Exporting = true;
            ExportCsvFiles();
            var hud = GetComponentInParent<Canvas>()?.rootCanvas;
            if (hud != null) hud.enabled = false;
            yield return new WaitForEndOfFrame();
            var map = ScreenCapture.CaptureScreenshotAsTexture();
            var page = ReportPage.Build(_district, map, ExportPlans().ToArray(), _mono, _sans, _solid);
            yield return null;   // layout and text meshes
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            if (hud != null) hud.enabled = true;
            Destroy(page);
            Destroy(map);

            try
            {
                string stamp = Path.GetFileNameWithoutExtension(LastExportSummaryCsv ?? $"CoolCairo_{Stamp()}_summary").Replace("_summary", "");
                LastExportPng = Path.Combine(ExportDir, $"{stamp}_report.png");
                LastExportPdf = Path.Combine(ExportDir, $"{stamp}_report.pdf");
                File.WriteAllBytes(LastExportPng, shot.EncodeToPNG());
                File.WriteAllBytes(LastExportPdf, MinimalPdf.FromJpeg(shot.EncodeToJPG(92), shot.width, shot.height,
                                                                      $"CoolCairo plan report: {_district.Data.name}, {_district.Data.CityName}"));
                _exportStatus.text = L.F($"<color=#4CD08A>Saved</color> report PNG + PDF and two CSVs\nin {ExportDir}");
            }
            catch (Exception e)
            {
                _exportStatus.text = L.F($"<color=#FFB547>Could not save the report: {e.Message}</color>");
            }
            Destroy(shot);
            Exporting = false;
            RefreshCompare();
        }
    }
}
