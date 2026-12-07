using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // A small bar histogram built from UI images (app v1.5): block counts per value bin, today in
    // grey and, when given, with the plan in green on top. Used by the result-card drill-down and
    // the block filter.
    public class Histogram
    {
        public const int DefaultBins = 24;
        public readonly RectTransform Root;
        readonly List<(RectTransform before, RectTransform after)> _bars = new List<(RectTransform, RectTransform)>();
        RectTransform _band;
        public float Min { get; private set; }
        public float Max { get; private set; }
        public int[] CountsBefore { get; private set; } = new int[0];
        public int[] CountsAfter { get; private set; } = new int[0];

        static readonly Color BeforeColor = new Color(0.56f, 0.64f, 0.75f, 0.55f), KeptColor = new Color(0.31f, 0.84f, 1f, 0.95f);

        public Histogram(Transform parent, string name, float height, Sprite solid, int bins = DefaultBins)
        {
            Root = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            Root.SetParent(parent, false);
            var bg = Root.GetComponent<Image>();
            bg.sprite = solid;
            bg.color = new Color(1f, 1f, 1f, 0.04f);
            bg.raycastTarget = false;
            PlanDashboard.Fixed(Root.gameObject, -1, height);
            _band = Bar(Root, "Band", new Color(0.31f, 0.84f, 1f, 0.05f), solid);
            _band.gameObject.SetActive(false);
            for (int i = 0; i < bins; i++)
                _bars.Add((Bar(Root, "Before" + i, BeforeColor, solid),
                           Bar(Root, "After" + i, new Color(0.30f, 0.82f, 0.54f, 0.9f), solid)));
        }

        static RectTransform Bar(Transform parent, string name, Color c, Sprite solid)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = solid;
            img.color = c;
            img.raycastTarget = false;
            var rt = (RectTransform)go.transform;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        // Square-root bar heights, so a few blocks in the tail still show next to one tall bin.
        public bool RootScale;

        // Bins over [min, max] (from the values when not given); `after` may be null.
        public void Show(IList<float> before, IList<float> after = null, float? min = null, float? max = null)
        {
            int n = _bars.Count;
            var all = after == null ? before : before.Concat(after).ToList();
            Min = min ?? (all.Count > 0 ? all.Min() : 0f);
            Max = max ?? (all.Count > 0 ? all.Max() : 1f);
            if (Max - Min < 1e-4f) Max = Min + 1f;
            CountsBefore = Count(before, n);
            CountsAfter = after != null ? Count(after, n) : new int[n];
            int top = Mathf.Max(1, CountsBefore.Concat(CountsAfter).Max());
            for (int i = 0; i < n; i++)
            {
                float x0 = (float)i / n + 0.08f / n, x1 = (float)(i + 1) / n - 0.08f / n;
                Place(_bars[i].before, x0, x1, Height(CountsBefore[i], top));
                _bars[i].after.gameObject.SetActive(after != null);
                Place(_bars[i].after, x0 + 0.22f / n, x1 - 0.22f / n, Height(CountsAfter[i], top));
            }
        }

        float Height(int count, int top) => RootScale ? Mathf.Sqrt((float)count / top) : (float)count / top;

        int[] Count(IList<float> values, int n)
        {
            var c = new int[n];
            foreach (var v in values) c[Bin(v, n)]++;
            return c;
        }

        public int Bin(float v, int n = -1)
        {
            if (n < 0) n = _bars.Count;
            return Mathf.Clamp(Mathf.FloorToInt((v - Min) / (Max - Min) * n), 0, n - 1);
        }

        static void Place(RectTransform r, float x0, float x1, float h)
        {
            r.anchorMin = new Vector2(x0, 0f);
            r.anchorMax = new Vector2(x1, Mathf.Max(h, h > 0f ? 0.03f : 0f));
        }

        // A highlighted band (the filter's kept range), in value units; null hides it.
        public void Band(float? lo, float? hi)
        {
            bool on = lo.HasValue && hi.HasValue;
            _band.gameObject.SetActive(on);
            // Bars of kept bins light up; the others stay grey.
            int n = _bars.Count;
            for (int i = 0; i < n; i++)
            {
                float mid = Mathf.Lerp(Min, Max, (i + 0.5f) / n);
                bool kept = on && mid >= lo.Value && mid <= hi.Value;
                _bars[i].before.GetComponent<Image>().color = kept ? KeptColor : BeforeColor;
            }
            if (!on) return;
            _band.anchorMin = new Vector2(Mathf.InverseLerp(Min, Max, lo.Value), 0f);
            _band.anchorMax = new Vector2(Mathf.InverseLerp(Min, Max, hi.Value), 1f);
        }
    }
}
