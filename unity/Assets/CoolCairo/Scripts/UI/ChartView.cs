using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Draws the analysis charts in the app (v1.6) instead of showing the report's pictures:
    // model fit (measured vs predicted density), what each measure does (bars with the
    // weak-to-strong range), does hyperspectral help (grouped bars) and urban growth (yearly
    // columns and temperature by class, beside the growth map, which stays a picture).
    // Everything is placed in the chart's own 0-1 coordinates, so it scales with the window.
    public class ChartView
    {
        public enum Kind { None, Fit, FitEnmap, Interventions, InterventionsEnmap, Hyperspectral, Growth, Swipe, SurfaceAir }
        public const string PhotoName = "district_photo", SwipeHandle = "CompareHandle";
        public float SwipeAt { get; private set; } = 0.5f;
        RectTransform _swipeMask, _swipeLayer, _swipeLine;

        public const string RootName = "FigureChart";
        static readonly Color Grid = new Color(0.31f, 0.84f, 1f, 0.12f);
        static readonly Color Axis = new Color(0.31f, 0.84f, 1f, 0.35f);
        static readonly Color Bar = new Color(0.31f, 0.84f, 1f, 0.85f);
        static readonly Color[] Series = { new Color(0.31f, 0.84f, 1f, 0.9f), HudStyle.Accent, new Color(0.62f, 0.86f, 0.55f) };

        readonly RectTransform _root;
        readonly TMP_FontAsset _mono, _sans;
        Texture2D _density, _ramp;

        public RectTransform Root => _root;
        public Kind Shown { get; private set; }
        public int Bars { get; private set; }     // drawn bars, for the self-test
        public int Cells { get; private set; }    // filled density cells

        public ChartView(RectTransform parent, TMP_FontAsset mono, TMP_FontAsset sans)
        {
            _mono = mono;
            _sans = sans;
            _root = new GameObject(RootName, typeof(RectTransform)).GetComponent<RectTransform>();
            _root.SetParent(parent, false);
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.offsetMin = _root.offsetMax = Vector2.zero;
            _root.gameObject.SetActive(false);
        }

        // Which chart replaces a report figure (by its image name), if the data has it.
        public static Kind KindFor(string imageName, ChartData d)
        {
            if (d == null || string.IsNullOrEmpty(imageName)) return Kind.None;
            switch (imageName)
            {
                case "fig3_model_fit": return d.fit != null && d.fit.Has ? Kind.Fit : Kind.None;
                case "fig3_model_fit_enmap": return d.fitEnmap != null && d.fitEnmap.Has ? Kind.FitEnmap : Kind.None;
                case "fig4_hyperspectral": return d.hyperspectral != null && d.hyperspectral.Has ? Kind.Hyperspectral : Kind.None;
                case "fig5_interventions": return d.interventions != null && d.interventions.Has ? Kind.Interventions : Kind.None;
                case "fig5_interventions_enmap": return Kind.InterventionsEnmap;
                case PhotoName: return Kind.Swipe;
                case "fig6_growth": return d.growth != null && d.growth.Has ? Kind.Growth : Kind.None;
                case "fig9_surface_air": return d.surfaceAir != null && d.surfaceAir.Has ? Kind.SurfaceAir : Kind.None;
                default: return Kind.None;
            }
        }

        // Width / height the chart is drawn for.
        public static float Aspect(Kind k) => k switch
        {
            Kind.Fit or Kind.FitEnmap => 1.45f,
            Kind.Growth => 1.75f,
            Kind.SurfaceAir => 1.9f,
            Kind.Swipe => 1f,
            _ => 2.3f,
        };

        public void Hide()
        {
            Shown = Kind.None;
            _root.gameObject.SetActive(false);
        }

        public void Show(Kind kind, ChartData data, DistrictData d, Texture2D picture)
        {
            Clear();
            Shown = kind;
            Bars = Cells = 0;
            _root.gameObject.SetActive(kind != Kind.None);
            switch (kind)
            {
                case Kind.Fit: DrawDensity(data.fit, L.T("Sentinel-2 straight-line model (proof of concept)")); break;
                case Kind.FitEnmap: DrawDensity(data.fitEnmap, L.T("EnMAP model v2")); break;
                case Kind.Interventions: DrawMeasures(data.interventions.measures, data.interventions.targeted, null, d.name, L.T("Sentinel-2 model")); break;
                case Kind.InterventionsEnmap: DrawEnmapMeasures(d); break;
                case Kind.Hyperspectral: DrawHyperspectral(data.hyperspectral); break;
                case Kind.Growth: DrawGrowth(data.growth, picture); break;
                case Kind.SurfaceAir: DrawSurfaceAir(data.surfaceAir); break;
            }
        }

        // ---------- satellite photo vs analysis layer ----------

        // The photo fills the square; the analysis layer covers it right of the line. Drag anywhere
        // on the picture to move the line.
        public void ShowSwipe(Texture2D photo, Texture2D layer, string left, string right)
        {
            Clear();
            Shown = Kind.Swipe;
            Bars = Cells = 0;
            _root.gameObject.SetActive(true);
            Raw("Photo", photo, 0, 0, 1, 1);
            _swipeMask = new GameObject("CompareMask", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            _swipeMask.SetParent(_root, false);
            _swipeMask.anchorMax = Vector2.one;
            _swipeMask.offsetMin = _swipeMask.offsetMax = Vector2.zero;
            var img = new GameObject("Layer", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            img.transform.SetParent(_swipeMask, false);
            img.texture = layer;
            img.raycastTarget = false;
            _swipeLayer = img.rectTransform;
            _swipeLayer.offsetMin = _swipeLayer.offsetMax = Vector2.zero;
            _swipeLine = Box(0.5f, 0, 0.5f, 1, Color.white, 3, 0).rectTransform;
            var knob = Box(0.5f, 0.5f, 0.5f, 0.5f, HudStyle.Accent, 22, 46).rectTransform;
            knob.name = "CompareKnob";
            knob.SetParent(_swipeLine, false);
            knob.anchorMin = knob.anchorMax = new Vector2(0.5f, 0.5f);
            knob.anchoredPosition = Vector2.zero;
            var tagL = Label($" {left} ", 0.015f, 0.985f, 13, HudStyle.Text, TextAlignmentOptions.TopLeft, new Vector2(0, 1));
            var tagR = Label($" {right} ", 0.985f, 0.985f, 13, HudStyle.Text, TextAlignmentOptions.TopRight, new Vector2(1, 1));
            foreach (var t in new[] { tagL, tagR })
            {
                t.fontStyle = FontStyles.Bold;
                t.rectTransform.sizeDelta = new Vector2(t.preferredWidth + 10, 26);
                // A dark plate behind the tag: a sibling drawn just before it.
                var back = Box(0, 0, 0, 0, new Color(0.02f, 0.04f, 0.08f, 0.82f)).rectTransform;
                back.anchorMin = t.rectTransform.anchorMin;
                back.anchorMax = t.rectTransform.anchorMax;
                back.pivot = t.rectTransform.pivot;
                back.sizeDelta = t.rectTransform.sizeDelta;
                back.anchoredPosition = Vector2.zero;
                back.SetSiblingIndex(t.transform.GetSiblingIndex());
            }
            var hit = Box(0, 0, 1, 1, Color.clear);
            hit.name = SwipeHandle;
            hit.raycastTarget = true;
            hit.gameObject.AddComponent<SwipeDrag>().OnMove = x => SetSwipe(x);
            SetSwipe(SwipeAt);
        }

        // 0 = all analysis layer, 1 = all photo.
        public void SetSwipe(float t)
        {
            SwipeAt = Mathf.Clamp(t, 0.02f, 0.98f);
            if (_swipeMask == null) return;
            _swipeMask.anchorMin = new Vector2(SwipeAt, 0);
            _swipeMask.anchorMax = Vector2.one;
            _swipeMask.offsetMin = _swipeMask.offsetMax = Vector2.zero;
            _swipeLayer.anchorMin = new Vector2(-SwipeAt / (1f - SwipeAt), 0);
            _swipeLayer.anchorMax = Vector2.one;
            _swipeLayer.offsetMin = _swipeLayer.offsetMax = Vector2.zero;
            _swipeLine.anchorMin = new Vector2(SwipeAt, 0);
            _swipeLine.anchorMax = new Vector2(SwipeAt, 1);
            _swipeLine.anchoredPosition = Vector2.zero;
        }

        void Clear()
        {
            _swipeMask = _swipeLayer = _swipeLine = null;
            for (int i = _root.childCount - 1; i >= 0; i--) Object.Destroy(_root.GetChild(i).gameObject);
        }

        // ---------- model fit ----------

        void DrawDensity(ChartData.Density f, string model)
        {
            const float x0 = 0.11f, x1 = 0.80f, y0 = 0.14f, y1 = 0.88f;
            Title(L.F($"{model}: spatial CV R² {f.r2:0.00} · MAE {f.mae:0.0} °C · {f.n:N0} blocks"));
            Box(x0, y0, x1, y1, new Color(1, 1, 1, 0.03f));
            float span = f.hi - f.lo, step = span > 20 ? 4 : 2;
            for (float v = Mathf.Ceil(f.lo / step) * step; v <= f.hi + 0.01f; v += step)
            {
                float t = (v - f.lo) / span;
                Box(Mathf.Lerp(x0, x1, t), y0, Mathf.Lerp(x0, x1, t), y1, Grid, 1, 0);
                Box(x0, Mathf.Lerp(y0, y1, t), x1, Mathf.Lerp(y0, y1, t), Grid, 0, 1);
                Label($"{v:0}", Mathf.Lerp(x0, x1, t), y0 - 0.02f, 12, HudStyle.Muted, TextAlignmentOptions.Top, new Vector2(0.5f, 1));
                Label($"{v:0}", x0 - 0.01f, Mathf.Lerp(y0, y1, t), 12, HudStyle.Muted, TextAlignmentOptions.Right, new Vector2(1, 0.5f));
            }

            // Count grid as a texture: empty cells clear, the rest on a log ramp.
            int n = f.bins, max = Mathf.Max(1, f.counts.Max());
            if (_density == null || _density.width != n)
                _density = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[n * n];
            for (int i = 0; i < px.Length; i++)
            {
                int c = f.counts[i];
                if (c > 0) Cells++;
                px[i] = c == 0 ? Color.clear : Ramp(Mathf.Log(1 + c) / Mathf.Log(1 + max));
            }
            _density.SetPixels(px);
            _density.Apply();
            var img = Raw("Density", _density, x0, y0, x1, y1);
            img.uvRect = new Rect(0, 0, 1, 1);

            // 1:1 line as dots.
            for (int i = 0; i <= 80; i++)
            {
                float t = i / 80f;
                Dot(Mathf.Lerp(x0, x1, t), Mathf.Lerp(y0, y1, t), 3, new Color(1, 1, 1, i % 2 == 0 ? 0.75f : 0f));
            }
            Label("1:1", x1 - 0.01f, y1 - 0.03f, 12, HudStyle.Text, TextAlignmentOptions.Right, new Vector2(1, 1));
            Label(L.T("Measured block surface temperature (°C)"), (x0 + x1) / 2, 0.035f, 13, HudStyle.Text, TextAlignmentOptions.Bottom, new Vector2(0.5f, 0));
            var yl = Label(L.T("Predicted on hidden 1 km areas (°C)"), 0.015f, (y0 + y1) / 2, 13, HudStyle.Text, TextAlignmentOptions.Center, new Vector2(0.5f, 1));
            yl.rectTransform.localEulerAngles = new Vector3(0, 0, 90);

            // Colour key.
            if (_ramp == null)
            {
                _ramp = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int i = 0; i < 64; i++) _ramp.SetPixel(0, i, Ramp(i / 63f));
                _ramp.Apply();
            }
            Raw("Ramp", _ramp, 0.85f, y0, 0.875f, y1);
            Label("1", 0.885f, y0, 12, HudStyle.Muted, TextAlignmentOptions.Left, new Vector2(0, 0.5f));
            Label($"{max:N0}", 0.885f, y1, 12, HudStyle.Muted, TextAlignmentOptions.Left, new Vector2(0, 0.5f));
            Label(L.T("blocks per cell"), 0.885f, (y0 + y1) / 2, 12, HudStyle.Muted, TextAlignmentOptions.Left, new Vector2(0, 0.5f));
        }

        static Color Ramp(float t) =>
            t < 0.6f ? Color.Lerp(new Color(0.08f, 0.25f, 0.38f), new Color(0.31f, 0.84f, 1f), t / 0.6f)
                     : Color.Lerp(new Color(0.31f, 0.84f, 1f), new Color(1f, 0.97f, 0.88f), (t - 0.6f) / 0.4f);

        // ---------- what each measure does ----------

        void DrawEnmapMeasures(DistrictData d)
        {
            var e = d.enmap;
            var m = new[]
            {
                new ChartData.Measure { name = "Cool roofs", detail = "all roofs coated", pct = e.pctCoolRoofs },
                new ChartData.Measure { name = "Street trees", detail = "≤25% of dark ground", pct = e.pctStreetTrees },
                new ChartData.Measure { name = "Cool pavements", detail = "all dark ground", pct = e.pctCoolPavements },
                new ChartData.Measure { name = "Pocket parks", detail = "≤50% of bare sand", pct = e.pctPocketParks },
            };
            var t = new ChartData.Measure { name = "Targeted plan", detail = $"{e.targetedMeasures} on the riskiest third", pct = e.targetedPct };
            (float, float)? range = Mathf.Abs(e.targetedPctWeak - e.targetedPctStrong) >= 0.5f
                ? (-e.targetedPctWeak, -e.targetedPctStrong) : ((float, float)?)null;
            DrawMeasures(m, t, range, d.name, L.T("EnMAP model"));
        }

        void DrawMeasures(ChartData.Measure[] measures, ChartData.Measure targeted, (float weak, float strong)? range,
                          string district, string model)
        {
            var rows = measures.Select(x => (x, false)).ToList();
            if (targeted != null && !string.IsNullOrEmpty(targeted.name)) rows.Add((targeted, true));
            float top = rows.Max(r => -r.Item1.pct);
            if (range.HasValue) top = Mathf.Max(top, range.Value.strong);
            float scale = Mathf.Clamp(Mathf.Ceil((top + 8f) / 10f) * 10f, 50f, 100f);
            Title(L.F($"Heat exposure cut in {district}, full adoption ({model})"));
            // Names and details come from charts.json or DrawEnmapMeasures, in English: a fixed list.
            HBars(rows.Select(r => (L.T(r.Item1.name), L.T(r.Item1.detail))).ToArray(), scale, "%", L.T("Reduction in heat exposure (%)"),
                  (i, draw) =>
                  {
                      var (m, plan) = rows[i];
                      float v = -m.pct;
                      draw(0, v, plan ? HudStyle.Accent : Bar);
                      string label = $"−{v:0}%";
                      if (plan && range.HasValue)
                      {
                          var (w, s) = range.Value;
                          label = L.F($"−{v:0}%  (−{w:0} to −{s:0})");
                          return (label, Mathf.Max(v, s), (w, s));
                      }
                      return (label, v, ((float, float)?)null);
                  });
        }

        // Horizontal bars, one row per name; fill(i, draw) draws row i's bar(s) and returns its value label,
        // where the label goes, and an optional weak-strong range.
        void HBars((string name, string detail)[] rows, float scale, string unit, string axisTitle,
                   System.Func<int, System.Action<int, float, Color>, (string label, float labelAt, (float, float)? range)> fill,
                   int seriesPerRow = 1)
        {
            const float x0 = 0.30f, x1 = 0.90f, y0 = 0.17f, y1 = 0.86f;
            float step = scale > 60 ? 20 : 10;
            if (scale <= 1f) step = 0.1f;
            for (float v = 0; v <= scale + 1e-4f; v += step)
            {
                float x = Mathf.Lerp(x0, x1, v / scale);
                Box(x, y0, x, y1, v == 0 ? Axis : Grid, 1, 0);
                Label(scale <= 1f ? $"{v:0.0}" : $"{v:0}{unit}", x, y0 - 0.02f, 12, HudStyle.Muted, TextAlignmentOptions.Top, new Vector2(0.5f, 1));
            }
            Label(axisTitle, (x0 + x1) / 2, 0.035f, 13, HudStyle.Text, TextAlignmentOptions.Bottom, new Vector2(0.5f, 0));
            float rowH = (y1 - y0) / rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                float yc = y1 - rowH * (i + 0.5f);
                Label($"{rows[i].name}\n<size=80%><color=#A9B8CC>{rows[i].detail}</color></size>", x0 - 0.015f, yc, 14, HudStyle.Text,
                      TextAlignmentOptions.Right, new Vector2(1, 0.5f), sans: true);
                float band = rowH * 0.62f, sub = band / seriesPerRow;
                var (label, at, range) = fill(i, (k, v, colour) =>
                {
                    float top = yc + band / 2 - sub * k, bottom = top - sub * 0.86f;
                    Box(x0, bottom, Mathf.Lerp(x0, x1, Mathf.Clamp01(v / scale)), top, colour);
                    Bars++;
                });
                if (range.HasValue)
                {
                    var (w, s) = range.Value;
                    float xa = Mathf.Lerp(x0, x1, w / scale), xb = Mathf.Lerp(x0, x1, s / scale);
                    Box(xa, yc, xb, yc, HudStyle.Text, 0, 2);
                    Box(xa, yc - band * 0.3f, xa, yc + band * 0.3f, HudStyle.Text, 2, 0);
                    Box(xb, yc - band * 0.3f, xb, yc + band * 0.3f, HudStyle.Text, 2, 0);
                }
                if (!string.IsNullOrEmpty(label))
                    Label(label, Mathf.Lerp(x0, x1, Mathf.Clamp01(at / scale)) + 0.01f, yc, 14, HudStyle.Text,
                          TextAlignmentOptions.Left, new Vector2(0, 0.5f));
            }
        }

        // ---------- does hyperspectral help ----------

        void DrawHyperspectral(ChartData.Hyperspectral h)
        {
            float top = h.rows.SelectMany(r => r.r2).DefaultIfEmpty(0.6f).Max();
            float scale = Mathf.Max(0.7f, Mathf.Ceil((top + 0.06f) * 10f) / 10f);
            Title(L.T("How well each set of satellite data explains block surface temperature"));
            int k = h.tilesM.Length;
            for (int s = 0; s < k; s++)
            {
                float lx = 0.30f + s * 0.17f;
                Box(lx, 0.905f, lx + 0.018f, 0.935f, Series[s % Series.Length]);
                Label(L.F($"{h.tilesM[s] / 1000} km hidden areas"), lx + 0.024f, 0.92f, 12, HudStyle.Muted, TextAlignmentOptions.Left, new Vector2(0, 0.5f));
            }
            HBars(h.rows.Select(r => (L.T(r.name), "")).ToArray(), scale, "", L.T("Spatial cross-validated R² of block surface temperature"),
                  (i, draw) =>
                  {
                      var r = h.rows[i];
                      for (int s = 0; s < k && s < r.r2.Length; s++) draw(s, Mathf.Max(0, r.r2[s]), Series[s % Series.Length]);
                      float v = r.r2.Length > 0 ? r.r2[0] : 0;
                      return ($"{v:0.00}", r.r2.DefaultIfEmpty(0).Max(), null);
                  }, seriesPerRow: k);
        }

        // ---------- urban growth ----------

        void DrawGrowth(ChartData.Growth g, Texture2D picture)
        {
            // (a) the growth map stays a picture: the left half of the report figure.
            if (picture != null)
            {
                var map = Raw("GrowthMap", picture, 0f, 0f, 0.47f, 1f);
                map.uvRect = new Rect(0, 0, 0.515f, 1);
            }
            // (b) building footprint area per year, as columns.
            float bx0 = 0.56f, bx1 = 0.98f, by0 = 0.60f, by1 = 0.90f;
            Label(L.T("Building footprint area, model area (km²)"), bx0, 0.965f, 14, HudStyle.Text, TextAlignmentOptions.TopLeft, new Vector2(0, 1));
            float lo = g.areaKm2.Min(), hi = g.areaKm2.Max(), pad = Mathf.Max(0.01f, (hi - lo) * 0.35f);
            float floor = Mathf.Max(0, lo - pad), top = hi + pad * 0.3f;
            int n = g.years.Length;
            float colW = (bx1 - bx0) / n;
            for (int i = 0; i < n; i++)
            {
                float x = bx0 + colW * i, t = (g.areaKm2[i] - floor) / (top - floor);
                Box(x + colW * 0.15f, by0, x + colW * 0.85f, Mathf.Lerp(by0, by1, t), i == n - 1 ? HudStyle.Accent : Bar);
                Bars++;
                if (i == 0 || i == n - 1 || i % 2 == 0)
                    Label($"{g.years[i]}", x + colW / 2, by0 - 0.015f, 12, HudStyle.Muted, TextAlignmentOptions.Top, new Vector2(0.5f, 1));
                if (i == 0 || i == n - 1)
                    Label($"{g.areaKm2[i]:0.0}", x + colW / 2, Mathf.Lerp(by0, by1, t) + 0.01f, 12, HudStyle.Text, TextAlignmentOptions.Bottom, new Vector2(0.5f, 0));
            }
            Label(L.F($"axis starts at {floor:0.0} km²"), bx1, by1 + 0.03f, 11, HudStyle.Muted, TextAlignmentOptions.Right, new Vector2(1, 0.5f));

            // (c) mean summer surface temperature by class, with the urban median dashed.
            if (g.classes == null || g.classes.Length == 0) return;
            float cx0 = 0.56f, cx1 = 0.86f, cy0 = 0.12f, cy1 = 0.42f;
            Label(L.T("Mean summer surface temperature by class"), bx0, 0.50f, 14, HudStyle.Text, TextAlignmentOptions.TopLeft, new Vector2(0, 1));
            float tlo = Mathf.Min(40f, Mathf.Floor(g.classes.Min(c => c.meanC) - 2f));
            float thi = Mathf.Max(52f, Mathf.Ceil(g.classes.Max(c => c.meanC) + 3f));
            var colours = new Dictionary<string, Color>
            {
                ["Built before 2016"] = new Color(0.45f, 0.48f, 0.54f), ["Built 2016-2023"] = new Color(0.92f, 0.41f, 0.20f),
                ["Still open"] = new Color(0.63f, 0.56f, 0.42f),
            };
            float rowH = (cy1 - cy0) / g.classes.Length;
            for (int i = 0; i < g.classes.Length; i++)
            {
                var c = g.classes[i];
                float yc = cy1 - rowH * (i + 0.5f), w = Mathf.Lerp(cx0, cx1, (c.meanC - tlo) / (thi - tlo));
                Box(cx0, yc - rowH * 0.32f, w, yc + rowH * 0.32f, colours.TryGetValue(c.key ?? "", out var col) ? col : Bar);
                Bars++;
                string className = c.name.Replace("-20", "–");
                Label(L.T(className), cx0 + 0.008f, yc, 12, Color.white, TextAlignmentOptions.Left, new Vector2(0, 0.5f), sans: true);
                Label(L.F($"{c.meanC:0.0} °C  <color=#A9B8CC>({c.blocks:N0})</color>"), w + 0.008f, yc, 12, HudStyle.Text,
                      TextAlignmentOptions.Left, new Vector2(0, 0.5f));
            }
            for (float v = tlo; v <= thi + 0.01f; v += 4)
                Label($"{v:0}", Mathf.Lerp(cx0, cx1, (v - tlo) / (thi - tlo)), cy0 - 0.015f, 12, HudStyle.Muted, TextAlignmentOptions.Top, new Vector2(0.5f, 1));
            float rx = Mathf.Lerp(cx0, cx1, (g.referenceC - tlo) / (thi - tlo));
            for (int i = 0; i <= 24; i++)
                Dot(rx, Mathf.Lerp(cy0, cy1, i / 24f), 2, new Color(1, 1, 1, i % 2 == 0 ? 0.8f : 0f));
            Label(L.F($"°C   (dots: urban median {g.referenceC:0.0} °C; number of blocks in brackets)"), cx0, 0.03f, 11, HudStyle.Muted,
                  TextAlignmentOptions.BottomLeft, new Vector2(0, 0));
        }

        // ---------- surface vs air over a summer day (v1.11) ----------

        static readonly Color Ground = new Color(0.92f, 0.41f, 0.20f, 0.95f);

        // Two hourly curves (air measured at the airport, ERA5-Land ground) and the district's Landsat
        // surface at the overpass with its 10th-90th percentile bar. Bars = curve samples + the marker.
        void DrawSurfaceAir(ChartData.SurfaceAir s)
        {
            float x0 = 0.07f, x1 = 0.97f, y0 = 0.17f, y1 = 0.80f;
            float lo = Mathf.Floor(Mathf.Min(s.airStation.Min(), s.groundEra5.Min()) / 5f) * 5f;
            float hi = Mathf.Ceil(Mathf.Max(s.groundEra5.Max(), s.surfaceHiC) / 5f) * 5f;
            float X(float hour) => Mathf.Lerp(x0, x1, hour / 23f);
            float Y(float c) => Mathf.Lerp(y0, y1, (c - lo) / (hi - lo));

            Title(L.T("A summer day: surface vs air temperature"));
            for (float v = lo; v <= hi + 0.01f; v += 5)
            {
                Box(x0, Y(v), x1, Y(v), Grid, 0, 1);
                Label($"{v:0}", x0 - 0.008f, Y(v), 12, HudStyle.Muted, TextAlignmentOptions.Right, new Vector2(1, 0.5f));
            }
            Box(x0, y0, x1, y0, Axis, 0, 1);
            for (int hr = 0; hr <= 21; hr += 3)
                Label($"{hr:00}:00", X(hr), y0 - 0.015f, 12, HudStyle.Muted, TextAlignmentOptions.Top, new Vector2(0.5f, 1));
            Label(L.T("°C"), x0 - 0.008f, y1 + 0.05f, 12, HudStyle.Muted, TextAlignmentOptions.Right, new Vector2(1, 0.5f));

            void Curve(float[] v, Color colour)
            {
                for (int i = 0; i < v.Length; i++)
                {
                    Dot(X(i), Y(v[i]), 6, colour);
                    Bars++;
                    if (i + 1 >= v.Length) continue;
                    for (int k = 1; k < 8; k++)   // dotted joins between the hours
                    {
                        float t = k / 8f;
                        Dot(X(i + t), Y(Mathf.Lerp(v[i], v[i + 1], t)), 3, colour);
                    }
                }
            }
            Curve(s.groundEra5, Ground);
            Curve(s.airStation, Series[0]);

            // The district's surface at the overpass, its spread across mornings, and the gap to the air.
            float xo = X(s.overpassHour);
            Box(xo, Y(s.surfaceLoC), xo, Y(s.surfaceHiC), Color.white, 2, 0);
            Box(xo, Y(s.surfaceLoC), xo, Y(s.surfaceLoC), Color.white, 10, 2);
            Box(xo, Y(s.surfaceHiC), xo, Y(s.surfaceHiC), Color.white, 10, 2);
            Dot(xo, Y(s.surfaceMeanC), 13, Color.white);
            Bars++;
            for (int i = 0; i <= 16; i++)
                Dot(xo + 0.012f, Mathf.Lerp(Y(s.airAtOverpassC), Y(s.surfaceMeanC), i / 16f), 2, new Color(1, 1, 1, i % 2 == 0 ? 0.7f : 0f));
            Label(L.F($"<b>+{s.surfaceMeanC - s.airAtOverpassC:0} °C</b> surface above air at the satellite pass"),
                  xo + 0.022f, (Y(s.airAtOverpassC) + Y(s.surfaceMeanC)) / 2, 12, HudStyle.Text, TextAlignmentOptions.Left, new Vector2(0, 0.5f));
            Label(L.F($"air peaks {s.airPeakC:0.0} °C at {s.airPeakHour}:00"), X(s.airPeakHour), Y(s.airPeakC) - 0.035f, 12, Series[0],
                  TextAlignmentOptions.Top, new Vector2(0.5f, 1));

            // Legend along the top.
            float ly = 0.90f;
            Dot(0.08f, ly, 10, Color.white);
            int passH = Mathf.FloorToInt(s.overpassHour), passM = Mathf.RoundToInt(s.overpassHour % 1 * 60);
            Label(L.F($"Surface, Landsat {passH}:{passM:00} (Nasr City, {s.nScenes} mornings)"),
                  0.095f, ly, 12, HudStyle.Text, TextAlignmentOptions.Left, new Vector2(0, 0.5f), sans: true);
            Box(0.47f, ly, 0.50f, ly, Series[0], 0, 4);
            Label(L.F($"Air 2 m, {L.T(s.station)}"), 0.51f, ly, 12, HudStyle.Text, TextAlignmentOptions.Left, new Vector2(0, 0.5f), sans: true);
            Box(0.78f, ly, 0.81f, ly, Ground, 0, 4);
            Label(L.T("Ground, ERA5-Land"), 0.82f, ly, 12, HudStyle.Text, TextAlignmentOptions.Left, new Vector2(0, 0.5f), sans: true);
            string yrs = s.years != null && s.years.Length > 0 ? $"{s.years[0]}–{s.years[s.years.Length - 1]}" : "";
            Label(L.F($"Mean June–August hour {yrs}, Egypt standard time (UTC+{s.utcOffsetH}).") + " " + L.T("Satellites see surfaces; people feel the air."),
                  x0, 0.03f, 11, HudStyle.Muted, TextAlignmentOptions.BottomLeft, new Vector2(0, 0));
        }

        // ---------- primitives (0-1 chart coordinates) ----------

        void Title(string text) =>
            Label(text, 0.5f, 0.985f, 15, HudStyle.ChromeBright, TextAlignmentOptions.Top, new Vector2(0.5f, 1)).fontStyle = FontStyles.Bold;

        // A filled box from (x0, y0) to (x1, y1); w / h px make a zero-width box a line.
        Image Box(float x0, float y0, float x1, float y1, Color colour, float w = 0, float h = 0)
        {
            var go = new GameObject("Mark", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_root, false);
            var img = go.GetComponent<Image>();
            img.color = colour;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(Mathf.Min(x0, x1), Mathf.Min(y0, y1));
            rt.anchorMax = new Vector2(Mathf.Max(x0, x1), Mathf.Max(y0, y1));
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = Vector2.zero;
            return img;
        }

        void Dot(float x, float y, float size, Color colour)
        {
            if (colour.a <= 0) return;
            Box(x, y, x, y, colour, size, size);
        }

        RawImage Raw(string name, Texture tex, float x0, float y0, float x1, float y1)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(_root, false);
            var img = go.GetComponent<RawImage>();
            img.texture = tex;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(x0, y0);
            rt.anchorMax = new Vector2(x1, y1);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return img;
        }

        TextMeshProUGUI Label(string text, float x, float y, float size, Color colour, TextAlignmentOptions align, Vector2 pivot,
                              bool sans = false)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(_root, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.font = sans ? _sans : _mono;
            t.text = text;
            t.fontSize = size;
            t.color = colour;
            t.alignment = align;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            var rt = t.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(x, y);
            rt.pivot = pivot;
            rt.sizeDelta = new Vector2(520, 40);
            rt.anchoredPosition = Vector2.zero;
            return t;
        }
    }

    // Drag (or click) on the swipe picture: reports the pointer's x as 0-1 across it.
    public class SwipeDrag : MonoBehaviour, UnityEngine.EventSystems.IPointerDownHandler, UnityEngine.EventSystems.IDragHandler
    {
        public System.Action<float> OnMove;
        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e) => Move(e);
        public void OnDrag(UnityEngine.EventSystems.PointerEventData e) => Move(e);

        void Move(UnityEngine.EventSystems.PointerEventData e)
        {
            var rt = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out var p)) return;
            OnMove?.Invoke(Mathf.InverseLerp(rt.rect.xMin, rt.rect.xMax, p.x));
        }
    }
}
