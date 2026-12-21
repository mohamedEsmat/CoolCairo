using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // A saved plan as a file (app v1.5): every painted share per block and measure, the materials
    // and roof coat, the view (mode, colours, classes, hottest days), the where-first weights, the
    // camera and the selection. Plain JSON in Documents\CoolCairo\plans, so a plan can be mailed to
    // a colleague and opened on another computer. A plan opens only in the district it was made in.
    [Serializable]
    public class PlanFile
    {
        public const string Format = "coolcairo-plan";
        public const int CurrentVersion = 1;

        public string format = Format;
        public int version = CurrentVersion;
        public string app;
        public string saved;              // UTC, ISO 8601
        public string city;
        public string district;
        public int rows, cols;
        public float blockSize;
        public string materials;          // MaterialSource name
        public string coating;            // RoofCoating name
        public int treeYears;             // 1, 10 or 20 (0 in files without it: mature)
        public string view;               // ViewMode name
        public string palette;            // HeatPalette name
        public string classing;           // RiskClassing name
        public bool hottestDays;
        public float[] weights;
        public float[] cameraTarget;      // x, y, z in district metres
        public float cameraYaw, cameraPitch, cameraDistance;
        public PlanMeasure[] measures;
        public int[] selection;
    }

    [Serializable]
    public class PlanMeasure
    {
        public string measure;            // Intervention name
        public int[] blocks;              // only blocks with a share above zero
        public float[] shares;            // 0..1, same order as blocks
    }

    public partial class PlanTools
    {
        public const string SavePlanButton = "ToolsSavePlan", PlansFolderButton = "ToolsPlansFolder";
        public const string OpenPlanPrefix = "ToolsOpenPlan_", PlanFileText = "ToolsPlanText";
        public const string PlanExtension = ".plan.json";
        const int RecentPlans = 3;

        // Where plan files go (the self-test points it elsewhere).
        public static string PlansDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CoolCairo", "plans");

        public string LastPlanFile { get; private set; }
        public string PlanFileMessage => _planText != null ? _planText.text : "";
        TextMeshProUGUI _planText;
        readonly List<(Button button, TextMeshProUGUI label)> _openButtons = new List<(Button, TextMeshProUGUI)>();
        readonly List<string> _recent = new List<string>();

        partial void BuildFiles(RectTransform panel)
        {
            _dash.Divider(panel);
            _dash.Section(panel, L.T("PLAN FILE"));
            var row = PlanDashboard.Row(panel, "ToolsPlanRow", 26, 6);
            var save = _dash.MakeButton(row, SavePlanButton, L.T("Save plan"), 10, out _);
            PlanDashboard.Flex(save.gameObject);
            save.onClick.AddListener(() => SavePlan());
            var folder = _dash.MakeButton(row, PlansFolderButton, L.T("Folder"), 10, out _);
            PlanDashboard.Fixed(folder.gameObject, 80, 26);
            folder.onClick.AddListener(() =>
            {
                Directory.CreateDirectory(PlansDir);
                Application.OpenURL("file:///" + PlansDir.Replace('\\', '/'));
            });
            for (int i = 0; i < RecentPlans; i++)
            {
                var b = _dash.MakeButton(panel, OpenPlanPrefix + i, "", 9, out var label);
                PlanDashboard.Fixed(b.gameObject, -1, 22);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.margin = new Vector4(8, 0, 4, 0);
                int k = i;
                b.onClick.AddListener(() => { if (k < _recent.Count) OpenPlan(_recent[k]); });
                _openButtons.Add((b, label));
            }
            _planText = _dash.Label(panel, PlanFileText, "", 10, HudStyle.Muted, wrap: true);
            RefreshRecent();
        }

        // The newest plan files of this district first.
        public IReadOnlyList<string> RecentPlanFiles => _recent;

        public void RefreshRecent()
        {
            _recent.Clear();
            if (Directory.Exists(PlansDir))
                _recent.AddRange(Directory.GetFiles(PlansDir, "*" + PlanExtension)
                    .Where(f => Path.GetFileName(f).StartsWith(FilePrefix))
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(RecentPlans));
            for (int i = 0; i < _openButtons.Count; i++)
            {
                bool has = i < _recent.Count;
                _openButtons[i].button.gameObject.SetActive(has);
                if (has) _openButtons[i].label.text = L.F($"Open  {Path.GetFileName(_recent[i]).Replace(PlanExtension, "")}");
            }
            if (_planText != null && string.IsNullOrEmpty(_planText.text))
                _planText.text = _recent.Count == 0
                    ? L.T("Save painted blocks, view and camera; open here or on another PC.")
                    : L.T("Newest plans first; Folder for all.");
        }

        string FilePrefix => "CoolCairo_" + Safe(_district.Data.name) + "_";

        static string Safe(string s) =>
            new string((s ?? "district").Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());

        public PlanFile CapturePlan()
        {
            var d = _district.Data;
            var model = _district.Model;
            var snap = model.Capture();
            var measures = new List<PlanMeasure>();
            foreach (Intervention kind in Enum.GetValues(typeof(Intervention)))
            {
                var blocks = Enumerable.Range(0, d.BlockCount)
                    .Where(b => InterventionModel.Share(snap, kind, b) > 0f).ToArray();
                measures.Add(new PlanMeasure
                {
                    measure = kind.ToString(),
                    blocks = blocks,
                    shares = blocks.Select(b => (float)Math.Round(InterventionModel.Share(snap, kind, b), 4)).ToArray(),
                });
            }
            var cam = _camera;
            return new PlanFile
            {
                app = "CoolCairo " + Application.version,
                saved = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                city = d.CityName,
                district = d.name,
                rows = d.rows,
                cols = d.cols,
                blockSize = d.blockSize,
                materials = model.Source.ToString(),
                coating = model.Coating.ToString(),
                treeYears = model.TreeYears,
                view = _district.Mode.ToString(),
                palette = _district.Palette.ToString(),
                classing = _district.Classing.ToString(),
                hottestDays = _district.HotDays,
                weights = (float[])model.Weights.Clone(),
                cameraTarget = cam != null ? new[] { cam.Target.x, cam.Target.y, cam.Target.z } : null,
                cameraYaw = cam != null ? cam.Yaw : 0f,
                cameraPitch = cam != null ? cam.Pitch : 0f,
                cameraDistance = cam != null ? cam.Distance : 0f,
                measures = measures.ToArray(),
                selection = _selection.ToArray(),
            };
        }

        public string SavePlan(string path = null)
        {
            try
            {
                Directory.CreateDirectory(PlansDir);
                path ??= Path.Combine(PlansDir, FilePrefix + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + PlanExtension);
                var plan = CapturePlan();
                File.WriteAllText(path, JsonUtility.ToJson(plan, true));
                LastPlanFile = path;
                int blocks = plan.measures.SelectMany(m => m.blocks).Distinct().Count();
                _planText.text = L.F($"<color=#4CD08A>Saved</color> {Path.GetFileName(path)}: {blocks} painted blocks, view and camera.\nin {PlansDir}");
                RefreshRecent();
                return path;
            }
            catch (Exception e)
            {
                _planText.text = L.F($"<color=#FF6B5B>Could not save:</color> {e.Message}");
                return null;
            }
        }

        // Open a plan file; returns false (and says why) when it does not fit this district.
        public bool OpenPlan(string path)
        {
            PlanFile plan;
            try { plan = JsonUtility.FromJson<PlanFile>(File.ReadAllText(path)); }
            catch (Exception e)
            {
                _planText.text = L.F($"<color=#FF6B5B>Could not read</color> {Path.GetFileName(path)}: {e.Message}");
                return false;
            }
            string why = CheckPlan(plan);
            if (why != null)
            {
                _planText.text = L.F($"<color=#FF6B5B>Not opened:</color> {why}");
                return false;
            }
            ApplyPlan(plan);
            LastPlanFile = path;
            int blocks = plan.measures.SelectMany(m => m.blocks).Distinct().Count();
            _planText.text = L.F($"<color=#4CD08A>Opened</color> {Path.GetFileName(path)}: {blocks} painted blocks. Undo takes it back.");
            return true;
        }

        string CheckPlan(PlanFile plan)
        {
            var d = _district.Data;
            if (plan == null || plan.format != PlanFile.Format) return L.T("this is not a CoolCairo plan file.");
            if (plan.version > PlanFile.CurrentVersion) return L.F($"made by a newer app (plan version {plan.version}).");
            if (plan.rows != d.rows || plan.cols != d.cols || Mathf.Abs(plan.blockSize - d.blockSize) > 0.01f ||
                plan.district != d.name)
                return L.F($"made for {L.Place(plan.district)} ({L.Place(plan.city)}, {plan.cols}×{plan.rows} blocks); this is {L.Place(d.name)}.");
            foreach (var m in plan.measures ?? new PlanMeasure[0])
            {
                if (!Enum.TryParse(m.measure, out Intervention _)) return L.F($"unknown measure \"{m.measure}\".");
                if (m.blocks == null || m.shares == null || m.blocks.Length != m.shares.Length) return L.T("a measure's blocks and shares do not match.");
                if (m.blocks.Any(b => b < 0 || b >= d.BlockCount)) return L.T("a block number is outside the district.");
            }
            return null;
        }

        void ApplyPlan(PlanFile plan)
        {
            var model = _district.Model;
            var snap = model.Empty();
            foreach (var m in plan.measures ?? new PlanMeasure[0])
            {
                var kind = (Intervention)Enum.Parse(typeof(Intervention), m.measure);
                for (int i = 0; i < m.blocks.Length; i++)
                    if (model.IsValid(m.blocks[i]))
                        snap.shares[(int)kind][m.blocks[i]] = Mathf.Clamp01(m.shares[i]);
            }
            if (Enum.TryParse(plan.materials, out MaterialSource source)) snap.Source = source;
            if (Enum.TryParse(plan.coating, out RoofCoating coating)) snap.Coating = coating;
            model.Restore(snap);   // one undo step
            model.TreeYears = plan.treeYears > 0 ? plan.treeYears : InterventionModel.MatureTreeYears;

            if (plan.weights != null && plan.weights.Length == model.Weights.Length)
                for (int k = 0; k < plan.weights.Length; k++) _dash.SetWeight(k, plan.weights[k]);
            if (Enum.TryParse(plan.palette, out HeatPalette palette)) _district.SetPalette(palette);
            if (Enum.TryParse(plan.classing, out RiskClassing classing)) _district.SetRiskClassing(classing);
            if (_district.Data.HasHotDays) _district.SetHotDays(plan.hottestDays);
            if (Enum.TryParse(plan.view, out ViewMode mode)) _district.SetMode(mode);
            if (_camera != null && plan.cameraTarget != null && plan.cameraTarget.Length == 3 && plan.cameraDistance > 0f)
                _camera.SetView(new Vector3(plan.cameraTarget[0], plan.cameraTarget[1], plan.cameraTarget[2]),
                                plan.cameraYaw, plan.cameraPitch, plan.cameraDistance);
            if (plan.selection != null && plan.selection.Length > 0)
                SetSelection(plan.selection.Where(b => b >= 0 && b < _district.Data.BlockCount));
            else ClearSelection();
        }
    }
}
