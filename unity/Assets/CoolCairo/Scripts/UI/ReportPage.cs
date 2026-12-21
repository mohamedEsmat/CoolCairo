using System;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // The one-page plan report (app v1.4): a full-screen page laid over the app for one frame and
    // captured. Left, the 3D district as planned; right, the plan's numbers, areas and capital cost,
    // and the saved plans side by side; at the foot, the sources.
    public static class ReportPage
    {
        static readonly Color Page = new Color(0.016f, 0.024f, 0.043f);
        static readonly Color Line = new Color(0.31f, 0.84f, 1f, 0.45f);

        public static GameObject Build(DistrictView district, Texture2D map, PlanSummary[] plans,
                                       TMP_FontAsset mono, TMP_FontAsset sans, Sprite solid)
        {
            var d = district.Data;
            var go = new GameObject("ReportPage", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var root = go.transform;

            Box(root, 0, 0, 1920, 1080, Page, solid, stretch: true);

            var cur = plans[0];
            string date = DateTime.Now.ToString("d MMMM yyyy");
            string materials = cur.Source == MaterialSource.Enmap ? "EnMAP" : "Sentinel-2";
            Text(root, mono, 48, 34, 1200, 46, L.T("[ COOLCAIRO <color=#4FD6FF>//</color> PLAN REPORT ]"), 34, HudStyle.Text, bold: true);
            Text(root, sans, 50, 84, 1820, 28,
                 L.F($"{L.Place(d.name)}, {L.Place(d.CityName)}  ·  {date}  ·  materials {materials}  ·  <color={d.TrustColor}>{d.TrustLabel}</color>: {d.TrustReason}"), 18, HudStyle.Muted);

            // The district as planned.
            const float mx = 48, my = 130, mw = 1100, mh = 619;
            Box(root, mx - 1, my - 1, mw + 2, mh + 2, Line, solid);
            var raw = new GameObject("Map", typeof(RectTransform), typeof(RawImage));
            raw.transform.SetParent(root, false);
            raw.GetComponent<RawImage>().texture = map;
            // Crop the screenshot to the map's 16:9 frame (screens are not always 16:9).
            float aspect = (float)map.width / map.height, want = mw / mh;
            raw.GetComponent<RawImage>().uvRect = aspect > want
                ? new Rect((1f - want / aspect) / 2f, 0f, want / aspect, 1f)
                : new Rect(0f, (1f - aspect / want) / 2f, 1f, aspect / want);
            Place(raw.GetComponent<RectTransform>(), mx, my, mw, mh);
            Text(root, sans, mx, my + mh + 10, mw, 48,
                 L.T("The 3D district as planned: block colours show the current view, coloured rings show where each measure is.") + " " +
                 L.T("Temperatures are land surface temperature from Landsat (satellite, ~10:30 local), not air temperature."),
                 15, HudStyle.Muted, wrap: true);

            // What each map layer is: dates, resolution and known error (the app's (i) cards).
            Section(root, mono, mx, my + mh + 62, mw, L.T("⌜ LAYERS ⌝"));
            Text(root, sans, mx, my + mh + 86, mw, 104, LayerInfo.Strip(d, cur.Source == MaterialSource.Enmap),
                 12, HudStyle.Muted, wrap: true);

            // The plan in numbers.
            const float rx = 1190, rw = 682;
            float y = 130;
            Section(root, mono, rx, y, rw, L.T("⌜ THIS PLAN ⌝")); y += 30;
            Text(root, mono, rx, y, 260, 76, cur.HasPlan ? $"−{cur.Pct:0}%" : "0%", 64, cur.HasPlan ? HudStyle.Good : HudStyle.Text, bold: true);
            Text(root, sans, rx + 270, y + 6, rw - 270, 70,
                 L.T("of today's heat exposure removed") + "\n" + L.F($"{cur.ExposureBefore:N0} → {cur.ExposureAfter:N0} person·°C") +
                 (cur.HasPlan && Mathf.RoundToInt(cur.WeakPct) != Mathf.RoundToInt(cur.StrongPct)
                     ? "\n" + L.F($"range −{cur.WeakPct:0} to −{cur.StrongPct:0}%, weak to strong evidence") : ""),
                 17, HudStyle.Muted, wrap: true);
            y += 86;
            float abovePct = cur.AboveBefore > 0f ? 100f * cur.AboveRemoved / cur.AboveBefore : 0f;
            int validBlocks = Enumerable.Range(0, d.BlockCount).Count(b => d.blocks.valid[b] == 1);
            Text(root, sans, rx, y, rw, 110,
                 L.F($"<color=#E6F1FF>Measures:</color> {cur.Measures}") + "\n" +
                 L.F($"<color=#E6F1FF>Residents in above-typical heat:</color> {cur.AboveBefore:N0} → {cur.AboveAfter:N0} (−{abovePct:0}%)") + "\n" +
                 L.F($"<color=#E6F1FF>Blocks treated:</color> {cur.TreatedBlocks} of {validBlocks}") + "  ·  " +
                 L.F($"<color=#E6F1FF>district mean:</color> {cur.MeanBefore:0.00} → {cur.MeanAfter:0.00} °C") + "\n" +
                 L.F($"<color=#E6F1FF>Model:</color> {cur.SourceLabel}"),
                 16, HudStyle.Muted, wrap: true);
            y += 122;

            var costs = UnitCosts.Load();
            Section(root, mono, rx, y, rw, L.F($"AREAS AND CAPITAL COST · {costs.PriceLabel}")); y += 26;
            var sb = new StringBuilder();
            sb.AppendLine($"<color=#8FA3BF>{L.T("measure"),-15}{L.T("quantity"),12}{L.T("unit cost"),17}{L.T("cost low – high"),22}</color>");
            int extra = 0;
            for (int k = 0; k < PlanSummary.Count; k++)
            {
                var item = costs.For((Intervention)k, cur.Coating);
                float qty = k == (int)Intervention.Trees ? cur.Trees : cur.AreaM2[k];
                if (k >= 4 && qty < 0.5f) continue;   // the scenario measures only when used
                if (k >= 4) extra++;
                string q = qty < 0.5f ? "–" : k == (int)Intervention.Trees ? L.F($"{qty:N0} trees") : L.F($"{qty:N0} m²");
                string unit = item == null ? "–" : item.unit == "tree" ? L.F($"{item.low:0.#}–{item.high:0.#}/tree") : L.F($"{item.low:0.#}–{item.high:0.#}/m²");
                string cost = qty < 0.5f ? "–" : item == null ? L.T("not priced") : $"{PlanSummary.Money(cur.CostLow[k])} – {PlanSummary.Money(cur.CostHigh[k])}";
                sb.AppendLine($"{L.T(PlanSummary.MeasureNames[k]),-15}{q,12}{unit,17}{cost,22}");
            }
            sb.Append($"<color=#4CD08A><b>{L.T("total"),-15}{"",12}{"",17}{cur.CostText,22}</b></color>");
            Text(root, mono, rx, y, rw, 130 + 20 * extra, sb.ToString(), 15, HudStyle.Text, wrap: false);
            y += 132 + 20 * extra;
            if (cur.CostPerResident > 0f)
            {
                Text(root, sans, rx, y, rw, 24,
                     L.F($"Central estimate {PlanSummary.Money(cur.TotalCentral)}: about {PlanSummary.Money(cur.CostPerResident)} per resident taken out of above-typical heat."),
                     15, HudStyle.Muted, wrap: true);
                y += 30;
            }

            if (plans.Length > 1)
            {
                y += 6;
                Section(root, mono, rx, y, rw, L.T("PLANS COMPARED")); y += 26;
                sb.Clear();
                sb.Append($"<color=#8FA3BF>{"",-20}");
                foreach (var p in plans) sb.Append($"{p.Name,20}");
                sb.AppendLine("</color>");
                void Row(string label, Func<PlanSummary, string> v)
                {
                    sb.Append($"{label,-20}");
                    foreach (var p in plans) sb.Append($"{v(p),20}");
                    sb.AppendLine();
                }
                Row(L.T("exposure removed"), p => p.HasPlan ? $"−{p.Pct:0}%" : "0%");
                Row(L.T("weak – strong"), p => p.RangeText);
                Row(L.T("residents in heat"), p => $"{p.AboveAfter:N0}");
                Row(L.T("blocks treated"), p => $"{p.TreatedBlocks}");
                Row(L.T("roof paint"), p => p.PaintText);
                Row(L.T("capital cost"), p => p.CostText);
                Row(L.T("per resident"), p => p.CostPerResident > 0f ? PlanSummary.Money(p.CostPerResident) : "–");
                Text(root, mono, rx, y, rw, 170, sb.ToString().TrimEnd(), 14, HudStyle.Text, wrap: false);
            }

            // Sources.
            string unitSources = string.Join("; ", (costs.items ?? new UnitCosts.Item[0]).Select(i => i.source).Distinct());
            Box(root, 48, 948, 1824, 1, Line, solid);
            Text(root, sans, 48, 958, 1824, 110,
                 L.F($"<color=#E6F1FF>Unit costs</color> (capital only, published; local prices differ): {unitSources}.") +
                 (costs.treeCanopyM2 > 0f ? " " + L.F($"Trees counted at {costs.treeCanopyM2:0.#} m² canopy each ({costs.treeCanopySource}).") : "") + "\n" +
                 (d.HasEnmap
                     ? L.T("<color=#E6F1FF>Data:</color> Landsat 8/9 surface temperature (USGS Collection 2), Sentinel-2 (contains modified Copernicus Sentinel data), EnMAP (contains modified EnMAP data © DLR), residents WorldPop 2024, buildings OpenStreetMap / Google / Microsoft.")
                     : L.T("<color=#E6F1FF>Data:</color> Landsat 8/9 surface temperature (USGS Collection 2), Sentinel-2 (contains modified Copernicus Sentinel data), residents WorldPop 2024, buildings OpenStreetMap / Google / Microsoft.")) + " " +
                 L.T("Heat exposure = residents × °C above the typical block.") + " " +
                 L.T("<color=#FFB84D>For screening, not detailed design:</color> 90 m block averages of satellite surface temperature and modelled effects, not site measurements; check a site before you build.") + " " +
                 L.T("Made with CoolCairo v1.4."),
                 13, HudStyle.Muted, wrap: true);
            return go;
        }

        static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        static void Box(Transform parent, float x, float y, float w, float h, Color c, Sprite solid, bool stretch = false)
        {
            var go = new GameObject("Box", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = solid;
            img.type = Image.Type.Simple;
            img.color = c;
            img.raycastTarget = false;
            var rt = go.GetComponent<RectTransform>();
            if (stretch) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; }
            else Place(rt, x, y, w, h);
        }

        static void Section(Transform parent, TMP_FontAsset mono, float x, float y, float w, string text)
        {
            var t = Text(parent, mono, x, y, w, 22, text, 14, HudStyle.ChromeBright, bold: true);
            t.characterSpacing = 2;
        }

        static TextMeshProUGUI Text(Transform parent, TMP_FontAsset font, float x, float y, float w, float h, string text,
                                    float size, Color color, bool bold = false, bool wrap = false)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.richText = true;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.alignment = TextAlignmentOptions.TopLeft;
            t.raycastTarget = false;
            Place(t.rectTransform, x, y, w, h);
            return t;
        }
    }

    // A one-page PDF holding one JPEG, fitted on an A4 landscape page with a dark margin.
    public static class MinimalPdf
    {
        public static byte[] FromJpeg(byte[] jpeg, int width, int height, string title)
        {
            const float pw = 842f, ph = 595f;
            float scale = Mathf.Min(pw / width, ph / height);
            float w = width * scale, h = height * scale, x = (pw - w) / 2f, y = (ph - h) / 2f;
            string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            string content = $"q 0.016 0.024 0.043 rg 0 0 {F(pw)} {F(ph)} re f Q\nq {F(w)} 0 0 {F(h)} {F(x)} {F(y)} cm /Im0 Do Q\n";
            string safeTitle = new string(title.Where(c => c >= 32 && c < 127 && c != '(' && c != ')' && c != '\\').ToArray());

            var ms = new System.IO.MemoryStream();
            var offsets = new long[7];
            void W(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
            W("%PDF-1.4\n");
            offsets[1] = ms.Position; W("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            offsets[2] = ms.Position; W("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
            offsets[3] = ms.Position; W($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(pw)} {F(ph)}] " +
                                        "/Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n");
            offsets[4] = ms.Position;
            W($"4 0 obj\n<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB " +
              $"/BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            ms.Write(jpeg, 0, jpeg.Length);
            W("\nendstream\nendobj\n");
            offsets[5] = ms.Position; W($"5 0 obj\n<< /Length {content.Length} >>\nstream\n{content}endstream\nendobj\n");
            offsets[6] = ms.Position; W($"6 0 obj\n<< /Title ({safeTitle}) /Producer (CoolCairo v1.4) >>\nendobj\n");
            long xref = ms.Position;
            W("xref\n0 7\n0000000000 65535 f \n");
            for (int i = 1; i <= 6; i++) W($"{offsets[i]:0000000000} 00000 n \n");
            W($"trailer\n<< /Size 7 /Root 1 0 R /Info 6 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            return ms.ToArray();
        }
    }
}
