using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Plan Review (first version, in development): draw a future compound on empty land, get a score
    // against finished neighbourhoods of the same city, see its hot spots, try the suggestions and
    // read the new score. Only in districts that have a Resources/PlanReview/<key>.json (New Cairo).
    // Left mouse draws the chosen block type, right mouse erases. Esc or CLOSE goes back; the
    // drawing is kept until the district is left. Or open a real masterplan: MasterplanPanel.cs.
    public partial class PlanReview : MonoBehaviour
    {
        public const string StartName = "PlanReviewStart", PanelName = "PlanReviewPanel", TypePrefix = "PlanReviewType_",
                            FixPrefix = "PlanReviewFix_", ClearName = "PlanReviewClear", ExampleName = "PlanReviewExample",
                            CloseName = "PlanReviewClose", ScoreName = "PlanReviewScore", ReasonName = "PlanReviewReason",
                            NoteName = "PlanReviewNote", TotalName = "PlanReviewTotal",
                            PlanViewName = "PlanReviewViewPlan", HeatViewName = "PlanReviewViewHeat";
        static readonly Color[] TypeColors =
        {
            new Color(0.89f, 0.72f, 0.50f), new Color(0.80f, 0.56f, 0.42f), new Color(0.66f, 0.40f, 0.36f),
            new Color(0.55f, 0.50f, 0.72f), new Color(0.36f, 0.62f, 0.32f), new Color(0.30f, 0.31f, 0.34f),
        };
        static readonly int[] BuildingsPerSide = { 4, 3, 4, 2, 0, 0 };   // drawn as boxes, n x n per block
        static readonly Color TreeColor = new Color(0.22f, 0.50f, 0.24f), CoolRoofColor = new Color(0.86f, 0.97f, 1f);
        static readonly string[] ReasonNames = { L.T("greenery"), L.T("bare sand"), L.T("dark paving"), L.T("buildings") };

        DistrictView _district;
        PlanDashboard _dash;
        PlanReviewModel _model;
        RectTransform _panel, _start;
        TextMeshProUGUI _score, _reason, _note, _total;
        readonly List<Button> _types = new List<Button>();
        readonly Dictionary<PlanFix, (Button button, TextMeshProUGUI label)> _fixes = new Dictionary<PlanFix, (Button, TextMeshProUGUI)>();
        Button _planView, _heatView;
        GameObject _drawing;
        Mesh _mesh;
        int _type;
        bool _heat, _stroke;
        readonly Dictionary<RectTransform, Vector3> _hidden = new Dictionary<RectTransform, Vector3>();
        bool _photo;

        public bool Running { get; private set; }
        public bool Available => _model != null;
        public PlanReviewModel Model => _model;
        public PlanReviewModel.Result Result { get; private set; }
        public bool HeatShown => _heat;
        public int DrawnVertices => _mesh != null ? _mesh.vertexCount : 0;

        public void Init(DistrictView district, PlanDashboard dash)
        {
            _district = district;
            _dash = dash;
            var text = Resources.Load<TextAsset>("PlanReview/" + (CityCatalog.Selected?.Key ?? "cairo"));
            if (text == null) return;
            _model = new PlanReviewModel(JsonUtility.FromJson<PlanReviewData>(text.text), district.Data);
            _drawing = new GameObject("PlanReviewDrawing", typeof(MeshFilter), typeof(MeshRenderer));
            _mesh = new Mesh { name = "PlanReviewDrawing", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            _drawing.GetComponent<MeshFilter>().sharedMesh = _mesh;
            _drawing.GetComponent<MeshRenderer>().sharedMaterial = district.BuildingMaterial;
            _drawing.SetActive(false);
            BuildStart();
            BuildPanel();
            if (AppModes.Current == AppMode.Review) StartCoroutine(BeginSoon());
        }

        // "Review a plan" was chosen when the app opened: start once every panel is built.
        System.Collections.IEnumerator BeginSoon()
        {
            yield return null;
            Begin();
        }

        void OnDestroy()
        {
            if (Running) InterventionBrush.Suspended = false;
            if (_mesh != null) Destroy(_mesh);
            if (_drawing != null) Destroy(_drawing);
        }

        // ---------- panel ----------

        static void TopRight(RectTransform rt, float y, float width)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 1);
            rt.anchoredPosition = new Vector2(-16, y);
            rt.sizeDelta = new Vector2(width, 0);
        }

        void BuildStart()
        {
            _start = _dash.Glass(transform, StartName + "Box");
            TopRight(_start, -16 - 56 - 14 - 112 - 12, 360);   // under the result cards
            PlanDashboard.Column(_start.gameObject, new RectOffset(10, 10, 10, 10), 6, fit: true);
            var b = _dash.MakeButton(_start, StartName, L.T("PLAN REVIEW  <size=74%><alpha=#B8>in development</size>"), 13, out _);
            PlanDashboard.Fixed(b.gameObject, -1, 38);
            b.onClick.AddListener(Begin);
            var t = _dash.Label(_start, "Hint", L.T("Draw a future compound on empty land and score it."), 11, HudStyle.Muted, wrap: true);
            t.alignment = TextAlignmentOptions.Center;
        }

        TextMeshProUGUI Text(string name, float size, Color color)
        {
            var t = _dash.Label(_panel, name, "", size, color, wrap: true, align: TextAlignmentOptions.TopLeft);
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        void BuildPanel()
        {
            _panel = _dash.Glass(transform, PanelName);
            TopRight(_panel, -16 - 56 - 14, 400);
            _panel.GetComponent<Image>().color = new Color(0.035f, 0.06f, 0.09f, 0.97f);
            PlanDashboard.Column(_panel.gameObject, new RectOffset(16, 16, 12, 12), 7, fit: true);

            var head = PlanDashboard.Row(_panel, "PlanReviewHead", 26, 8);
            var title = _dash.Label(head, "Title", L.T("PLAN REVIEW  <size=72%><color=#FFB547>IN DEVELOPMENT</color></size>"), 14, HudStyle.ChromeBright, mono: true, bold: true);
            PlanDashboard.Flex(title.gameObject);
            var close = _dash.MakeButton(head, CloseName, "×", 14, out _);
            PlanDashboard.Fixed(close.gameObject, 32, 26);
            close.onClick.AddListener(Stop);

            _dash.Section(_panel, L.T("1 · OPEN A MASTERPLAN, OR DRAW ONE"));
            var draw = Group("PlanReviewDrawRows");
            _drawRows = draw.gameObject;
            var open = _dash.MakeButton(draw, OpenName, L.T("Open a masterplan (DXF, GeoJSON)"), 11.5f, out _);
            PlanDashboard.Fixed(open.gameObject, -1, 36);
            open.onClick.AddListener(ChooseDrawing);
            _dash.Tab(open, true);
            var keys = _dash.Label(draw, "PlanReviewKeys", "", 11, HudStyle.Muted, wrap: true, align: TextAlignmentOptions.TopLeft);
            keys.overflowMode = TextOverflowModes.Overflow;
            keys.text = L.T("Or pick a block type and left-drag on empty land; right-drag erases. One block is 90 m. M switches to moving the map.");
            for (int k = 0; k < _model.Data.types.Length; k += 2)
            {
                var row = PlanDashboard.Row(draw, "PlanReviewTypes", 28, 6);
                for (int i = k; i < Mathf.Min(k + 2, _model.Data.types.Length); i++)
                {
                    var b = _dash.MakeButton(row, TypePrefix + i, L.T(_model.Data.types[i].name), 10.5f, out _);
                    PlanDashboard.Layout(b.gameObject).preferredWidth = 0;
                    PlanDashboard.Flex(b.gameObject);
                    var swatch = _dash.Img(b.transform, "Swatch", TypeColors[i]).rectTransform;
                    swatch.anchorMin = new Vector2(0, 0);
                    swatch.anchorMax = new Vector2(0, 1);
                    swatch.pivot = new Vector2(0, 0.5f);
                    swatch.sizeDelta = new Vector2(8, 0);
                    swatch.anchoredPosition = Vector2.zero;
                    int type = i;
                    b.onClick.AddListener(() => Pick(type));
                    _types.Add(b);
                }
            }
            var more = PlanDashboard.Row(draw, "PlanReviewMore", 26, 6);
            var example = _dash.MakeButton(more, ExampleName, L.T("Example plan"), 10, out _);
            PlanDashboard.Flex(example.gameObject);
            example.onClick.AddListener(DrawExample);
            var clear = _dash.MakeButton(more, ClearName, L.T("Clear"), 10, out _);
            PlanDashboard.Flex(clear.gameObject);
            clear.onClick.AddListener(() => { _model.Clear(); Refresh(); });
            var file = Group("PlanReviewFileRows");
            _fileRows = file.gameObject;
            BuildFileRows(file);

            _dash.Divider(_panel);
            _dash.Section(_panel, L.T("2 · SCORE"));
            _score = Text(ScoreName, 13, HudStyle.Text);
            _reason = Text(ReasonName, 12, HudStyle.Text);
            var views = PlanDashboard.Row(_panel, "PlanReviewViews", 26, 6);
            _planView = _dash.MakeButton(views, PlanViewName, L.T("Show plan"), 10, out _);
            PlanDashboard.Flex(_planView.gameObject);
            _planView.onClick.AddListener(() => ShowHeat(false));
            _heatView = _dash.MakeButton(views, HeatViewName, L.T("Show hot spots"), 10, out _);
            PlanDashboard.Flex(_heatView.gameObject);
            _heatView.onClick.AddListener(() => ShowHeat(true));

            _dash.Divider(_panel);
            _dash.Section(_panel, L.T("3 · TRY A CHANGE, SEE THE NEW SCORE"));
            foreach (PlanFix f in Enum.GetValues(typeof(PlanFix)))
            {
                var b = _dash.MakeButton(_panel, FixPrefix + f, "", 11, out var label);
                PlanDashboard.Fixed(b.gameObject, -1, 42);
                label.fontStyle = FontStyles.Normal;
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.characterSpacing = 0;
                label.textWrappingMode = TextWrappingModes.Normal;
                var fix = f;
                b.onClick.AddListener(() => { _model.Toggle(fix); Refresh(); });
                _fixes[f] = (b, label);
            }
            _total = Text(TotalName, 11.5f, HudStyle.Text);

            _dash.Divider(_panel);
            _note = Text(NoteName, 10.5f, HudStyle.Muted);
            var t = _model.Data.test;
            _note.text = L.T("A ranking, not a temperature forecast: summer mornings, surface heat, 90 m blocks.") + " " +
                         L.F($"On {t.developments} real New Cairo developments hidden from the model, it picked the hotter of two {t.pairsRight * 100:0}% of the time when they differed by 1 °C or more.") + " " +
                         L.T("Layouts close in score are not really different.") + " " +
                         L.T("Whether following the suggestions cools a finished compound is not tested yet.");
            _drawNote = _note.text;
            Pick(0);
            _panel.gameObject.SetActive(false);
        }

        void Pick(int type)
        {
            _type = type;
            if (Running) OrbitCamera.DragMoves = false;   // a block type was picked: draw with it
            for (int i = 0; i < _types.Count; i++) _dash.Tab(_types[i], i == type);
        }

        // ---------- start and stop ----------

        // Scaled to nothing rather than switched off: other code keeps switching these back on.
        static readonly string[] HiddenWhileRunning =
        {
            HudStyle.Kpis, HudStyle.Legend, HudStyle.Dock, HudStyle.Sidebar, HudStyle.Tooltip, StartName + "Box",
        };

        IEnumerable<Button> DockButtons() =>
            GetComponentsInChildren<Button>(true).Where(b => b.name.StartsWith(GameDock.ButtonPrefix));

        public void Begin()
        {
            if (!Available || Running) return;
            Running = true;
            GetComponent<GameDock>()?.Show(null);
            foreach (var rt in GetComponentsInChildren<RectTransform>(true).Where(r => HiddenWhileRunning.Contains(r.name) && !_hidden.ContainsKey(r)).ToList())
            {
                _hidden[rt] = rt.localScale;
                rt.localScale = Vector3.zero;
            }
            // The dock keeps its camera buttons; its panels belong to the built district.
            foreach (var b in DockButtons()) b.gameObject.SetActive(false);
            InterventionBrush.Suspended = true;
            OrbitCamera.DragMoves = _import != null;
            _photo = _district.PhotoGround;
            _district.SetPhotoGround(true);
            _drawing.SetActive(true);
            _panel.gameObject.SetActive(true);
            _panel.SetAsLastSibling();
            Refresh();
        }

        public void Stop()
        {
            if (!Running) return;
            Running = false;
            _stroke = false;
            OrbitCamera.DragMoves = true;
            foreach (var kv in _hidden) if (kv.Key != null) kv.Key.localScale = kv.Value;
            _hidden.Clear();
            foreach (var b in DockButtons()) b.gameObject.SetActive(true);
            InterventionBrush.Suspended = false;
            _district.SetPhotoGround(_photo);
            _drawing.SetActive(false);
            _panel.gameObject.SetActive(false);
            FindFirstObjectByType<BlockHighlight>()?.Mark(null, HudStyle.Accent);
        }

        // ---------- drawing ----------

        void Update()
        {
            if (!Running) return;
            if (Input.GetKeyDown(KeyCode.Escape) && !DistrictUI.Typing && !ConfirmPopup.HasKeys) { Stop(); return; }
            InterventionBrush.Suspended = true;   // the lasso and present mode also set this
            if (_import != null || (OrbitCamera.DragMoves && !_stroke)) return;   // the mouse only moves the map
            bool left = Input.GetMouseButton(0), right = Input.GetMouseButton(1);
            if (!left && !right)
            {
                if (_stroke) { _stroke = false; Refresh(); }   // score when the stroke ends
                return;
            }
            if (DistrictUI.PointerOverUI || Input.GetKey(KeyCode.LeftAlt) || DemoRecorder.Recording) return;
            var brush = FindFirstObjectByType<InterventionBrush>();
            if (brush == null || brush.HoverBlock < 0) return;
            _stroke = true;
            if (_model.Set(brush.HoverBlock, left ? _type : -1)) Draw();
            else if (left && !_model.CanBuild(brush.HoverBlock)) _score.text = L.T("<color=#FFB547>That block is already built. Draw on empty land.</color>");
        }

        // For the example button, the self-test and the screenshots.
        public void Paint(IEnumerable<(int block, int type)> blocks)
        {
            foreach (var (b, t) in blocks) _model.Set(b, t);
            Refresh();
        }

        // A plain compound on the empty site the data file names: apartments around villas, a car
        // park at the gate and one small park.
        public void DrawExample()
        {
            _import = null;
            _model.Clear();
            var blocks = _model.Data.selftest.blocks.Select(_model.FromGlobal).Where(b => b >= 0).ToList();
            int cols = _district.Data.cols;
            int r0 = blocks.Min(b => b / cols), r1 = blocks.Max(b => b / cols), c0 = blocks.Min(b => b % cols), c1 = blocks.Max(b => b % cols);
            Paint(blocks.Select(b =>
            {
                int r = b / cols, c = b % cols;
                bool edge = r == r0 || r == r1 || c == c0 || c == c1;
                int t = r == r0 && (c == c0 + 2 || c == c0 + 3) ? PlanReviewModel.Asphalt
                      : r == r0 + 2 && c == c0 + 2 ? PlanReviewModel.Park
                      : c == c1 ? PlanReviewModel.DenseApartments
                      : edge ? PlanReviewModel.Apartments : PlanReviewModel.Villas;
                return (b, t);
            }));
        }

        public void ShowHeat(bool heat)
        {
            _heat = heat;
            Draw();
        }

        // ---------- showing the result ----------

        public static string Verdict(int score) =>
            score >= 75 ? L.T("among the coolest") : score >= 50 ? L.T("cooler than most") : score >= 25 ? L.T("hotter than most") : L.T("among the hottest");

        void Refresh()
        {
            ShowFile();
            Result = _model.Review();
            var r = Result;
            if (r == null)
            {
                int left = _model.Data.minBlocks - _model.Count;
                _score.text = _import != null ? L.F($"Only {_model.Count} blocks of this drawing can be scored; it takes {_model.Data.minBlocks} (about 6 hectares).")
                            : left == 1 ? L.T("Draw 1 more block to get a score.") : L.F($"Draw {left} more blocks to get a score.");
                _reason.text = "";
                _total.text = "";
            }
            else
            {
                string color = r.Score >= 50 ? "#4CD08A" : r.Score >= 25 ? "#FFB547" : "#FF6B4A";
                string before = _model.AnyFix ? L.F($"   <color=#A9B8CC>as drawn: {r.ScoreAsDrawn}</color>") : "";
                _score.text = $"<size=230%><b><color={color}>{r.Score}</color></b></size> / 100   <b>{Verdict(r.Score)}</b>{before}\n" +
                              L.F($"Cooler than {r.Score} of every 100 finished New Cairo neighbourhoods, if each stood on this same site.");
                _reason.text = Reasons(r.Reasons);
                var on = r.Fixes.Where(f => f.On).ToList();
                _total.text = on.Count == 0 ? "" :
                    L.F($"<b>All changes:</b> score {r.ScoreAsDrawn} → <color={color}><b>{r.Score}</b></color>") + "   " +
                    PlanSummary.MoneyRange(on.Sum(f => f.CostLow), on.Sum(f => f.CostHigh)) +
                    (on.Sum(f => f.WaterHigh) > 0.5f ? L.F($"   {on.Sum(f => f.WaterLow):N0}–{on.Sum(f => f.WaterHigh):N0} m³ water a day") : "");
            }
            foreach (var kv in _fixes)
            {
                var f = r?.Fixes.FirstOrDefault(x => x.Kind == kv.Key);
                kv.Value.button.gameObject.SetActive(f != null);
                if (f == null) continue;
                kv.Value.button.targetGraphic.color = f.On ? new Color(0.08f, 0.30f, 0.20f, 0.95f) : HudStyle.Button;
                string water = f.WaterHigh > 0.5f ? L.F($" · {f.WaterLow:N0}–{f.WaterHigh:N0} m³ water a day") : "";
                int with = f.On ? r.Score : f.ScoreWith, without = f.On ? f.ScoreWith : r.Score;
                kv.Value.label.text = $"<b>{FixName(f)}</b>   {without} → <b>{with}</b>\n" +
                                      $"<size=88%><color=#A9B8CC>{(f.On ? L.T("<color=#4CD08A><b>ON</b></color> · ") : "")}{PlanSummary.MoneyRange(f.CostLow, f.CostHigh)}{water}{(f.Kind == PlanFix.CoolRoofs ? L.T(" · low estimate of the effect") : "")}</color></size>";
            }
            Draw();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_panel);
        }

        static string FixName(PlanReviewModel.Fix f)
        {
            string n = f.Blocks == 1 ? L.T("1 block") : L.F($"{f.Blocks} blocks");
            return f.Kind switch
            {
                PlanFix.Plant => L.F($"Plant half the bare sand, {n}"),
                PlanFix.Trees => L.F($"Trees over paving, {n}"),
                PlanFix.CoolRoofs => L.F($"Cool white roofs, {n}"),
                _ => L.T("Turn the hottest block into a park"),
            };
        }

        // Which inputs make the plan cooler or hotter than the average finished neighbourhood.
        static string Reasons(double[] d)
        {
            const double small = 0.05;   // °C: too little to name
            string List(IEnumerable<int> k) => string.Join(L.T(", "), k.Select(i => ReasonNames[i]));
            var helps = Enumerable.Range(0, d.Length).Where(i => d[i] < -small).OrderBy(i => d[i]).ToList();
            var hurts = Enumerable.Range(0, d.Length).Where(i => d[i] > small).OrderByDescending(i => d[i]).ToList();
            var lines = new List<string>();
            if (helps.Count > 0) lines.Add(L.F($"<color=#4CD08A>Helps:</color> {List(helps)}"));
            if (hurts.Count > 0) lines.Add(L.F($"<color=#FF8A3D>Hurts:</color> {List(hurts)}"));
            return lines.Count > 0 ? string.Join("     ", lines) + L.T("  <color=#A9B8CC>(against the average)</color>")
                                   : L.T("Much like the average finished neighbourhood.");
        }

        // Blue (cooler than the typical neighbourhood here) to orange and red (hotter).
        static Color HeatRamp(double diff)
        {
            float t = Mathf.Clamp((float)diff / 1.5f, -1f, 1f);
            var mid = new Color(0.94f, 0.94f, 0.92f);
            return t < 0 ? Color.Lerp(mid, new Color(0.16f, 0.47f, 0.84f), -t)
                 : t < 0.5f ? Color.Lerp(mid, new Color(0.92f, 0.41f, 0.20f), t * 2f)
                 : Color.Lerp(new Color(0.92f, 0.41f, 0.20f), new Color(0.61f, 0.23f, 0.08f), t * 2f - 1f);
        }

        // ---------- the drawing on the map: coloured ground, boxes for buildings, small trees ----------

        void Draw()
        {
            _dash.Tab(_planView, !_heat);
            _dash.Tab(_heatView, _heat);
            var d = _district.Data;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var c = new List<Color32>();
            var tris = new List<int>();
            float s = d.blockSize;
            var lst = new Dictionary<int, double>();
            if (Result != null && !_stroke) for (int i = 0; i < Result.Site.Count; i++) lst[Result.Site[i]] = Result.Lst[i] - Result.TypicalLst;
            if (_import != null) DrawImported(v, n, c, tris, lst);
            else foreach (int b in _model.Site())
            {
                int type = _model.ShownType(b);
                var x = _model.Data.types[type].inputs;
                float x0 = b % d.cols * s, z0 = b / d.cols * s;
                bool heat = _heat && lst.ContainsKey(b);
                Color ground = heat ? HeatRamp(lst[b]) : TypeColors[type];
                if (!heat && _model.HasFix(PlanFix.Plant, b)) ground = Color.Lerp(ground, TypeColors[PlanReviewModel.Park], 0.45f);
                Box(v, n, c, tris, x0 + 1.5f, z0 + 1.5f, x0 + s - 1.5f, z0 + s - 1.5f, 0.5f, ground, ground);
                int per = BuildingsPerSide[type];
                if (per > 0)
                {
                    // Roof share and height are those of the real blocks this type is made from.
                    float side = Mathf.Sqrt((float)x[4]) * s / per, h = (float)x[5], step = s / per;
                    bool cool = _model.HasFix(PlanFix.CoolRoofs, b);
                    Color roof = cool ? CoolRoofColor : heat ? ground : Color.Lerp(TypeColors[type], Color.white, 0.35f);
                    Color wall = heat ? ground * 0.8f : TypeColors[type] * 0.85f;
                    for (int i = 0; i < per; i++)
                    for (int j = 0; j < per; j++)
                    {
                        float cx = x0 + (i + 0.5f) * step, cz = z0 + (j + 0.5f) * step;
                        Box(v, n, c, tris, cx - side / 2, cz - side / 2, cx + side / 2, cz + side / 2, h, roof, wall);
                    }
                }
                // Trees in the gaps: as many as the planted share suggests, not a planting plan.
                int trees = Mathf.RoundToInt((float)x[0] * 24) + (_model.HasFix(PlanFix.Plant, b) ? 5 : 0) + (_model.HasFix(PlanFix.Trees, b) ? 6 : 0);
                var rng = new System.Random(b);
                for (int k = 0; k < trees; k++)
                {
                    float tx = 4 + (float)rng.NextDouble() * (s - 8), tz = 4 + (float)rng.NextDouble() * (s - 8);
                    if (per > 0)   // onto the nearest lane between the buildings
                    {
                        float step = s / per;
                        tx = Mathf.Clamp(Mathf.Round(tx / step) * step, 4, s - 4);
                    }
                    Box(v, n, c, tris, x0 + tx - 2.5f, z0 + tz - 2.5f, x0 + tx + 2.5f, z0 + tz + 2.5f, 5.5f, TreeColor, TreeColor * 0.8f);
                }
            }
            _mesh.Clear();
            _mesh.SetVertices(v);
            _mesh.SetNormals(n);
            _mesh.SetColors(c);
            _mesh.SetTriangles(tris, 0);
            _mesh.RecalculateBounds();
            FindFirstObjectByType<BlockHighlight>()?.Mark(Running && _heat && Result != null ? Result.HotSpots : null, HudStyle.Accent);
        }

        static void Box(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> t,
                        float x0, float z0, float x1, float z1, float h, Color top, Color side)
        {
            void Quad(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Vector3 normal, Color color)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(d); v.Add(e);
                color.a = 1f;
                for (int k = 0; k < 4; k++) { n.Add(normal); c.Add(color); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
                t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            Quad(new Vector3(x0, h, z0), new Vector3(x0, h, z1), new Vector3(x1, h, z1), new Vector3(x1, h, z0), Vector3.up, top);
            Quad(new Vector3(x0, 0, z0), new Vector3(x0, h, z0), new Vector3(x1, h, z0), new Vector3(x1, 0, z0), Vector3.back, side);
            Quad(new Vector3(x1, 0, z0), new Vector3(x1, h, z0), new Vector3(x1, h, z1), new Vector3(x1, 0, z1), Vector3.right, side);
            Quad(new Vector3(x1, 0, z1), new Vector3(x1, h, z1), new Vector3(x0, h, z1), new Vector3(x0, 0, z1), Vector3.forward, side);
            Quad(new Vector3(x0, 0, z1), new Vector3(x0, h, z1), new Vector3(x0, h, z0), new Vector3(x0, 0, z0), Vector3.left, side);
        }
    }
}
