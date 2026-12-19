using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CoolCairo
{
    // A whole presentation inside the app: slides (pictures with a see-through background) over the
    // live globe or district, and steps where the app itself is the slide (ShowMode.Scenes.cs).
    // The slides and their order are not part of the app: they come from a folder with a show.json,
    // either `-present <folder>` or a folder named Presentation next to the exe. Without one this does nothing.
    //   → Space Enter PageDown next · ← PageUp back · ↑ ↓ another style of the slide · number + Enter jump
    //   Tab or Esc hands the app over (try anything live), Tab or F5 comes back to the same step · B black
    // `-presentshots <folder>` walks through every step, saves a picture of each, checks it and quits.
    public partial class ShowMode : MonoBehaviour
    {
        [Serializable]
        public class Step
        {
            public string kind;        // "slide" or "live"
            public string stage;       // what is behind it: "globe", or a city key such as "cairo"
            public string scene;       // live: the scene's name
            public string[] styles;    // slide: the picture of each style, without .png
            public int first;          // slide: the style shown first
            public string title, caption;   // live: replace the scene's own words
            public bool skip;
            public bool Live => kind == "live";
        }

        [Serializable] class ShowFile { public string title; public Step[] steps; }

        static ShowMode s_instance;

        // The keyboard and the mouse belong to the presentation; the app's shortcuts stand down.
        public static bool Presenting => s_instance != null && s_instance._presenting;
        public static bool Loaded => s_instance != null;
        // Also for the frame the app is handed over in, or that same Esc would open the app's menu.
        public static bool HoldsKeys => s_instance != null && (s_instance._presenting || s_instance._handedOver == Time.frameCount);
        // A live step: the presenter may turn the camera with the mouse.
        public static bool CameraFree => !Presenting || s_instance.Now.Live;
        // The globe page draws nothing of its own, except during the flight into a city.
        public static bool HidesGlobeUi => Presenting && !s_instance._flying;
        public static bool ShowsCityNames => Presenting && s_instance.Now.Live && s_instance.Now.scene == "globe";

        string _folder;
        Step[] _steps;
        int _index, _style;
        bool _presenting, _ready, _applied, _flying, _black;
        float _stepTime;
        int _handedOver = -1;
        string _typed = "";
        readonly Dictionary<string, int> _styleOf = new Dictionary<string, int>();

        Step Now => _steps[_index];
        public int Index => _index;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (s_instance != null) return;
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-present");
            string folder = i >= 0 && i + 1 < args.Length ? args[i + 1]
                : Application.isEditor ? null : Path.Combine(Application.dataPath, "..", "Presentation");
            if (folder == null || !File.Exists(Path.Combine(folder, "show.json"))) return;
            ShowFile file;
            try { file = JsonUtility.FromJson<ShowFile>(File.ReadAllText(Path.Combine(folder, "show.json"))); }
            catch (Exception e) { Debug.LogError($"[Show] show.json could not be read: {e.Message}"); return; }
            var steps = file?.steps?.Where(s => !s.skip && (s.Live ? s.scene != null : s.styles != null && s.styles.Length > 0)).ToArray();
            if (steps == null || steps.Length == 0) { Debug.LogError("[Show] show.json has no steps"); return; }

            var go = new GameObject("ShowMode");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<ShowMode>();
            s_instance._folder = Path.GetFullPath(folder);
            s_instance._steps = steps;
            s_instance.ReadChoices();
            s_instance.BuildScreen();
            s_instance._presenting = true;
            s_instance._veil = 1f;
            s_instance.StartCoroutine(s_instance.StageLoop());
            s_instance.Go(0);
            Debug.Log($"[Show] {steps.Length} steps from {s_instance._folder}");
            int shots = Array.IndexOf(args, "-presentshots");
            if (shots >= 0 && shots + 1 < args.Length) s_instance.StartCoroutine(s_instance.ShotTour(args[shots + 1]));
        }

        // ---------- steps ----------

        void Go(int index, bool forward = true)
        {
            index = Mathf.Clamp(index, 0, _steps.Length - 1);
            // The flight is a passage, not a place to stop: going back passes over it.
            if (!forward && Now.scene == "flyin" && index > 0 && _steps[index].scene == "flyin") index--;
            if (!forward && _steps[index].scene == "flyin" && index > 0) index--;
            LeaveScene();
            _index = index;
            _style = Now.Live ? 0 : _styleOf.TryGetValue(Now.styles[0], out int s) ? s : Mathf.Clamp(Now.first, 0, Now.styles.Length - 1);
            _applied = false;
            _stepTime = 0f;
            if (Now.Live) HideSlide();
            else StartCoroutine(ShowSlide(Now.styles[_style]));
            // The next picture is read while this step is up, so it appears at once.
            var next = _steps.Skip(_index + 1).FirstOrDefault(x => !x.Live);
            if (next != null) StartCoroutine(Load(next.styles[_styleOf.TryGetValue(next.styles[0], out int n) ? n : Mathf.Clamp(next.first, 0, next.styles.Length - 1)]));
        }

        void Next()
        {
            if (_flying) { FindFirstObjectByType<IntroController>()?.SkipIntro(); return; }
            if (_index < _steps.Length - 1) Go(_index + 1);
        }

        void Back() { if (_index > 0) Go(_index - 1, forward: false); }

        void SwitchStyle(int by)
        {
            if (Now.Live || Now.styles.Length < 2) return;
            _style = (_style + by + Now.styles.Length) % Now.styles.Length;
            _styleOf[Now.styles[0]] = _style;
            StartCoroutine(ShowSlide(Now.styles[_style]));
            Say($"Style {Now.styles[_style]}   ·   {_style + 1} of {Now.styles.Length}   ·   ↑ ↓");
            SaveChoices();
        }

        // The styles picked with ↑ ↓ are remembered in choices.txt, one slide per line.
        string ChoicesPath => Path.Combine(_folder, "choices.txt");

        void ReadChoices()
        {
            if (Testing || !File.Exists(ChoicesPath)) return;
            foreach (var line in File.ReadAllLines(ChoicesPath).Select(l => l.Trim()))
                foreach (var s in _steps.Where(s => !s.Live && s.styles.Contains(line)))
                    _styleOf[s.styles[0]] = Array.IndexOf(s.styles, line);
        }

        void SaveChoices()
        {
            if (Testing) return;
            try { File.WriteAllLines(ChoicesPath, _steps.Where(s => !s.Live && _styleOf.ContainsKey(s.styles[0])).Select(s => s.styles[_styleOf[s.styles[0]]])); }
            catch (Exception e) { Debug.LogWarning($"[Show] choices not saved: {e.Message}"); }
        }

        static bool Testing => Array.IndexOf(Environment.GetCommandLineArgs(), "-presentshots") >= 0;

        // ---------- keys ----------

        void Update()
        {
            if (!_presenting)
            {
                if (Input.GetKeyDown(KeyCode.F5) || (Input.GetKeyDown(KeyCode.Tab) && !DistrictUI.Typing)) Resume();
                AnimateScreen();
                return;
            }
            _stepTime += Time.deltaTime;
            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Escape)) { HandOver(); return; }
            if (Input.GetKeyDown(KeyCode.B) || Input.GetKeyDown(KeyCode.Period)) _black = !_black;
            for (int d = 0; d <= 9; d++)
                if (Input.GetKeyDown(KeyCode.Alpha0 + d) || Input.GetKeyDown(KeyCode.Keypad0 + d)) { _typed += d; Say($"Go to step {_typed}   ·   Enter"); }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                if (_typed.Length == 0) Next();
                else if (int.TryParse(_typed, out int n) && n >= 1 && n <= _steps.Length) Go(n - 1);
                else Say($"Steps go from 1 to {_steps.Length}");
                _typed = "";
            }
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.PageDown)) Next();
            else if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.PageUp)) Back();
            else if (Input.GetKeyDown(KeyCode.DownArrow)) SwitchStyle(1);
            else if (Input.GetKeyDown(KeyCode.UpArrow)) SwitchStyle(-1);
            else if (Input.GetKeyDown(KeyCode.Home)) Go(0);
            else if (Input.GetKeyDown(KeyCode.End)) Go(_steps.Length - 1);

            if (_ready && Stage() == Now.stage)
            {
                if (!_applied) { _applied = true; _stepTime = 0f; Apply(); }
                else if (Now.Live) Tick(_stepTime);
            }
            AnimateScreen();
        }

        // The app as it always is, with its panels, for a live demo or a question.
        void HandOver()
        {
            LeaveScene();
            _presenting = false;
            _handedOver = Time.frameCount;
            var globe = FindFirstObjectByType<GlobeCamera>();
            if (globe != null) globe.AutoRotateDegPerSec = 0f;
            _black = false;
            _typed = "";
            Cursor.visible = true;
            InterventionBrush.Suspended = false;
            FindFirstObjectByType<PanelFolds>()?.SetHudHidden(false);
            HideSlide();
        }

        void Resume()
        {
            _presenting = true;
            Go(_index);
        }

        // ---------- the place behind the step ----------

        // "globe", the open city's key, or null while something is loading.
        static string Stage()
        {
            if (FindFirstObjectByType<IntroController>() is IntroController intro && intro != null) return intro.ReadyForInput ? "globe" : null;
            var d = FindFirstObjectByType<DistrictView>();
            return d != null && d.Model != null && d.Data != null ? CityCatalog.Selected.Key : null;
        }

        // Brings the place the current step asks for, one move at a time, however fast the steps change.
        IEnumerator StageLoop()
        {
            while (true)
            {
                if (!_presenting) { yield return null; continue; }
                string want = Now.stage, have = Stage();
                if (have == want && have != null)
                {
                    if (!_ready)
                    {
                        yield return null;   // the district's own start-up runs first
                        yield return null;
                        Settle(want);
                        _ready = true;
                    }
                    if (Now.scene == "flyin") Go(_index + 1);   // already there: nothing to fly to
                    yield return null;
                    continue;
                }
                _ready = false;
                bool fly = Now.scene == "flyin";
                var intro = FindFirstObjectByType<IntroController>();
                if (intro == null && FindFirstObjectByType<DistrictView>() != null)
                {
                    SceneManager.LoadScene(0);
                    yield return null;
                }
                // The globe: at once, unless the launch itself is the show.
                float waited = 0f;
                while (((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) && waited < 30f)
                {
                    if (intro != null) intro.SkipIntro();
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                if (Now.stage == "globe" || intro == null) continue;
                int city = Array.FindIndex(CityCatalog.All, c => c.Key == Now.stage && c.Live);
                if (city < 0) { Debug.LogError($"[Show] no city {Now.stage}"); yield return new WaitForSeconds(1f); continue; }
                string key = Now.stage;
                _flying = fly;
                intro.ChooseCity(city);
                if (!fly) intro.SkipIntro();
                waited = 0f;
                while (Stage() != key && waited < 60f)
                {
                    // Someone moved on during the flight: finish it quickly.
                    if (_flying && Now.scene != "flyin") { _flying = false; intro?.SkipIntro(); }
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                _veil = 1f;
                _flying = false;
                if (Now.scene == "flyin") Go(_index + 1);   // landed: straight into the first live view
            }
        }

        // ---------- pictures ----------

        readonly Dictionary<string, Texture2D> _pictures = new Dictionary<string, Texture2D>();
        readonly List<string> _order = new List<string>();
        readonly HashSet<string> _loading = new HashSet<string>();

        IEnumerator Load(string name)
        {
            while (_loading.Contains(name)) yield return null;
            if (_pictures.ContainsKey(name)) { _order.Remove(name); _order.Add(name); yield break; }
            _loading.Add(name);
            string path = Path.Combine(_folder, "slides", name + ".png");
            using (var req = UnityWebRequestTexture.GetTexture(new Uri(path).AbsoluteUri, true))
            {
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    var tex = DownloadHandlerTexture.GetContent(req);
                    tex.wrapMode = TextureWrapMode.Clamp;
                    _pictures[name] = tex;
                    _order.Add(name);
                }
                else Debug.LogError($"[Show] slide {name} could not be read: {req.error}");
            }
            _loading.Remove(name);
            // Keep a handful: the ones just shown and the next.
            while (_order.Count > 6)
            {
                var old = _order.FirstOrDefault(k => _front.texture != _pictures[k] && _backPic.texture != _pictures[k]);
                if (old == null) break;
                Destroy(_pictures[old]);
                _pictures.Remove(old);
                _order.Remove(old);
            }
        }

        IEnumerator ShowSlide(string name)
        {
            yield return Load(name);
            // Moved on while it was being read.
            if (!_presenting || Now.Live || Now.styles[_style] != name || !_pictures.TryGetValue(name, out var tex)) yield break;
            if (_front.texture == tex && _frontAlpha > 0f) { _slideUp = true; yield break; }
            _backPic.texture = _front.texture;
            _backAlpha = _front.texture != null ? _frontAlpha : 0f;
            _front.texture = tex;
            _frontAlpha = 0f;
            _slideUp = true;
        }

        void HideSlide() => _slideUp = false;

        // ---------- check run ----------

        IEnumerator ShotTour(string folder)
        {
            Directory.CreateDirectory(folder);
            int errors = 0, failed = 0;
            void OnLog(string msg, string trace, LogType type) { if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors++; }
            Application.logMessageReceived += OnLog;
            void Check(string what, bool ok, string detail = "")
            {
                if (!ok) failed++;
                Debug.Log($"[Show] {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " — " + detail : "")}");
            }
            IEnumerator Arrive(float most = 60f)
            {
                for (float t = 0f; t < most && !(_ready && _applied); t += Time.unscaledDeltaTime) yield return null;
            }

            for (int i = 0; i < _steps.Length; i++)
            {
                if (_index != i) Go(i);
                if (Now.scene == "flyin")
                {
                    yield return new WaitForSeconds(1.2f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"{i + 1:00}_flyin_loading.png"));
                    yield return new WaitForSeconds(4.8f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"{i + 1:00}_flyin_descent.png"));
                    for (float t = 0f; t < 60f && _index == i; t += Time.unscaledDeltaTime) yield return null;
                    Check("the flight lands in the first live view", _index == i + 1, $"step {_index + 1}");
                    continue;
                }
                float began = Time.unscaledTime;
                yield return Arrive();
                float loaded = Time.unscaledTime - began, slowest = 0f;
                int frames = 0;
                began = Time.unscaledTime;
                while (Time.unscaledTime - began < (Now.Live ? SettleSeconds(Now.scene) : 2f))
                {
                    yield return null;
                    frames++;
                    slowest = Mathf.Max(slowest, Time.unscaledDeltaTime);
                }
                bool ok = _ready && _applied && Stage() == Now.stage && (Now.Live ? _title.text.Length > 0 && !_slideUp : _slideUp && _frontAlpha > 0.99f);
                Check($"step {i + 1} {(Now.Live ? Now.scene : Now.styles[_style])}", ok,
                      $"{Now.stage}, ready in {loaded:0.0} s, {frames / (Time.unscaledTime - began):0} fps, slowest frame {slowest * 1000f:0} ms" +
                      (Now.Live ? $", \"{_title.text}\" {_big.text} {_bigLabel.text}" : ""));
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"{i + 1:00}_{(Now.Live ? Now.scene : Now.styles[_style])}.png"));
                yield return null;
                yield return null;
            }

            // Back from the last place to the district, styles, and handing the app over.
            int heat = Array.FindIndex(_steps, s => s.scene == "heat");
            if (heat >= 0)
            {
                Go(heat);
                yield return Arrive();
                yield return new WaitForSeconds(2f);
                var d = FindFirstObjectByType<DistrictView>();
                Check("jumping back from the end reopens the district", d != null && Stage() == Now.stage && d.Mode == ViewMode.Heat && !d.Model.HasPlan);
                var folds = FindFirstObjectByType<PanelFolds>();
                Check("the panels are hidden and the app's keys stand down", folds.HudHidden && DistrictUI.Typing);
                HandOver();
                yield return new WaitForSeconds(0.5f);
                Check("Tab hands the app over with its panels", !Presenting && !folds.HudHidden && !DistrictUI.Typing && !InterventionBrush.Suspended);
                d.Model.ApplyTargetedPlan();
                d.SetMode(ViewMode.Growth);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "99_handover.png"));
                yield return new WaitForSeconds(0.5f);
                Resume();
                yield return Arrive();
                Check("coming back restores the same step", _index == heat && d.Mode == ViewMode.Heat && !d.Model.HasPlan && folds.HudHidden);
            }
            int many = Array.FindIndex(_steps, s => !s.Live && s.styles.Length > 2);
            if (many >= 0)
            {
                Go(many);
                yield return Arrive();
                yield return new WaitForSeconds(1f);
                int before = _style;
                SwitchStyle(1);
                yield return new WaitForSeconds(1.2f);
                Check("↓ shows another style of the slide", _style != before && _pictures.TryGetValue(Now.styles[_style], out var t) && _front.texture == t);
            }
            // Fast clicking: the last step asked for is the one shown.
            for (int k = 0; k < 12; k++) { Go(k * 2 % _steps.Length); yield return new WaitForSeconds(0.1f); }
            Go(0);
            yield return Arrive();
            yield return new WaitForSeconds(1.5f);
            Check("fast clicking ends on the step asked for", _index == 0 && _ready && _slideUp && _frontAlpha > 0.99f && Stage() == Now.stage);
            Check("no errors in the log", errors == 0, $"{errors}");
            Debug.Log($"[Show] {(failed == 0 ? "ALL PASSED" : failed + " FAILED")}");
            Application.Quit(failed == 0 ? 0 : 1);
        }
    }
}
