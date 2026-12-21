using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Spot check (app v1.12): anyone can check the materials map themselves. The app shows 20
    // random blocks one by one, from straight above, on the Sentinel-2 photo with the buildings
    // hidden and no colours that give the answer away. The user picks what covers most of the
    // block; the app compares it with the materials map's largest share. Answers are kept in
    // Documents\CoolCairo\spotchecks\<city>.json, across sessions, and the agreement shows in the
    // trust line next to the badge.
    public class SpotCheck : MonoBehaviour
    {
        public enum Cover { Roofs, Paved, Sand, Green }
        public static readonly string[] CoverNames = { "Roofs", "Paved / dark", "Sand / bare", "Green" };
        public const int Blocks = 20;
        public const string PanelName = "SpotCheckPanel", StartName = "SpotCheckStart", AnswerPrefix = "SpotCheck_",
                            SkipName = "SpotCheckSkip", StopName = "SpotCheckStop", TextName = "SpotCheckText";

        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CoolCairo", "spotchecks");

        DistrictView _district;
        PlanDashboard _dash;
        RectTransform _panel;
        TextMeshProUGUI _text;
        readonly List<int> _queue = new List<int>();
        int _at = -1;
        int _sessionAgree, _sessionAnswered;
        // What was on screen before, restored at the end.
        ViewMode _mode;
        bool _photo;
        Vector3 _target;
        float _yaw, _pitch, _dist;

        [Serializable]
        public class Answer { public int block; public int user; public int model; public string utc; }
        [Serializable]
        public class Record { public string city; public List<Answer> answers = new List<Answer>(); }

        public bool Running => _at >= 0;
        public int Current => Running && _at < _queue.Count ? _queue[_at] : -1;
        public Record Saved { get; private set; }
        public string FilePath => Path.Combine(Dir, Safe(FileCity) + ".json");
        // Cairo has two districts: New Cairo keeps its own answers.
        string FileCity => CityCatalog.Selected != null && CityCatalog.Selected.Hidden ? _district.Data.name : _district.Data.CityName;

        public void Init(DistrictView district, PlanDashboard dash)
        {
            _district = district;
            _dash = dash;
            Saved = Load();
            UpdateTrust();
            Build();
        }

        // The map's answer: the largest material share, folded into the four covers a person can
        // judge from a 10 m photo. EnMAP's shade is not a surface: the next largest share counts.
        public Cover ModelCover(int block)
        {
            foreach (var (name, _) in DistrictUI.Materials(_district.Data, _district.Model, block))
                switch (name)
                {
                    case "Pale roof": case "Dusty roof": case "Dark roof": return Cover.Roofs;
                    case "Asphalt": case "Dark ground": return Cover.Paved;
                    case "Sand": return Cover.Sand;
                    case "Green": return Cover.Green;
                }
            return Cover.Roofs;
        }

        public (int agree, int answered) Totals()
        {
            int n = Saved.answers.Count;
            return (Saved.answers.Count(a => a.user == a.model), n);
        }

        void Build()
        {
            _panel = _dash.Glass(transform, PanelName);
            // Bottom centre, clear of the result cards and the colour key; the block is mid-screen.
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0.5f, 0f);
            _panel.anchoredPosition = new Vector2(0, 70);
            _panel.GetComponent<Image>().color = new Color(0.035f, 0.06f, 0.09f, 0.97f);
            _panel.sizeDelta = new Vector2(620, 150);
            PlanDashboard.Column(_panel.gameObject, new RectOffset(16, 16, 12, 12), 8, fit: true);
            _text = _dash.Label(_panel, TextName, "", 13, HudStyle.Text, wrap: true);
            _text.richText = true;
            var row = PlanDashboard.Row(_panel, "SpotCheckAnswers", 32, 6);
            foreach (Cover c in Enum.GetValues(typeof(Cover)))
            {
                var b = _dash.MakeButton(row, AnswerPrefix + c, L.T(CoverNames[(int)c]), 11, out _);
                PlanDashboard.Flex(b.gameObject);
                var cover = c;
                b.onClick.AddListener(() => AnswerWith(cover));
            }
            var row2 = PlanDashboard.Row(_panel, "SpotCheckMore", 26, 6);
            var skip = _dash.MakeButton(row2, SkipName, L.T("Can't tell · skip"), 10, out _);
            PlanDashboard.Flex(skip.gameObject);
            skip.onClick.AddListener(Next);
            var stop = _dash.MakeButton(row2, StopName, L.T("Stop"), 10, out _);
            PlanDashboard.Flex(stop.gameObject);
            stop.onClick.AddListener(Stop);
            _panel.gameObject.SetActive(false);
        }

        public void Begin(int seed = -1)
        {
            if (Running) return;
            var d = _district.Data;
            var rng = seed >= 0 ? new System.Random(seed) : new System.Random();
            var valid = Enumerable.Range(0, d.BlockCount).Where(_district.Model.IsValid).ToList();
            _queue.Clear();
            _queue.AddRange(valid.OrderBy(_ => rng.Next()).Take(Blocks));
            _sessionAgree = _sessionAnswered = 0;
            var cam = FindFirstObjectByType<OrbitCamera>();
            _mode = _district.Mode;
            _photo = _district.PhotoGround;
            if (cam != null) { _target = cam.Target; _yaw = cam.Yaw; _pitch = cam.Pitch; _dist = cam.Distance; }
            _district.SetMode(ViewMode.Heat);       // no material colours on screen
            _district.SetPhotoGround(true);
            _district.SetBuildingsShown(false);
            _at = 0;
            _panel.gameObject.SetActive(true);
            _panel.SetAsLastSibling();
            ShowBlock();
        }

        void ShowBlock()
        {
            if (_at >= _queue.Count) { Stop(); return; }
            var d = _district.Data;
            int b = _queue[_at];
            var centre = new Vector3((b % d.cols + 0.5f) * d.blockSize, 0f, (b / d.cols + 0.5f) * d.blockSize);
            FindFirstObjectByType<OrbitCamera>()?.SetView(centre, 0f, 89f, d.blockSize * 4.5f);
            FindFirstObjectByType<BlockHighlight>()?.Focus(b, float.PositiveInfinity);
            string photo = _district.HasPhoto ? L.T("Sentinel-2 photo, 10 m pixels") : L.T("no photo for this city: judge from the map's ground");
            string sofar = _sessionAnswered > 0 ? L.F($"   <color=#8FA3BF>so far you agree with the map on {_sessionAgree} of {_sessionAnswered}</color>") : "";
            _text.text = L.F($"<b>SPOT CHECK</b>  block {_at + 1} of {_queue.Count}   <color=#8FA3BF>({photo}; buildings hidden; north up)</color>\nWhat covers <b>most</b> of the outlined block?{sofar}");
        }

        public void AnswerWith(Cover cover)
        {
            if (!Running) return;
            int b = Current;
            var model = ModelCover(b);
            Saved.answers.Add(new Answer { block = b, user = (int)cover, model = (int)model, utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") });
            _sessionAnswered++;
            if (cover == model) _sessionAgree++;
            Save();
            Next();
        }

        void Next()
        {
            if (!Running) return;
            _at++;
            ShowBlock();
        }

        public void Stop()
        {
            if (!Running) return;
            _at = -1;
            _panel.gameObject.SetActive(false);
            FindFirstObjectByType<BlockHighlight>()?.ClearFocus();
            _district.SetBuildingsShown(true);
            _district.SetPhotoGround(_photo);
            _district.SetMode(_mode);
            FindFirstObjectByType<OrbitCamera>()?.SetView(_target, _yaw, _pitch, _dist);
            UpdateTrust();
            GetComponent<DistrictUI>()?.RefreshModelText();
        }

        // Read the answers again from Dir (the self-test points Dir elsewhere and back).
        public void Reload()
        {
            Saved = Load();
            UpdateTrust();
        }

        public string Summary()
        {
            var (agree, n) = Totals();
            return n == 0 ? "" : L.F($"your spot check: {agree} of {n} blocks agree ({agree / (float)n:P0})");
        }

        // The trust line (next to the TESTED / CHECKS PENDING badge) carries the user's own result.
        void UpdateTrust() => _district.Data.spotCheckNote = Summary();

        Record Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var r = JsonUtility.FromJson<Record>(File.ReadAllText(FilePath));
                    if (r != null && r.answers != null) return r;
                }
            }
            catch (Exception e) { Debug.LogWarning($"Spot check file unreadable, starting a new one: {e.Message}"); }
            return new Record { city = _district.Data.CityName };
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, JsonUtility.ToJson(Saved, true));
            }
            catch (Exception e) { Debug.LogWarning($"Could not save the spot check: {e.Message}"); }
        }

        static string Safe(string s) => string.Concat((s ?? "city").Select(c => char.IsLetterOrDigit(c) ? c : '_'));

    }
}
