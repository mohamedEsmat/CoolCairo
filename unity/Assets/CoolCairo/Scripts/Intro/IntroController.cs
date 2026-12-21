using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CoolCairo
{
    // App entry: MENA globe -> choose a live city -> that city's loading screen (satellite archive
    // sync and which data the city has) -> fly-in -> 3D district.
    // IMGUI, styled like the district HUD: dark glass panels, thin cyan outlines with corner
    // brackets, monospaced titles and section labels.
    public partial class IntroController : MonoBehaviour
    {
        enum Phase { Globe, CityLoading, FlyIn }

        [SerializeField] TextAsset districtJson;
        [SerializeField] GlobeCamera globeCamera;
        [SerializeField] SatelliteOrbits satellites;
        [SerializeField] Material satelliteMaterial;
        [SerializeField] Material markerMaterial;
        [SerializeField] Material flyInMaterial;     // CoolCairo/FadeTexture
        [SerializeField] string districtScene = "Main";
        [SerializeField] Font monoFont;               // DejaVu Sans Mono, as in the district HUD

        // "Coming soon" cities stay greyed out, but with a dark outline and a label backdrop so
        // they stay readable over the bright desert.
        static readonly Color LiveColor = new Color(1f, 0.45f, 0.1f);
        static readonly Color SoonColor = new Color(0.78f, 0.80f, 0.84f);
        static readonly Color OutlineColor = new Color(0.05f, 0.06f, 0.09f);
        const float LiveSize = 0.022f, SoonSize = 0.016f, OutlineScale = 1.6f;

        // Live cities have an analysed district; the rest show where the method scales next.
        static CityCatalog.City[] Cities => CityCatalog.All;
        const float MenaLat = 26f, MenaLon = 30f;

        // Survives returning from the district, so each city's archive sync runs once per launch.
        static readonly Dictionary<string, List<SourceSync>> s_syncs = new Dictionary<string, List<SourceSync>>();
        static bool s_globeSeen;
        const float MaxArchiveWait = 3f;   // seconds the loading screen waits for the live archive
        // Space skips the rest of the loading screen and fly-in (live demos, Q&A).
        bool _skipIntro;
        List<SourceSync> _syncs;
        float _panelAlpha, _curtain;

        // Camera distance (globe radius 1) where the fast approach ends and the slow descent onto
        // the Sentinel-2 close-up begins. FlyInImage is fully faded in by this distance.
        public const float ApproachDistance = 1.12f;
        FlyInImage _flyIn;
        bool _showFlyInCaption;

        Phase _phase;
        DistrictData _cairo, _data;   // _data: the city being loaded (Cairo until one is chosen)
        AsyncOperation _districtLoad;
        float _fadeToBlack;
        readonly List<Transform> _markers = new List<Transform>();
        readonly List<Transform> _outlines = new List<Transform>();
        GUIStyle _rightSmall;
        GUIStyle _title, _subtitle, _body, _small, _bold, _marker, _section, _tile, _exitStyle, _input, _placeholder, _skipHint, _fold, _foldHint;
        Texture2D _pixel;

        void Start()
        {
            _cairo = _data = DistrictData.FromJson(districtJson.text);
            _districtLoad = SceneManager.LoadSceneAsync(districtScene);
            _districtLoad.allowSceneActivation = false;
            satellites.Create(_cairo.sources.Select(s => s.satellite).ToList(), satelliteMaterial);
            CreateMarkers();
            _pin = MarkerSphere("Search pin", CityCatalog.All[0], DotCentre, PinSize, PinColor);
            Destroy(_pin.GetComponent<Collider>());
            _pin.SetActive(false);
            globeCamera.InputBlocked = () => _phase == Phase.Globe && MouseOverUi();
            ListFolded = PanelFolds.Remembered(ListFold);
            SearchFolded = PanelFolds.Remembered(SearchFold);
            // The app opens on the globe: fade in from black on launch, at once when coming back.
            // First it asks what to do; back from Plan Review it asks again (one district has it).
            Choosing = !s_globeSeen || AppModes.Current == AppMode.Review;
            EnterGlobe(immediate: s_globeSeen);
            s_globeSeen = true;
            _started = true;
        }

        void EnterGlobe(bool immediate)
        {
            _phase = Phase.Globe;
            _curtain = immediate ? 0f : 1f;
            globeCamera.AutoRotateDegPerSec = 0f;
            StartCoroutine(RevealGlobe());
        }

        IEnumerator RevealGlobe()
        {
            satellites.SetVisible(true);
            while (_curtain > 0f)
            {
                _curtain = Mathf.Max(0f, _curtain - Time.deltaTime / 0.8f);
                yield return null;
            }
            yield return globeCamera.FlyTo(MenaLat, MenaLon, 2.1f, 2.2f);
            globeCamera.UserControl = true;
        }

        // A live city was chosen: turn the globe to it while its loading screen checks the
        // satellite archive and lists the data this city has, then fly in.
        IEnumerator CityLoading(CityCatalog.City city)
        {
            string json = CityCatalog.Json(city, districtJson);
            if (json == null)
            {
                _toast = L.F($"{city.NameShown}: district data missing from this build.");
                _toastUntil = Time.time + 3.5f;
                yield break;
            }
            _phase = Phase.CityLoading;
            globeCamera.UserControl = false;
            LoadingDone = false;
            _data = DistrictData.FromJson(json);
            CityCatalog.Select(city, json);

            if (_flyIn != null) Destroy(_flyIn.gameObject);
            _flyIn = new GameObject("FlyInImage", typeof(MeshFilter), typeof(MeshRenderer)).AddComponent<FlyInImage>();
            _flyIn.Init(_data.flyIn, flyInMaterial, globeCamera, city.Key);
            StartCoroutine(_flyIn.Download());
            StartCoroutine(globeCamera.FlyTo(city.Lat, city.Lon, 1.7f, 1.6f));

            _skipIntro = false;
            for (float t = 0f; t < 1f && !_skipIntro; t += Time.deltaTime / 0.3f) { _panelAlpha = t; yield return null; }
            _panelAlpha = 1f;

            if (!s_syncs.TryGetValue(city.Key, out _syncs))
            {
                _syncs = _data.sources.Select(s => new SourceSync { Source = s }).ToList();
                s_syncs[city.Key] = _syncs;
                // Start each satellite's check a moment apart so progress reads one line at a time.
                foreach (var sync in _syncs)
                {
                    StartCoroutine(ArchiveSync.Run(sync, _data.previewBbox, city.Key));
                    if (!_skipIntro) yield return new WaitForSeconds(0.15f);
                }
                // The live archive check is a bonus, not a gate: on a slow connection, go on after
                // a few seconds with the prepared data (the analysis itself is precomputed).
                for (float t = 0f; t < MaxArchiveWait && !_skipIntro && _syncs.Any(s => s.State < SyncState.Complete); t += Time.deltaTime)
                    yield return null;
                foreach (var s in _syncs.Where(s => s.State < SyncState.Complete)) s.State = SyncState.Offline;
            }
            while (_districtLoad.progress < 0.9f) yield return null;

            LoadingDone = true;
            // Let the completed list be read.
            for (float t = 0f; t < 0.7f && !_skipIntro; t += Time.deltaTime) yield return null;
            for (float t = 1f; t > 0f; t -= Time.deltaTime / (_skipIntro ? 0.15f : 0.3f)) { _panelAlpha = t; yield return null; }
            _panelAlpha = 0f;
            while (globeCamera.Busy) yield return null;
            yield return FlyIntoCity(city);
        }

        IEnumerator FlyIntoCity(CityCatalog.City city)
        {
            _phase = Phase.FlyIn;
            FlyInStage = 0;
            globeCamera.UserControl = false;
            satellites.SetVisible(false);
            // Stage 1: fast approach over the Blue Marble to just above the city.
            if (!_skipIntro) yield return globeCamera.FlyTo(city.Lat, city.Lon, ApproachDistance, 1.6f);
            FlyInStage = 1;
            // Stage 2: slow descent; the Sentinel-2 close-up is fully visible from the start of it.
            // Markers are ~140 km wide at globe scale, so they would cover the close-up: hide them.
            foreach (var t in _markers.Concat(_outlines)) t.gameObject.SetActive(false);
            _pin.SetActive(false);
            _showFlyInCaption = _flyIn != null && _flyIn.Ready;
            // Stop at 1.02 (ground well beyond the near clip plane; closer, the globe vanished) and
            // narrow the field of view like a zoom lens until the ~23 km Sentinel-2 close-up fills
            // the whole width (at 11 degrees the soft 500 m Blue Marble still showed at the sides).
            if (!_skipIntro)
            {
                StartCoroutine(ZoomLens(Camera.main, 60f, 5f, 2.6f));
                yield return globeCamera.FlyTo(city.Lat, city.Lon, 1.02f, 2.6f);
            }
            FlyInStage = 2;
            if (!_skipIntro) yield return new WaitForSeconds(0.25f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / (_skipIntro ? 0.25f : 0.5f))
            {
                _fadeToBlack = t;
                yield return null;
            }
            _fadeToBlack = 1f;
            _districtLoad.allowSceneActivation = true;
        }

        static IEnumerator ZoomLens(Camera cam, float fromFov, float toFov, float seconds)
        {
            for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
            {
                cam.fieldOfView = Mathf.Lerp(fromFov, toFov, Mathf.SmoothStep(0f, 1f, t));
                yield return null;
            }
            cam.fieldOfView = toFov;
        }

        // A place analysed from the app joined the list: markers again for every city.
        public void RebuildMarkers()
        {
            foreach (var t in _markers) Destroy(t.gameObject);
            foreach (var t in _outlines) Destroy(t.gameObject);
            _markers.Clear();
            _outlines.Clear();
            CreateMarkers();
        }

        void CreateMarkers()
        {
            foreach (var city in Cities)
            {
                float size = city.Live ? LiveSize : SoonSize;
                // Dark outline: a larger sphere sunk below the coloured dot, so only a ring shows
                // around it. Its top must stay under the dot's top or it would swallow the dot.
                float outlineRadius = OutlineCentre(size);
                var outline = MarkerSphere($"{city.Name} outline", city, outlineRadius, size * OutlineScale, OutlineColor);
                Destroy(outline.GetComponent<Collider>()); // Clicks go to the dot itself.
                _outlines.Add(outline.transform);
                _markers.Add(MarkerSphere(city.Name, city, DotCentre, size, city.Live ? LiveColor : SoonColor).transform);
                if (city.Hidden) { _outlines[^1].gameObject.SetActive(false); _markers[^1].gameObject.SetActive(false); }
            }
        }

        const float DotCentre = 1.003f;

        // Distance from the globe centre for the outline sphere: its top sits just below the
        // dot's top (dot top = DotCentre + size/2, outline top = centre + OutlineScale*size/2).
        static float OutlineCentre(float size) => DotCentre + size / 2f - OutlineScale * size / 2f - 0.0006f;

        GameObject MarkerSphere(string name, CityCatalog.City city, float radius, float size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(transform, false);
            go.transform.position = Globe.LatLonToPosition(city.Lat, city.Lon, radius);
            go.transform.localScale = Vector3.one * size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = markerMaterial;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", color);
            r.SetPropertyBlock(block);
            return go;
        }

        void Update()
        {
            // Pulse the live markers (and their outlines), each a little out of step.
            for (int i = 0; i < Cities.Length; i++)
            {
                if (!Cities[i].Live) continue;
                float live = LiveSize * (1f + 0.25f * Mathf.Sin(Time.time * 4f + i * 0.9f));
                _markers[i].localScale = Vector3.one * live;
                _outlines[i].localScale = Vector3.one * live * OutlineScale;
                // Keep the outline sunk as it grows, or its top would cover the dot at peak pulse.
                _outlines[i].position = _markers[i].position.normalized * OutlineCentre(live);
            }

            if (_phase == Phase.Globe && !globeCamera.Busy && Input.GetMouseButtonUp(0) && !_dragged && !MouseOverUi())
            {
                var ray = Camera.main.ScreenPointToRay(Input.mousePosition);
                if (Physics.Raycast(ray, out var hit, 10f))
                {
                    int i = _markers.IndexOf(hit.transform);
                    if (i >= 0) OnCityChosen(i);
                }
            }
            TrackDrag();
            PollAnalyses();
            if (Input.GetKeyDown(KeyCode.Space) && GUIUtility.keyboardControl == 0) SkipIntro();
            // H, unless it is being typed into the search field.
            if (AskingExit && Input.GetKeyDown(KeyCode.Escape)) AskExit(false);
            if (AskingLanguage && Input.GetKeyDown(KeyCode.Escape)) AskLanguage(false);
            if (!Modal && Input.GetKeyDown(KeyCode.H) && GUIUtility.keyboardControl == 0 && _phase == Phase.Globe) SetHudHidden(!HudHidden);
        }

        public void SkipIntro()
        {
            if (_phase == Phase.Globe)
            {
                _curtain = 0f;   // launch reveal: fade and MENA flight
                if (!globeCamera.UserControl) globeCamera.SkipFlight();
                return;
            }
            _skipIntro = true;
            globeCamera.SkipFlight();
            // Sync coroutines stop with this scene: settle the rows still running now.
            foreach (var s in _syncs ?? new List<SourceSync>())
                if (s.State < SyncState.Complete) s.State = SyncState.Offline;
        }

        // A click selects a marker only if the mouse did not move much (otherwise it was a drag).
        bool _dragged;
        Vector3 _downPos;
        void TrackDrag()
        {
            if (Input.GetMouseButtonDown(0)) { _downPos = Input.mousePosition; _dragged = false; }
            if (Input.GetMouseButton(0) && (Input.mousePosition - _downPos).sqrMagnitude > 36f) _dragged = true;
        }

        string _toast;
        float _toastUntil;
        // Globe is shown and accepting clicks (used by AutoTest too).
        // The chosen city's archive rows are done and the list holds still before the fade.
        public bool LoadingDone { get; private set; }
        // Fly-in progress for AutoTest: 1 = fast approach done (~760 km up), 2 = descent done, before the fade.
        public int FlyInStage { get; private set; }
        public bool ReadyForInput => _started && _phase == Phase.Globe && _curtain <= 0f && !globeCamera.Busy && globeCamera.UserControl;
        bool _started;   // Start has run (the phase defaults to Globe before it)

        // Index into CityCatalog.All (0 = Cairo).
        public void ChooseCity(int index)
        {
            ChooseMode(AppMode.Explore);
            OnCityChosen(index);
        }

        void OnCityChosen(int index)
        {
            if (_phase != Phase.Globe) return;
            var city = Cities[index];
            if (city.Live) StartCoroutine(CityLoading(city));
            else { _toast = L.F($"{city.NameShown}: coming soon — the pipeline runs on any city with Landsat and Sentinel-2 coverage."); _toastUntil = Time.time + 3.5f; }
        }

        // ---------- Globe search (app v1.4) ----------

        static readonly Color PinColor = new Color(0.31f, 0.84f, 1f);
        const float PinSize = 0.016f;
        GameObject _pin;
        string _query = "";
        string _searchError;
        bool _searching;
        float _nextOnline;
        int _searchToken;

        // The last place found (null after a failed search); read by the self-test.
        public GlobeSearch.Result LastSearch { get; private set; }
        public bool Searching => _searching;
        public string SearchError => _searchError;

        // A city name or "lat, lon": show the place and say whether we have a district there.
        public void Search(string q)
        {
            _query = q ?? "";
            _searchError = null;
            var r = GlobeSearch.Offline(_query);
            if (r != null) { ShowResult(r); return; }
            if (string.IsNullOrWhiteSpace(_query) || _searching) return;
            // Nominatim asks for at most one request per second.
            if (Time.time < _nextOnline) { _searchError = L.T("One search per second, please."); return; }
            _searching = true;
            _nextOnline = Time.time + 1.1f;
            StartCoroutine(GlobeSearch.Online(_query,
                res => { _searching = false; ShowResult(res); },
                msg => { _searching = false; _searchError = msg; LastSearch = null; _pin.SetActive(false); }));
        }

        void ShowResult(GlobeSearch.Result r)
        {
            LastSearch = r;
            _job = r.Analysed ? null : CityAnalysis.Find(r);   // an analysis already under way here
            // Our own cities have a marker already; anything else gets a cyan pin.
            _pin.SetActive(r.City == null);
            _pin.transform.position = Globe.LatLonToPosition(r.Lat, r.Lon, DotCentre);
            StartCoroutine(SearchFly(r, ++_searchToken));
        }

        // Turn the globe to the place once any flight under way ends; the newest search wins.
        IEnumerator SearchFly(GlobeSearch.Result r, int token)
        {
            // Also wait out the opening flight to the MENA view (user control comes after it).
            while ((globeCamera.Busy || !globeCamera.UserControl) && _phase == Phase.Globe) yield return null;
            if (token != _searchToken || _phase != Phase.Globe) yield break;
            yield return globeCamera.FlyTo(r.Lat, r.Lon, r.City != null ? 1.7f : 1.5f, 1.3f);
        }

        static Rect HeadRect => new Rect(16, 16, 620, 92);
        Rect SearchRect => new Rect(16, 116, 620, SearchFolded ? FoldedHeight : 84);
        Rect CardRect => new Rect(16, 208, 620, CardHeight);
        Rect ListRect => new Rect(Screen.width - 456, 16, 440, ListFolded ? FoldedHeight : 50 + Cities.Length * 28);
        bool HasCard => !SearchFolded && (LastSearch != null || _searchError != null || _searching);
        static Rect HintRect => new Rect(16, Screen.height - 52, 1060, 36);

        bool MouseOverUi()
        {
            if (Modal) return true;
            if (HudHidden) return false;
            var m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            return HeadRect.Contains(m) || SearchRect.Contains(m) || ListRect.Contains(m) || (HasCard && CardRect.Contains(m));
        }

        // ---------- Panel folds (as in the district HUD) ----------
        // The city list and the search fold to their titles with [−] / [+]; H hides every panel.
        // Remembered between runs like the district folds (PanelFolds), except in test runs.
        public const string ListFold = "Globe_Cities", SearchFold = "Globe_Search";
        const float FoldedHeight = 44f;
        public bool ListFolded { get; private set; }
        public bool SearchFolded { get; private set; }
        public bool HudHidden { get; private set; }
        float _hiddenAt;

        public void ToggleFold(string id)
        {
            if (id == ListFold) PanelFolds.Save(id, ListFolded = !ListFolded);
            else if (id == SearchFold)
            {
                PanelFolds.Save(id, SearchFolded = !SearchFolded);
                if (SearchFolded) GUIUtility.keyboardControl = 0;   // no typing into a folded field
            }
        }

        public void SetHudHidden(bool hidden)
        {
            HudHidden = hidden;
            _hiddenAt = Time.unscaledTime;
            if (hidden) GUIUtility.keyboardControl = 0;
        }

        // [−] / [+] in a panel's top-right corner.
        void FoldButton(Rect panel, string id, bool folded)
        {
            var b = new Rect(panel.xMax - 16 - 44, panel.y + 11, 44, 22);
            Outline(b, new Color(Cyan.r, Cyan.g, Cyan.b, 0.45f));
            if (ArabicGui.Button(b, folded ? "[+]" : "[−]", _fold)) ToggleFold(id);
        }

        void DrawSearch()
        {
            var r = SearchRect;
            Panel(r);
            ArabicGui.Label(new Rect(r.x + 16, r.y + 12, 400, 22), L.T("02 // SEARCH A CITY OR COORDINATES"), _section);
            FoldButton(r, SearchFold, SearchFolded);
            if (SearchFolded) return;
            var field = new Rect(r.x + 16, r.y + 38, r.width - 32 - 112, 32);
            var button = new Rect(field.xMax + 8, field.y, 104, 32);

            var ev = Event.current;
            if (ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter) &&
                GUI.GetNameOfFocusedControl() == "GlobeSearch")
            {
                Search(_query);
                ev.Use();
            }
            Fill(field, new Color(0.01f, 0.02f, 0.04f, 0.95f));
            Outline(field, new Color(Cyan.r, Cyan.g, Cyan.b, GUI.GetNameOfFocusedControl() == "GlobeSearch" ? 0.8f : 0.35f));
            GUI.SetNextControlName("GlobeSearch");
            _query = GUI.TextField(new Rect(field.x + 4, field.y, field.width - 8, field.height), _query, 80, _input);
            if (_query.Length == 0 && GUI.GetNameOfFocusedControl() != "GlobeSearch")
                ArabicGui.Label(new Rect(field.x + 10, field.y + 7, field.width - 20, 22),
                                L.T("City name or lat, lon   e.g.  Jeddah  ·  21.54, 39.17"), _placeholder);
            Panel(button, brackets: false);
            if (ArabicGui.Button(button, _searching ? "…" : L.T("SEARCH"), _exitStyle)) Search(_query);

            if (!HasCard) return;
            var c = CardRect;
            Panel(c);
            if (_searching)
            {
                ArabicGui.Label(new Rect(c.x + 16, c.y + 14, c.width - 32, 24), L.F($"Looking up \"{_query.Trim()}\" on OpenStreetMap…"), _body);
                return;
            }
            if (_searchError != null)
            {
                ArabicGui.Label(new Rect(c.x + 16, c.y + 14, c.width - 32, 48), $"<color=#FFB547>{_searchError}</color>", _body);
                return;
            }
            var s = LastSearch;
            ArabicGui.Label(new Rect(c.x + 16, c.y + 10, c.width - 32, 24), s.NameShown, _bold);
            string where = GlobeSearch.LatLonShown(s.Lat, s.Lon);
            string from = s.Source == "OpenStreetMap" ? L.T("place from OpenStreetMap Nominatim, © OpenStreetMap contributors")
                        : s.Source == "coordinates" ? L.T("coordinates as typed") : L.T("on the CoolCairo city list");
            ArabicGui.Label(new Rect(c.x + 16, c.y + 34, c.width - 32, 20), $"{where}  ·  {from}", _small);
            string color = s.Analysed ? "#4CD08A" : "#FFB547";
            string status = !s.Analysed && _job?.State == CityAnalysis.Phase.Running
                ? L.F($"Being analysed on this PC now ({_job.Name}). Nearest analysed district: {s.Nearest.PlaceShown} ({s.NearestKm:N0} km).")
                : s.Status;
            ArabicGui.Label(new Rect(c.x + 16, c.y + 56, c.width - 32, 40), $"<color={color}>{status}</color>", _body);
            if (s.Analysed)
            {
                var open = new Rect(c.x + 16, c.yMax - 40, 220, 30);
                Panel(open, brackets: false);
                if (ArabicGui.Button(open, L.T("OPEN 3D DISTRICT  ›"), _exitStyle) && !globeCamera.Busy) OnCityChosen(s.CityIndex);
            }
            else DrawAnalysis(c, s);
        }

        // ---------- ANALYZE a place without a district (CityAnalysis) ----------

        CityAnalysis _job;
        float _nextPoll;
        public CityAnalysis Job => _job;   // self-test and demo shots

        public void Analyze()
        {
            if (LastSearch == null || LastSearch.Analysed) return;
            _job = CityAnalysis.For(LastSearch);
            if (_job.State == CityAnalysis.Phase.Idle || _job.State == CityAnalysis.Phase.Checked)
                StartCoroutine(_job.Check());
        }

        // Every running analysis reports through its status.json; a finished one becomes a live city.
        void PollAnalyses()
        {
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 1f;
            bool added = false;
            foreach (var j in CityAnalysis.Jobs)
            {
                if (j.State != CityAnalysis.Phase.Running) continue;
                j.Poll();
                if (j.State == CityAnalysis.Phase.Done) added = true;
            }
            if (!added) return;
            RebuildMarkers();
            if (_job != null && _job.State == CityAnalysis.Phase.Done && LastSearch != null && !LastSearch.Analysed)
                LastSearch.City = _job.Result;
        }

        float CardHeight
        {
            get
            {
                if (_searching || _searchError != null || LastSearch == null || LastSearch.Analysed) return 132f;
                switch (_job?.State ?? CityAnalysis.Phase.Idle)
                {
                    case CityAnalysis.Phase.Checking:
                    case CityAnalysis.Phase.Checked:
                    case CityAnalysis.Phase.Requested: return 288f;
                    case CityAnalysis.Phase.Running: return 196f;
                    case CityAnalysis.Phase.Done: return 204f;
                    case CityAnalysis.Phase.Failed: return 188f;
                    default: return 170f;
                }
            }
        }

        const string Green = "#4CD08A", Amber = "#FFB547";

        bool CardButton(Rect c, float y, string text, float width = 240f)
        {
            var b = new Rect(c.x + 16, c.y + y, width, 30);
            Panel(b, brackets: false);
            return ArabicGui.Button(b, text, _exitStyle) && !globeCamera.Busy;
        }

        // The free Tanager check: date and cloud of the clearest scene, or none (the pipeline then
        // uses Sentinel-2 alone, as everywhere).
        static string Tanager(CityAnalysis job)
        {
            if (job.Tanager == null) return "…";
            if (job.Tanager.Count == 0) return L.T("none here (Sentinel-2 only)");
            var best = job.Tanager[0];
            string when = best.datetime.Length >= 10 ? best.datetime.Substring(0, 10) : best.datetime;
            string colour = best.cloud <= 20 ? Green : Amber;
            return L.F($"<color={colour}>{job.Tanager.Count} · best {when}, {best.cloud:0}% cloud</color>");
        }

        void DrawAnalysis(Rect c, GlobeSearch.Result s)
        {
            var job = _job;
            var state = job?.State ?? CityAnalysis.Phase.Idle;
            float w = c.width - 32;
            Rect Line(float y, float h = 20) => new Rect(c.x + 16, c.y + y, w, h);
            switch (state)
            {
                case CityAnalysis.Phase.Idle:
                    ArabicGui.Label(Line(98), job?.CheckError != null ? $"<color={Amber}>{job.CheckError}</color>"
                        : CityAnalysis.CanRun ? L.T("ANALYZE checks the satellite archive here, then runs the pipeline on this PC.")
                        : L.T("ANALYZE checks the satellite archive here (this build has no pipeline to run it)."), _small);
                    if (CardButton(c, 126, L.T("ANALYZE THIS PLACE  ›"))) Analyze();
                    break;

                case CityAnalysis.Phase.Checking:
                case CityAnalysis.Phase.Checked:
                case CityAnalysis.Phase.Requested:
                    Row(Line(96), L.T("Landsat 8/9 · clear summer scenes, 2023–25"), Count(job.Landsat, CityAnalysis.MinScenes, L.T("archive did not answer")));
                    Row(Line(118), L.T("Sentinel-2 · clear summer scenes, 2023–25"), Count(job.Sentinel2, CityAnalysis.MinScenes, L.T("archive did not answer")));
                    Row(Line(140), L.T("OpenStreetMap buildings in the 2.2 km district"), Count(job.Buildings, CityAnalysis.MinBuildings, L.T("not counted (OSM servers busy)")));
                    Row(Line(162), job.Iso3 != null ? L.F($"Residents · WorldPop 2024 ({job.Iso3})") : L.T("Residents · WorldPop 2024"),
                        job.WorldPop == 1 ? $"<color={Green}>✓</color>" : job.WorldPop == 0 ? $"<color={Amber}>{L.T("GHS-POP 2025 instead")}</color>"
                        : job.WorldPop == -2 ? L.T("not checked") : "…");
                    Row(Line(184), L.T("Tanager hyperspectral · Planet free scenes"), Tanager(job));
                    if (state == CityAnalysis.Phase.Checking) break;
                    if (state == CityAnalysis.Phase.Requested)
                    {
                        ArabicGui.Label(Line(210, 36), L.F($"<color={Green}>Request saved.</color> Run it on a PC with the CoolCairo pipeline: the command is in {job.Dir}\\request.json"), _small);
                        if (CardButton(c, 248, L.T("OPEN FOLDER  ›"), 180)) Application.OpenURL("file:///" + job.Dir.Replace('\\', '/'));
                        break;
                    }
                    if (!job.Ready)
                    {
                        ArabicGui.Label(Line(210, 36), $"<color={Amber}>{job.CheckError ?? L.T("Too few clear summer scenes or mapped buildings here for a reliable district.")}</color>", _small);
                        if (job.CheckError != null && CardButton(c, 248, L.T("CHECK AGAIN  ›"), 180)) StartCoroutine(job.Check());
                        break;
                    }
                    ArabicGui.Label(Line(210, 36), CityAnalysis.CanRun
                        ? L.F($"<color={Green}>Ready.</color> The pipeline runs here in the background, about 20–30 min the first time (it downloads the scenes). You can keep using the app.")
                        : L.F($"<color={Green}>Ready.</color> This build has no pipeline: SAVE REQUEST writes the place and the command to run on a PC with the CoolCairo repository."), _small);
                    if (CardButton(c, 248, CityAnalysis.CanRun ? L.T("RUN ANALYSIS  ›") : L.T("SAVE REQUEST  ›"))) job.Start();
                    break;

                case CityAnalysis.Phase.Running:
                    // The stage is one of the pipeline's fixed stage names (analyze_city.py STAGES).
                    ArabicGui.Label(Line(96), L.F($"<color=#E6F1FF>STEP {Mathf.Min(job.Step + 1, job.Steps)} / {job.Steps}</color>  ·  {L.T(job.Stage)}"), _small);
                    var bar = Line(122, 8);
                    Fill(bar, new Color(0.11f, 0.17f, 0.25f));
                    float frac = Mathf.Clamp01((job.Step + 0.5f) / job.Steps);
                    Fill(new Rect(bar.x, bar.y, bar.width * frac, bar.height), new Color(1f, 0.54f, 0.24f));
                    ArabicGui.Label(Line(136), Trim(job.Detail, 96), _small);   // the pipeline's own output line
                    ArabicGui.Label(Line(160, 30), L.F($"{job.ElapsedSeconds / 60} min so far  ·  runs in the background: keep exploring, or even close the app; it is picked up again here."), _small);
                    break;

                case CityAnalysis.Phase.Done:
                    ArabicGui.Label(Line(98), L.F($"<color={Green}>✓ Analysed</color> in {Mathf.Max(1, job.ElapsedSeconds / 60)} min. The district is on the city list now."), _small);
                    ArabicGui.Label(Line(120, 36), job.ModelLine, _small);
                    if (CardButton(c, 160, L.T("OPEN 3D DISTRICT  ›")) && job.Result != null)
                        OnCityChosen(System.Array.IndexOf(CityCatalog.All, job.Result));
                    break;

                case CityAnalysis.Phase.Failed:
                    ArabicGui.Label(Line(96, 52), L.F($"<color={Amber}>The analysis stopped.</color> {Trim(job.Detail, 220)}"), _small);
                    if (CardButton(c, 146, L.T("RUN AGAIN  ›"), 180)) job.Start();
                    break;
            }
        }

        void Row(Rect r, string label, string value)
        {
            ArabicGui.Label(r, label, _small);
            if (!L.Arabic) { GUI.Label(new Rect(r.x, r.y, r.width, r.height), value, _rightSmall); return; }
            // Right to left the label sits on the right, so the value goes to the left end.
            var st = ArabicGui.Styled(_rightSmall);
            var shown = new GUIContent(ArabicGui.Text(value, _rightSmall, r.width));
            GUI.Label(new Rect(r.x, r.y, Mathf.Min(r.width, st.CalcSize(shown).x), r.height), shown, st);
        }

        static string Count(int n, int min, string failed) =>
            n == -1 ? "…" : n == -2 ? failed
            : n >= min ? $"<color={Green}>{n:N0}  ✓</color>" : L.F($"<color={Amber}>{n:N0}  (need {min})</color>");

        static string Trim(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max - 1) + "…";

        // ---------- UI ----------

        void OnGUI()
        {
            EnsureStyles();
            if (_curtain > 0f) Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.01f, 0.015f, 0.03f, _curtain));
            if (_phase == Phase.CityLoading || _panelAlpha > 0f) DrawLoading(_panelAlpha);
            if (_phase == Phase.Globe && _curtain <= 0f)
            {
                GUI.enabled = !AskingExit && !AskingLanguage;   // behind a question the panels stay visible but do not react
                if (Choosing) DrawChooser();
                else if (!HudHidden) DrawGlobeUI();
                else
                {
                    DrawMarkerLabels(new List<Rect>());
                    // Only a reminder stays: bright for a few seconds, then faint.
                    float a = Mathf.Lerp(0.25f, 1f, Mathf.Clamp01(_hiddenAt + 3f - Time.unscaledTime));
                    var prev = GUI.color;
                    GUI.color = new Color(1, 1, 1, a);
                    ArabicGui.Label(new Rect(Screen.width / 2f - 200, Screen.height - 42, 400, 24), L.T("H  ·  SHOW PANELS"), _foldHint);
                    GUI.color = prev;
                }
                GUI.enabled = true;
                if (AskingExit) DrawExitQuestion();
                if (AskingLanguage) DrawLanguageQuestion();
            }
            if (_showFlyInCaption && _data.flyIn != null)
                ArabicGui.Label(new Rect(28, Screen.height - 44, 700, 24),
                                L.F($"Sentinel-2  ·  {_data.flyIn.date}  ·  10 m resolution  ·  Contains modified Copernicus Sentinel data [{_data.flyIn.date.Substring(0, 4)}]"), _subtitle);
            bool intro = _phase != Phase.Globe || _curtain > 0f || !globeCamera.UserControl;
            if (intro && _fadeToBlack <= 0f && _started)
                ArabicGui.Label(new Rect(Screen.width - 220, Screen.height - 44, 192, 24), L.T("SPACE  ·  skip"), _skipHint);
            if (_fadeToBlack > 0f) Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, _fadeToBlack));
        }

        void DrawLoading(float alpha)
        {
            var prev = GUI.color;
            GUI.color = new Color(1, 1, 1, alpha);
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.02f, 0.03f, 0.06f, 0.55f));

            // Wide enough that every "dates" line fits on one line.
            const float w = 860f;
            var syncs = _syncs ?? new List<SourceSync>();
            bool hasEnmap = syncs.Any(s => s.Source.satellite == "EnMAP");
            int rows = syncs.Count + (hasEnmap ? 0 : 1) + 4;
            float h = Mathf.Min(Screen.height - 32f, 262f + rows * 62f);
            var panel = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
            Panel(panel);

            GUILayout.BeginArea(new Rect(panel.x + 28, panel.y + 22, w - 56, h - 44));
            float tw = w - 56;
            LayoutLabel($"[ COOLCAIRO <color=#4FD6FF>//</color> {L.T(_data.name).ToUpperInvariant()} ]", _title, tw);
            LayoutLabel(L.F($"Urban heat decision support  ·  {(CityCatalog.CairoSelected ? L.T("East Cairo") : L.T(_data.CityName))}"), _subtitle, tw);
            LayoutLabel(_data.TrustLine, _small, tw);
            GUILayout.Space(14);
            LayoutLabel(L.T("01 // SATELLITE ARCHIVE AND DATA FOR THIS CITY"), _section, tw);
            GUILayout.Space(6);

            foreach (var s in syncs) SourceRow(s);
            if (!hasEnmap) // EnMAP was not processed for this city.
                StaticRow("EnMAP", L.T("HSI"), L.T("Hyperspectral heat drivers  ·  no cloud-free EnMAP scene over this district yet"),
                          L.T("Not available"), Idle);
            BuildingsRow();
            GrowthRow();
            var residents = _data.blocks.population.Where(p => p > 0).Sum();
            StaticRow(_data.ResidentsFromGhsl ? "GHS-POP 2025" : "WorldPop 2024", L.T("POP"),
                      _data.ResidentsFromGhsl
                          ? L.F($"Residents per block (fallback: no WorldPop file for this country)  ·  {residents:N0} residents in the district")
                          : L.F($"Residents per block (census counts mapped onto satellite-detected buildings)  ·  {residents:N0} residents in the district"),
                      L.T("✓ Ready"), Good);
            bool ready = _districtLoad.progress >= 0.9f;
            StaticRow(L.F($"{L.T(_data.name)} district"), "3D",
                L.F($"{_data.BlockCount} blocks · {_data.buildings.count:N0} buildings · model R² {(_data.HasEnmap ? _data.enmap.r2Enmap : _data.model.r2SpatialCv):0.00}"),
                ready ? L.T("✓ Ready") : L.T("Preparing…"), ready ? Good : Busy);

            GUILayout.FlexibleSpace();
            float done = syncs.Count(s => s.State >= SyncState.Complete) + (ready ? 1 : 0);
            var bar = GUILayoutUtility.GetRect(w - 56, 6);
            Fill(bar, new Color(1, 1, 1, 0.12f));
            Fill(new Rect(bar.x, bar.y, bar.width * done / (syncs.Count + 1), bar.height), Good);
            GUILayout.Space(6);
            LayoutLabel(_data.hyperspectral != null && _data.hyperspectral.available == 1
                ? L.F($"Sources: Microsoft Planetary Computer (USGS Landsat Collection 2, ESA Copernicus Sentinel-2) · DLR EOC Geoservice (EnMAP). {_data.hyperspectral.attribution}. Analysis precomputed from these scenes.")
                : L.T("Sources: Microsoft Planetary Computer (USGS Landsat Collection 2, ESA Copernicus Sentinel-2). Analysis precomputed from these scenes."),
                _small, tw);
            GUILayout.EndArea();
            GUI.color = prev;
        }

        static readonly Color Good = new Color(0.35f, 0.85f, 0.5f), Busy = new Color(0.4f, 0.75f, 1f),
                              Warn = new Color(1f, 0.75f, 0.3f), Idle = new Color(0.6f, 0.6f, 0.65f);

        void SourceRow(SourceSync s)
        {
            var src = s.Source;
            string status = s.State switch
            {
                SyncState.Waiting => L.T("Waiting"),
                SyncState.Querying => L.T("Querying archive…"),
                SyncState.Downloading => L.T("Downloading preview…"),
                SyncState.Complete => L.F($"✓ Completed · {s.Found}/{src.sceneIds.Length} scenes"),
                _ => L.T("Offline · using prepared data"),
            };
            var color = s.State switch
            {
                SyncState.Complete => Good,
                SyncState.Offline => Warn,
                SyncState.Waiting => Idle,
                _ => Busy,
            };
            var hs = _data.hyperspectral;
            string detail = src.satellite == "EnMAP" && hs != null && hs.available == 1
                ? L.F($"{L.T(src.use)}  ·  224 bands  ·  {src.firstDate}  ·  explains heat R² {hs.r2Hyperspectral:0.00} vs {hs.r2Multispectral:0.00} multispectral")
                : L.F($"{L.T(src.use)}  ·  {src.sceneIds.Length} scenes  ·  {src.firstDate} → {src.lastDate}");
            // EnMAP has no preview image: a tile with "HSI" (hyperspectral imager) instead.
            Row(s.Preview, src.satellite == "EnMAP" ? L.T("HSI") : L.T("SAT"), src.satellite, detail, status, color);
        }

        // Where the 3D buildings and their heights come from; heights mostly at the default are
        // flagged, since they make the model's height term an estimate.
        void BuildingsRow()
        {
            var hs = _data.heightSources;
            float filled = _data.HasQuality ? _data.dataQuality.footprintsFilled : 0f;
            string detail = filled > 0f
                ? L.F($"{_data.buildings.count:N0} footprints ({1f - filled:P0} OpenStreetMap, {filled:P0} Google / Microsoft via Overture)  ·  heights: ")
                : L.F($"{_data.buildings.count:N0} OpenStreetMap footprints  ·  heights: ");
            if (!_data.HasHeightSources) { detail += L.T("OSM tags and Google Open Buildings 2.5D"); StaticRow(L.T("Buildings"), L.T("BLD"), detail, L.T("✓ Ready"), Good); return; }
            var parts = new List<string>();
            if (hs.openBuildings >= 0.005f) parts.Add(L.F($"{hs.openBuildings:P0} Google Open Buildings 2.5D"));
            if (hs.osmHeight + hs.osmLevels >= 0.005f) parts.Add(L.F($"{hs.osmHeight + hs.osmLevels:P0} OSM tags"));
            if (hs.ghsl >= 0.005f) parts.Add(L.F($"{hs.ghsl:P0} GHSL 100 m"));
            if (hs.@default >= 0.005f) parts.Add(L.F($"{hs.@default:P0} default 5 storeys"));
            detail += string.Join(L.T(", "), parts);
            // Coarse GHSL heights or the default for most buildings: heights are estimates.
            bool estimated = hs.@default + hs.ghsl > 0.5f;
            StaticRow(L.T("Buildings"), L.T("BLD"), detail, estimated ? L.T("Heights estimated") : L.T("✓ Ready"), estimated ? Warn : Good);
            if (_data.HasQuality)
            {
                var q = _data.dataQuality;
                StaticRow(L.T("Data confidence"), L.T("DQ"), L.F($"Per block, from footprints mapped, measured heights and residents  ·  {q.high:P0} high, {q.medium:P0} medium, {q.low:P0} low"),
                          q.low > 0.25f ? L.T("Gaps flagged") : L.T("✓ Checked"),
                          q.low > 0.25f ? Warn : Good);
            }
        }

        void GrowthRow()
        {
            if (_data.HasGrowth)
            {
                var g = _data.growth;
                StaticRow(L.T("Urban growth"), L.T("GRW"), L.F($"Google Open Buildings Temporal {g.firstYear} → {g.lastYear}  ·  {g.newBlocks} new, {g.denserBlocks} denser blocks in the district"),
                          L.T("✓ Ready"), Good);
            }
            else
            {
                // Open Buildings covers the city (heights came from it) but its growth layers are
                // not processed yet; otherwise it has no tiles here at all.
                bool covered = _data.HasHeightSources && _data.heightSources.openBuildings > 0f;
                StaticRow(L.T("Urban growth"), L.T("GRW"), covered
                              ? L.T("Google Open Buildings Temporal covers this city; its 2016–2023 growth layers are not processed yet")
                              : L.T("Needs Google Open Buildings Temporal, which has no tiles for this city"),
                          L.T("Not available"), Idle);
            }
        }

        void StaticRow(string name, string code, string detail, string status, Color color) =>
            Row(null, code, name, detail, status, color);

        // A row: preview thumbnail (or a coded tile when there is none), name and detail, status.
        // Right to left the row is mirrored: status on the left, the thumbnail on the right.
        void Row(Texture2D thumb, string code, string name, string detail, string status, Color statusColor)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(58));
            if (L.Arabic)
            {
                RowStatus(status, statusColor);
                GUILayout.FlexibleSpace();
                RowText(name, detail);
                GUILayout.Space(12);
                RowTile(thumb, code);
            }
            else
            {
                RowTile(thumb, code);
                GUILayout.Space(12);
                RowText(name, detail);
                GUILayout.FlexibleSpace();
                RowStatus(status, statusColor);
            }
            GUILayout.EndHorizontal();
        }

        void RowTile(Texture2D thumb, string code)
        {
            var t = GUILayoutUtility.GetRect(52, 52, GUILayout.Width(52));
            if (thumb != null) GUI.DrawTexture(t, thumb, ScaleMode.ScaleAndCrop);
            else
            {
                Fill(t, new Color(Cyan.r, Cyan.g, Cyan.b, 0.10f));
                Outline(t, new Color(Cyan.r, Cyan.g, Cyan.b, 0.45f));
                ArabicGui.Label(t, code, _tile);
            }
        }

        // Loading panel 860 wide, less margins (56), tile (52), gap (12), status (220) and a little air.
        const float RowTextWidth = 860f - 56f - 52f - 12f - 220f - 8f;

        void RowText(string name, string detail)
        {
            if (!L.Arabic)
            {
                GUILayout.BeginVertical();
                GUILayout.Label(name, _bold);
                GUILayout.Label(detail, _small);
                GUILayout.EndVertical();
                return;
            }
            GUILayout.BeginVertical(GUILayout.Width(RowTextWidth));
            LayoutLabel(name, _bold, RowTextWidth);
            LayoutLabel(detail, _small, RowTextWidth);
            GUILayout.EndVertical();
        }

        void RowStatus(string status, Color statusColor)
        {
            var prev = GUI.contentColor;
            GUI.contentColor = statusColor;
            LayoutLabel(status, _body, 220, GUILayout.Width(220));
            GUI.contentColor = prev;
        }

        // GUILayout.Label through ArabicGui: in Arabic the text is shaped, ordered and wrapped to
        // `width` here (IMGUI cannot), and drawn with the Arabic copy of the style.
        static void LayoutLabel(string text, GUIStyle style, float width, params GUILayoutOption[] options)
        {
            if (!L.Arabic) { GUILayout.Label(text, style, options); return; }
            GUILayout.Label(ArabicGui.Text(text, style, width), ArabicGui.Styled(style), options);
        }

        void DrawGlobeUI()
        {
            var head = HeadRect;
            Panel(head);
            ArabicGui.Label(new Rect(head.x + 22, head.y + 12, 600, 40), L.T("[ COOLCAIRO <color=#4FD6FF>//</color> MENA ]"), _title);
            ArabicGui.Label(new Rect(head.x + 24, head.y + 54, 600, 30), L.T("Urban heat across the Middle East & North Africa"), _subtitle);

            DrawExitButton();   // bottom right; asks first
            DrawModeButton();

            // City list: live districts first, then where the method scales next.
            var list = ListRect;
            Panel(list);
            ArabicGui.Label(new Rect(list.x + 16, list.y + 12, 320, 22), L.T("01 // CITIES"), _section);
            FoldButton(list, ListFold, ListFolded);
            for (int i = 0; i < (ListFolded ? 0 : Cities.Length); i++)
            {
                var row = new Rect(list.x + 12, list.y + 40 + i * 28, list.width - 24, 26);
                var c = Cities[i];
                var prev = GUI.contentColor;
                GUI.contentColor = c.Live ? new Color(1f, 0.6f, 0.3f) : SoonColor;
                var cd = c.Live ? CityCatalog.Data(c, districtJson) : null;
                string tag = cd != null ? $"<color={cd.TrustColor}>{cd.TrustLabel}</color>" : c.Live ? L.T("LIVE") : L.T("coming soon");
                if (ArabicGui.Button(row, $"{(c.Live ? "●" : "○")}  {c.LabelShown}   {tag}", _body) && !globeCamera.Busy)
                    OnCityChosen(i);
                GUI.contentColor = prev;
            }

            var placed = new List<Rect> { HeadRect, SearchRect, ListRect, HintRect };
            if (HasCard) placed.Add(CardRect);
            DrawMarkerLabels(placed);

            DrawSearch();

            var hint = HintRect;
            Panel(hint, brackets: false);
            ArabicGui.Label(new Rect(hint.x + 16, hint.y + 9, hint.width - 24, 22),
                            L.T("<color=#E6F1FF>DRAG</color> rotate  ·  <color=#E6F1FF>SCROLL</color> zoom  ·  <color=#E6F1FF>CLICK A LIVE CITY</color> open its 3D district  ·  <color=#E6F1FF>SEARCH</color> any city or lat, lon  ·  <color=#E6F1FF>H</color> hide panels"),
                            _section);
            if (Time.time < _toastUntil)
                ArabicGui.Label(new Rect(Screen.width / 2f - 320, Screen.height - 90, 640, 40), _toast, _body);
        }

        // `placed`: the panels, so no label is drawn over them (empty while H hides them).
        void DrawMarkerLabels(List<Rect> placed)
        {
            // Labels next to the markers facing the camera. Placed in list order (Cairo first) at
            // the first free spot: right, left, above, below the dot. A label with no free spot
            // is left out (the Gulf cities sit close together); the city list still names it.
            var cam = Camera.main;
            for (int i = 0; i < Cities.Length; i++)
            {
                if (Cities[i].Hidden) continue;
                var p = _markers[i].position;
                if (Vector3.Dot(p.normalized, (cam.transform.position - p).normalized) < 0.1f) continue;
                var sp = cam.WorldToScreenPoint(p);
                // Measured and drawn as shown: in Arabic shaped, with the Arabic copy of the style.
                var style = ArabicGui.Styled(Cities[i].Live ? _bold : _marker);
                var content = new GUIContent(ArabicGui.Text(Cities[i].NameShown, Cities[i].Live ? _bold : _marker, 10000f));
                var size = style.CalcSize(content);
                float x = sp.x, y = Screen.height - sp.y, lw = size.x + 10, lh = size.y + 2;
                var spots = new[]
                {
                    new Rect(x + 12, y - lh / 2f, lw, lh), new Rect(x - 12 - lw, y - lh / 2f, lw, lh),
                    new Rect(x - lw / 2f, y - 12 - lh, lw, lh), new Rect(x - lw / 2f, y + 12, lw, lh),
                };
                int free = System.Array.FindIndex(spots, s => !placed.Any(o => o.Overlaps(Grow(s, 2f))));
                if (free < 0) continue;
                var r = spots[free];
                placed.Add(r);
                // Dark backdrop so labels read over the bright desert; grey text keeps the
                // "coming soon" cities visibly greyed out next to the live one.
                Fill(r, new Color(0.02f, 0.03f, 0.06f, 0.72f));
                GUI.Label(new Rect(r.x + 5, r.y + 1, size.x, size.y), content, style);
            }

        }

        static Rect Grow(Rect r, float by) => new Rect(r.x - by, r.y - by, r.width + 2 * by, r.height + 2 * by);

        static readonly Color Cyan = new Color(0.31f, 0.84f, 1f);

        // HUD panel: dark glass, thin cyan outline, brighter corner brackets.
        void Panel(Rect r, bool brackets = true)
        {
            Fill(r, new Color(0.02f, 0.043f, 0.078f, 0.9f));
            Outline(r, new Color(Cyan.r, Cyan.g, Cyan.b, 0.28f));
            if (!brackets) return;
            var c = new Color(Cyan.r, Cyan.g, Cyan.b, 0.95f);
            const float len = 14f, th = 2f;
            Fill(new Rect(r.xMin, r.yMin, len, th), c); Fill(new Rect(r.xMin, r.yMin, th, len), c);
            Fill(new Rect(r.xMax - len, r.yMin, len, th), c); Fill(new Rect(r.xMax - th, r.yMin, th, len), c);
            Fill(new Rect(r.xMin, r.yMax - th, len, th), c); Fill(new Rect(r.xMin, r.yMax - len, th, len), c);
            Fill(new Rect(r.xMax - len, r.yMax - th, len, th), c); Fill(new Rect(r.xMax - th, r.yMax - len, th, len), c);
        }

        void Outline(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 1), c);
            Fill(new Rect(r.x, r.yMax - 1, r.width, 1), c);
            Fill(new Rect(r.x, r.y, 1, r.height), c);
            Fill(new Rect(r.xMax - 1, r.y, 1, r.height), c);
        }

        void Fill(Rect r, Color c)
        {
            var prev = GUI.color;
            GUI.color = new Color(c.r, c.g, c.b, c.a * prev.a);
            GUI.DrawTexture(r, _pixel);
            GUI.color = prev;
        }

        void EnsureStyles()
        {
            if (_title != null) return;
            _pixel = Texture2D.whiteTexture;
            GUIStyle Make(int size, FontStyle fs, Color c) =>
                new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = fs, normal = { textColor = c }, wordWrap = true, richText = true };
            _title = Make(26, FontStyle.Bold, new Color(0.9f, 0.945f, 1f));
            _title.font = monoFont;
            _subtitle = Make(16, FontStyle.Normal, new Color(0.66f, 0.72f, 0.80f));
            _section = Make(12, FontStyle.Bold, Cyan);
            _section.font = monoFont;
            _tile = Make(13, FontStyle.Bold, Cyan);
            _tile.font = monoFont;
            _tile.alignment = TextAnchor.MiddleCenter;
            _body = Make(14, FontStyle.Normal, Color.white);
            _bold = Make(15, FontStyle.Bold, Color.white);
            _exitStyle = new GUIStyle(_bold) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            _small = Make(12, FontStyle.Normal, new Color(0.65f, 0.7f, 0.8f));
            _rightSmall = new GUIStyle(_small) { alignment = TextAnchor.UpperRight, richText = true };
            _body.hover.textColor = Color.white;
            _marker = Make(13, FontStyle.Normal, new Color(0.80f, 0.82f, 0.86f));
            _marker.wordWrap = false;
            _input = new GUIStyle(GUI.skin.textField)
            {
                font = monoFont, fontSize = 15, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(6, 6, 4, 4),
                normal = { background = null, textColor = Color.white },
                focused = { background = null, textColor = Color.white },
                hover = { background = null, textColor = Color.white },
            };
            _placeholder = Make(14, FontStyle.Italic, new Color(0.5f, 0.56f, 0.65f));
            _placeholder.wordWrap = false;
            _skipHint = Make(13, FontStyle.Bold, new Color(0.66f, 0.72f, 0.80f, 0.85f));
            _skipHint.alignment = TextAnchor.MiddleRight;
            _fold = new GUIStyle(_section) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            _fold.hover.textColor = Color.white;
            _foldHint = new GUIStyle(_section) { alignment = TextAnchor.MiddleCenter, wordWrap = false, fontSize = 13 };
        }
    }
}
