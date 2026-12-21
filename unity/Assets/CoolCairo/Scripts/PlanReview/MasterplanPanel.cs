using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Plan Review's second way in: open the developer's own masterplan (DXF or GeoJSON) instead of
    // drawing blocks. The panel shows what each layer was taken for; a click changes it.
    public partial class PlanReview
    {
        public const string OpenName = "PlanReviewOpen", FileTextName = "PlanReviewFile", WarnName = "PlanReviewWarn",
                            LayerPrefix = "PlanReviewLayer_", LayerPageName = "PlanReviewLayerPage", RestName = "PlanReviewRest",
                            FloorsName = "PlanReviewFloors", MovePrefix = "PlanReviewMove_", CloseFileName = "PlanReviewCloseFile";
        const int LayerRows = 4;
        static readonly int[] FloorChoices = { 2, 3, 4, 5, 7, 10, 15 };
        static readonly Color PavingColor = new Color(0.34f, 0.35f, 0.38f), SandColor = new Color(0.82f, 0.71f, 0.52f),
                              YardColor = new Color(0.68f, 0.66f, 0.52f), LawnColor = new Color(0.36f, 0.62f, 0.32f);

        // results/masterplan_test_newcairo.json
        static string DrawingNote => L.T("A ranking, not a temperature forecast.") + " " +
                                     L.T("Tested with maps of 31 real New Cairo developments hidden from the model: it picked the hotter of two 87% of the time when the greenery was known, 74% when it was not.");

        MasterplanImport _import;
        string _drawNote;
        GameObject _drawRows, _fileRows;
        TextMeshProUGUI _fileText, _warn, _layerPageText, _restText, _floorsText;
        readonly List<(Button button, TextMeshProUGUI label, Image swatch)> _layerButtons = new List<(Button, TextMeshProUGUI, Image)>();
        Button _layerPage, _floors;
        GameObject _moveRow;
        int _page;

        public MasterplanImport Import => _import;
        // The example drawing is shipped beside the app, so there is something to open on day one.
        public static string DrawingsFolder => Path.Combine(Application.streamingAssetsPath, "Drawings");

        // A column inside the panel, so a whole set of rows can be shown or hidden at once.
        RectTransform Group(string name)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(_panel, false);
            PlanDashboard.Column(rt.gameObject, new RectOffset(0, 0, 0, 0), 5, fit: false);
            return rt;
        }

        void BuildFileRows(RectTransform into)
        {
            _fileText = _dash.Label(into, FileTextName, "", 11.5f, HudStyle.Text, wrap: true, align: TextAlignmentOptions.TopLeft);
            _fileText.overflowMode = TextOverflowModes.Overflow;
            var hint = _dash.Label(into, "LayerHint", L.T("What each layer is (click to change):"), 10.5f, HudStyle.Muted, wrap: true);
            hint.alignment = TextAlignmentOptions.TopLeft;
            for (int i = 0; i < LayerRows; i++)
            {
                var b = _dash.MakeButton(into, LayerPrefix + i, "", 10.5f, out var label);
                PlanDashboard.Fixed(b.gameObject, -1, 22);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.margin = new Vector4(14, 0, 6, 0);
                label.characterSpacing = 0;
                label.richText = true;
                var swatch = _dash.Img(b.transform, "Swatch", Color.white);
                var rt = swatch.rectTransform;
                rt.anchorMin = new Vector2(0, 0);
                rt.anchorMax = new Vector2(0, 1);
                rt.pivot = new Vector2(0, 0.5f);
                rt.sizeDelta = new Vector2(8, 0);
                rt.anchoredPosition = Vector2.zero;
                int row = i;
                b.onClick.AddListener(() => CycleLayer(_page * LayerRows + row));
                _layerButtons.Add((b, label, swatch));
            }
            var more = PlanDashboard.Row(into, "PlanReviewFileMore", 24, 6);
            _layerPage = _dash.MakeButton(more, LayerPageName, "", 10, out _layerPageText);
            PlanDashboard.Flex(_layerPage.gameObject);
            var close = _dash.MakeButton(more, CloseFileName, L.T("Close the drawing"), 10, out _);
            PlanDashboard.Flex(close.gameObject);
            close.onClick.AddListener(CloseDrawing);
            _layerPage.onClick.AddListener(() =>
            {
                _page = (_page + 1) % Mathf.CeilToInt(_import.Plan.Layers.Count / (float)LayerRows);
                ShowFile();
            });
            var rest = _dash.MakeButton(into, RestName, "", 10.5f, out _restText);
            PlanDashboard.Fixed(rest.gameObject, -1, 24);
            rest.onClick.AddListener(() => { _import.Rest = (MasterplanImport.Undrawn)(((int)_import.Rest + 1) % 3); Relay(); });
            _floors = _dash.MakeButton(into, FloorsName, "", 10.5f, out _floorsText);
            PlanDashboard.Fixed(_floors.gameObject, -1, 24);
            _floors.onClick.AddListener(() =>
            {
                _import.Floors = FloorChoices[(Array.IndexOf(FloorChoices, _import.Floors) + 1) % FloorChoices.Length];
                Relay();
            });
            foreach (var t in new[] { _restText, _floorsText }) t.characterSpacing = 0;
            var move = PlanDashboard.Row(into, "PlanReviewMoveRow", 26, 6);
            _moveRow = move.gameObject;
            foreach (var (name, arrow, dc, dr) in new[] { ("West", L.T("Move west"), -1, 0), ("East", L.T("east"), 1, 0), ("South", L.T("south"), 0, -1), ("North", L.T("north"), 0, 1) })
            {
                var b = _dash.MakeButton(move, MovePrefix + name, arrow, 10, out _);
                PlanDashboard.Flex(b.gameObject);
                b.onClick.AddListener(() => { _import.Move(dc, dr); Relay(); });
            }
            _warn = _dash.Label(into, WarnName, "", 11, new Color(1f, 0.71f, 0.28f), wrap: true, align: TextAlignmentOptions.TopLeft);
            _warn.overflowMode = TextOverflowModes.Overflow;
        }

        void ChooseDrawing()
        {
            string path = OpenFileDialog.Ask(L.T("Open a masterplan"), L.T("Masterplan drawings (*.dxf, *.geojson)") + "\0*.dxf;*.geojson;*.json;*.dwg\0", DrawingsFolder);
            if (path != null) OpenDrawing(path);
        }

        // False, with the reason in the panel, when the file cannot be used. What was drawn stays then.
        public bool OpenDrawing(string path)
        {
            var d = _district.Data;
            Masterplan plan;
            try
            {
                double size = d.blockSize;
                plan = MasterplanReader.Read(path, d.crs, new[] { d.originX, d.originY, d.originX + d.cols * size, d.originY + d.rows * size });
            }
            catch (Exception e)
            {
                if (!(e is FormatException || e is IOException || e is UnauthorizedAccessException)) Debug.LogWarning($"[PlanReview] {e}");
                string why = e is FormatException || e is IOException || e is UnauthorizedAccessException ? e.Message : L.T("the drawing could not be read.");
                _score.text = L.F($"<color=#FFB547>Not opened: {why}</color>");
                return false;
            }
            _import = new MasterplanImport(plan, d.rows, d.cols, d.blockSize, d.originX, d.originY);
            if (!plan.Placed)
            {
                var example = _model.Data.selftest.blocks.Select(_model.FromGlobal).Where(b => b >= 0).ToList();
                _import.Place(_model.CanBuild, example[example.Count / 2]);
            }
            _page = 0;
            OrbitCamera.DragMoves = true;   // nothing to draw by hand now
            Relay();
            return true;
        }

        public void CloseDrawing()
        {
            _import = null;
            OrbitCamera.DragMoves = false;
            _model.Clear();
            Refresh();
        }

        // Ignore -> building -> paving -> green -> sand -> site edge -> ignore
        static readonly PlanSurface[] Cycle =
            { PlanSurface.Building, PlanSurface.Paving, PlanSurface.Green, PlanSurface.Sand, PlanSurface.SiteEdge, PlanSurface.Ignore };

        public void CycleLayer(int index)
        {
            if (_import == null || index >= _import.Plan.Layers.Count) return;
            var layer = _import.Plan.Layers[index];
            layer.Surface = Cycle[(Array.IndexOf(Cycle, layer.Surface) + 1) % Cycle.Length];
            Relay();
        }

        // Lay the drawing on the land again and score it.
        void Relay()
        {
            _import.Lay(_model.CanBuild, _model.Existing);
            _model.Import(_import.Blocks);
            Refresh();
        }

        static string SurfaceName(PlanSurface s) => s switch
        {
            PlanSurface.Building => L.T("buildings"), PlanSurface.Paving => L.T("roads, paving"), PlanSurface.Green => L.T("greenery"),
            PlanSurface.Sand => L.T("bare sand"), PlanSurface.SiteEdge => L.T("site boundary"), _ => L.T("not used"),
        };

        static Color SurfaceColor(PlanSurface s) => s switch
        {
            PlanSurface.Building => TypeColors[0], PlanSurface.Paving => PavingColor, PlanSurface.Green => LawnColor,
            PlanSurface.Sand => SandColor, PlanSurface.SiteEdge => HudStyle.Accent, _ => new Color(1, 1, 1, 0.12f),
        };

        void ShowFile()
        {
            bool open = _import != null;
            _drawRows.SetActive(!open);
            _fileRows.SetActive(open);
            _note.text = open ? DrawingNote : _drawNote;
            foreach (var kv in _fixes) PlanDashboard.Fixed(kv.Value.button.gameObject, -1, open ? 36 : 42);
            if (!open) return;
            var p = _import.Plan;
            var s = _import.Share;
            _fileText.text = L.F($"<b><noparse>{p.File}</noparse></b>   {p.MaxX - p.MinX:N0} × {p.MaxY - p.MinY:N0} m, {_import.Blocks.Count} blocks") + "\n" +
                             L.F($"<color=#A9B8CC>Drawn: buildings {s[2] * 100:0}%, paving {s[1] * 100:0}%, greenery {s[0] * 100:0}%</color>");
            int pages = Mathf.CeilToInt(p.Layers.Count / (float)LayerRows);
            for (int i = 0; i < LayerRows; i++)
            {
                int k = _page * LayerRows + i;
                var (button, label, swatch) = _layerButtons[i];
                button.gameObject.SetActive(k < p.Layers.Count);
                if (k >= p.Layers.Count) continue;
                string name = p.Layers[k].Name;
                if (name == "(no layer)") name = L.T("(no layer)");   // the GeoJSON reader's stand-in name
                if (name.Length > 26) name = name.Substring(0, 25) + "…";
                // The text component writes left to right only: Arabic goes in back to front. In the
                // Arabic app the text is laid out right to left where it is drawn, so it stays as it is.
                if (!L.Arabic && name.Any(ch => ch >= 0x0600 && ch <= 0x06FF)) name = new string(name.Reverse().ToArray());
                label.text = $"<noparse>{name}</noparse>  <color=#A9B8CC>→</color>  <b>{SurfaceName(p.Layers[k].Surface)}</b>";
                swatch.color = SurfaceColor(p.Layers[k].Surface);
            }
            _layerPage.gameObject.SetActive(pages > 1);
            _layerPageText.text = L.F($"More layers ({_page + 1} of {pages})");
            string rest = _import.Rest == MasterplanImport.Undrawn.Yards ? L.T("ordinary finished yards")
                        : _import.Rest == MasterplanImport.Undrawn.Sand ? L.T("bare sand") : L.T("pale paving");
            _restText.text = L.F($"Ground not drawn:  <b>{rest}</b>");
            _floors.gameObject.SetActive(_import.BuildingsNoHeight > 0);
            _floorsText.text = L.F($"{_import.BuildingsNoHeight} of {_import.Buildings} buildings have no height:  <b>{_import.Floors} floors</b>");
            _moveRow.SetActive(!p.Placed);

            var warn = new List<string>();
            if (s[0] < 0.01 && _import.Blocks.Count > 0) warn.Add(L.T("No greenery drawn, so the score is rough. Add the landscape layers."));
            if (_import.Buildings == 0) warn.Add(L.T("No buildings found. Click the layer that holds them."));
            if (_import.OpenOutlines > 0)
                warn.Add(_import.OpenOutlines == 1 ? L.T("Not closed, so left out: 1 building line.")
                                                   : L.F($"Not closed, so left out: {_import.OpenOutlines} building lines."));
            if (p.UnitsGuessed) warn.Add(L.F($"No unit in the file; its size suggests {L.T(p.Units)}."));
            if (_import.BuiltAlready > 0)
                warn.Add(_import.BuiltAlready == 1 ? L.T("Left out: 1 block already built on.")
                                                   : L.F($"Left out: {_import.BuiltAlready} blocks already built on."));
            if (_import.OutsideBlocks > 0)
                warn.Add(_import.OutsideBlocks == 1 ? L.T("Outside this map: about 1 block.")
                                                    : L.F($"Outside this map: about {_import.OutsideBlocks} blocks."));
            _warn.text = string.Join("\n", warn);
            _warn.gameObject.SetActive(warn.Count > 0);
        }

        // ---------- the real drawing on the map ----------

        void DrawImported(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> tris, Dictionary<int, double> lst)
        {
            var d = _district.Data;
            int cols = _import.CellCols, side = cols / d.cols;
            float cell = MasterplanImport.CellM, s = d.blockSize;
            int BlockOf(float x, float z) => x < 0 || z < 0 || x >= d.cols * s || z >= d.rows * s ? -1 : (int)(z / s) * d.cols + (int)(x / s);
            bool Drawn(int b) => b >= 0 && _import.Blocks.ContainsKey(b);

            // Ground: neighbouring cells of one colour become one strip.
            for (int r = 0; r < _import.CellRows; r++)
                for (int k = 0; k < cols;)
                {
                    int b = r / side * d.cols + k / side, kind = _import.Cells[r * cols + k], from = k;
                    do k++; while (k % side != 0 && _import.Cells[r * cols + k] == kind);
                    if (kind == MasterplanImport.NoCell || !Drawn(b)) continue;
                    bool park = _model.HasFix(PlanFix.Park, b);
                    Color ground = _heat && lst.ContainsKey(b) ? HeatRamp(lst[b])
                        : park || kind == (int)PlanSurface.Green ? LawnColor
                        : kind == (int)PlanSurface.Paving ? PavingColor : kind == (int)PlanSurface.Sand ? SandColor
                        : _import.Rest == MasterplanImport.Undrawn.Paving ? Color.Lerp(PavingColor, Color.white, 0.45f)
                        : _import.Rest == MasterplanImport.Undrawn.Sand ? SandColor : YardColor;
                    if (_heat && kind == (int)PlanSurface.Paving) ground *= 0.9f;   // the streets stay readable
                    if (!_heat && kind == (int)PlanSurface.Ignore && _model.HasFix(PlanFix.Plant, b)) ground = Color.Lerp(ground, LawnColor, 0.5f);
                    Flat(v, n, c, tris, from * cell, r * cell, k * cell, (r + 1) * cell, 0.5f, ground);
                }

            // Buildings: the drawn outlines, at their own height.
            var ring = new List<Vector2>();
            var roofTris = new List<int>();
            foreach (var shape in _import.Plan.Shapes)
            {
                bool tree = shape.Spot;
                var kind = _import.SurfaceOf(shape.Layer);
                if (kind != (tree ? PlanSurface.Green : PlanSurface.Building) || !tree && !shape.Closed) continue;
                var outline = shape.Rings.OrderByDescending(q => Math.Abs(MasterplanReader.Area(q))).First();
                float cx = (float)(outline.Average(q => q.X) + _import.OffsetX), cz = (float)(outline.Average(q => q.Y) + _import.OffsetY);
                int b = BlockOf(cx, cz);
                if (!Drawn(b) || _model.HasFix(PlanFix.Park, b)) continue;
                if (tree)
                {
                    Box(v, n, c, tris, cx - 2.2f, cz - 2.2f, cx + 2.2f, cz + 2.2f, 5.5f, TreeColor, TreeColor * 0.8f);
                    continue;
                }
                ring.Clear();
                foreach (var q in outline)
                {
                    var at = new Vector2((float)(q.X + _import.OffsetX), (float)(q.Y + _import.OffsetY));
                    if (ring.Count == 0 || (ring[ring.Count - 1] - at).sqrMagnitude > 0.04f) ring.Add(at);
                }
                if (ring.Count < 3) continue;
                if (MasterplanReader.Area(outline) < 0) ring.Reverse();
                bool heat = _heat && lst.ContainsKey(b);
                float h = (float)_import.HeightOf(shape);
                Color body = heat ? HeatRamp(lst[b]) : h > 18f ? TypeColors[3] : h > 9.7f ? TypeColors[1] : TypeColors[0];
                Color roof = _model.HasFix(PlanFix.CoolRoofs, b) ? CoolRoofColor : heat ? body : Color.Lerp(body, Color.white, 0.35f);
                Prism(v, n, c, tris, ring, roofTris, h, roof, body * 0.82f);
            }

            // The suggested trees, scattered over the ground that has no building.
            foreach (int b in _import.Blocks.Keys)
            {
                int trees = (_model.HasFix(PlanFix.Plant, b) ? 6 : 0) + (_model.HasFix(PlanFix.Trees, b) ? 10 : 0) + (_model.HasFix(PlanFix.Park, b) ? 18 : 0);
                var rng = new System.Random(b);
                for (int tries = 0; trees > 0 && tries < 200; tries++)
                {
                    int cc = b % d.cols * side + 1 + rng.Next(side - 2), rr = b / d.cols * side + 1 + rng.Next(side - 2), kind = _import.Cells[rr * cols + cc];
                    if (kind == MasterplanImport.NoCell || kind == (int)PlanSurface.Building && !_model.HasFix(PlanFix.Park, b)) continue;
                    float tx = (cc + 0.5f) * cell, tz = (rr + 0.5f) * cell;
                    Box(v, n, c, tris, tx - 2.2f, tz - 2.2f, tx + 2.2f, tz + 2.2f, 5.5f, TreeColor, TreeColor * 0.8f);
                    trees--;
                }
            }
        }

        static void Flat(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> t, float x0, float z0, float x1, float z1, float y, Color color)
        {
            int i = v.Count;
            color.a = 1f;
            v.Add(new Vector3(x0, y, z0)); v.Add(new Vector3(x0, y, z1)); v.Add(new Vector3(x1, y, z1)); v.Add(new Vector3(x1, y, z0));
            for (int k = 0; k < 4; k++) { n.Add(Vector3.up); c.Add(color); }
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        // An outline (counter-clockwise from above) raised to height h.
        static void Prism(List<Vector3> v, List<Vector3> n, List<Color32> c, List<int> t, List<Vector2> ring, List<int> roofTris, float h, Color roof, Color wall)
        {
            roof.a = wall.a = 1f;
            roofTris.Clear();
            Triangulator.Triangulate(ring, roofTris);
            int i = v.Count;
            foreach (var p in ring) { v.Add(new Vector3(p.x, h, p.y)); n.Add(Vector3.up); c.Add(roof); }
            for (int k = 0; k < roofTris.Count; k += 3) { t.Add(i + roofTris[k]); t.Add(i + roofTris[k + 2]); t.Add(i + roofTris[k + 1]); }
            for (int k = 0; k < ring.Count; k++)
            {
                Vector2 a = ring[k], b = ring[(k + 1) % ring.Count];
                var normal = new Vector3(b.y - a.y, 0f, a.x - b.x).normalized;
                i = v.Count;
                v.Add(new Vector3(a.x, 0f, a.y)); v.Add(new Vector3(a.x, h, a.y)); v.Add(new Vector3(b.x, h, b.y)); v.Add(new Vector3(b.x, 0f, b.y));
                for (int q = 0; q < 4; q++) { n.Add(normal); c.Add(wall); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
                t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
        }
    }
}
