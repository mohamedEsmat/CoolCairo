using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace CoolCairo
{
    // What the presentation draws over the live scene: the slide pictures, and for live steps a
    // caption band with one big number and the colour key.
    public partial class ShowMode
    {
        static readonly Color Night = new Color(0.024f, 0.039f, 0.071f);   // the deck's background
        // Share of the live scene hidden behind a slide. High, because colours are blended in linear
        // light here: 0.96 looks like about 0.8 in a browser.
        const float SlideShade = 0.972f;
        const float BandHeight = 236f;

        Canvas _canvas;
        Image _shade, _blackout, _progress;
        RawImage _front, _backPic, _ramp;
        CanvasGroup _band, _pill;
        TextMeshProUGUI _title, _caption, _big, _bigLabel, _toast, _rampMin, _rampMax, _counter;
        RectTransform _key;
        readonly List<GameObject> _keyItems = new List<GameObject>();
        bool _slideUp;
        float _frontAlpha, _backAlpha, _veil, _toastUntil, _bandAlpha, _mouseMoved;
        Vector3 _lastMouse;
        TMP_FontAsset _titleFont, _bodyFont, _monoFont;
        Texture2D _rampTex;

        void BuildScreen()
        {
            _titleFont = ReadFont("title");
            _bodyFont = ReadFont("body");
            _monoFont = ReadFont("mono");

            var go = new GameObject("ShowCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            go.layer = LayerMask.NameToLayer("UI");
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 2000;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;   // the whole slide on any screen shape

            _shade = Fill("Shade", go.transform, Night);
            _backPic = Picture("SlideBack", go.transform);
            _front = Picture("SlideFront", go.transform);

            // Live steps: caption left, the number right, the colour key under the caption.
            var band = Panel("Band", go.transform, new Color(Night.r, Night.g, Night.b, 0.97f));
            band.anchorMin = Vector2.zero;
            band.anchorMax = new Vector2(1, 0);
            band.pivot = new Vector2(0.5f, 0);
            band.sizeDelta = new Vector2(0, BandHeight);
            _band = band.gameObject.AddComponent<CanvasGroup>();
            var line = Panel("Line", band, HudStyle.Accent);
            line.anchorMin = new Vector2(0, 1);
            line.anchorMax = Vector2.one;
            line.sizeDelta = new Vector2(0, 3);
            _title = Text("Title", band, _titleFont, 50, HudStyle.Text, new Vector2(80, -26), 1180, 62);
            _caption = Text("Caption", band, _bodyFont, 27, new Color(0.79f, 0.84f, 0.89f), new Vector2(80, -92), 1180, 80);
            _key = Panel("Key", band, Color.clear);
            _key.anchorMin = _key.anchorMax = _key.pivot = new Vector2(0, 1);
            _key.anchoredPosition = new Vector2(80, -184);
            _key.sizeDelta = new Vector2(1180, 30);
            _ramp = new GameObject("Ramp", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _ramp.transform.SetParent(_key, false);
            _ramp.raycastTarget = false;
            Place(_ramp.rectTransform, new Vector2(150, -5), 420, 18);
            _rampMin = Text("RampMin", _key, _monoFont, 20, HudStyle.Text, new Vector2(0, 0), 140, 28);
            _rampMin.alignment = TextAlignmentOptions.TopRight;
            _rampMax = Text("RampMax", _key, _monoFont, 20, HudStyle.Text, new Vector2(582, 0), 560, 28);
            _big = Text("Big", band, _titleFont, 112, HudStyle.Accent, Vector2.zero, 520, 128);
            _bigLabel = Text("BigLabel", band, _bodyFont, 26, new Color(0.79f, 0.84f, 0.89f), Vector2.zero, 520, 66);
            foreach (var (t, y) in new[] { (_big, -20f), (_bigLabel, -150f) })
            {
                var rt = t.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.one;
                rt.anchoredPosition = new Vector2(-80, y);
                t.alignment = TextAlignmentOptions.TopRight;
            }
            _big.textWrappingMode = TextWrappingModes.NoWrap;

            // Progress along the top edge, and the step number, both quiet.
            _progress = Panel("Progress", go.transform, HudStyle.Accent).GetComponent<Image>();
            var prt = _progress.rectTransform;
            prt.anchorMin = new Vector2(0, 1);
            prt.anchorMax = Vector2.one;
            prt.pivot = new Vector2(0, 1);
            prt.sizeDelta = new Vector2(0, 5);
            _counter = Text("Counter", go.transform, _monoFont, 20, HudStyle.Muted, Vector2.zero, 200, 26);
            Corner(_counter, new Vector2(-40, -24));
            _toast = Text("Toast", go.transform, _monoFont, 24, HudStyle.Accent, Vector2.zero, 900, 32);
            Corner(_toast, new Vector2(-40, -54));

            // While the app is handed over: one small reminder.
            var pill = Panel("Pill", go.transform, new Color(Night.r, Night.g, Night.b, 0.97f));
            pill.anchorMin = pill.anchorMax = pill.pivot = new Vector2(0.5f, 1);
            pill.anchoredPosition = new Vector2(0, -8);
            pill.sizeDelta = new Vector2(430, 34);
            _pill = pill.gameObject.AddComponent<CanvasGroup>();
            var pt = Text("PillText", pill, _monoFont, 17, HudStyle.Accent, Vector2.zero, 430, 34);
            pt.text = "LIVE APP  ·  TAB: BACK TO THE SLIDES";
            pt.alignment = TextAlignmentOptions.Center;

            _blackout = Fill("Black", go.transform, Color.black);
            SetAlpha(_blackout, 0f);
            _band.alpha = _pill.alpha = 0f;
        }

        // The deck's fonts travel with the slides; without them, TextMesh Pro's own.
        TMP_FontAsset ReadFont(string name)
        {
            string path = Path.Combine(_folder, "fonts", name + ".ttf");
            var fallback = TMP_Settings.defaultFontAsset;
            if (!File.Exists(path)) return fallback;
            var font = TMP_FontAsset.CreateFontAsset(path, 0, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
            if (font == null) { Debug.LogWarning($"[Show] font {name} could not be read"); return fallback; }
            font.fallbackFontAssetTable = new List<TMP_FontAsset> { fallback };
            return font;
        }

        // ---------- every frame ----------

        void AnimateScreen()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);   // a slow frame while loading must not skip a fade
            bool loading = _presenting && !_flying && !(_ready && Stage() == Now.stage);
            _frontAlpha = Mathf.MoveTowards(_frontAlpha, _slideUp ? 1f : 0f, dt / (_slideUp ? 0.45f : 0.3f));
            _backAlpha = _slideUp ? Mathf.Min(_backAlpha, 1f - _frontAlpha) : Mathf.MoveTowards(_backAlpha, 0f, dt / 0.3f);
            float e = 1f - Mathf.Pow(1f - _frontAlpha, 3f);
            _front.color = new Color(1, 1, 1, e);
            _front.enabled = _front.texture != null && e > 0f;
            _front.rectTransform.anchoredPosition = new Vector2(0, _slideUp ? (1f - e) * -26f : 0f);
            _backPic.color = new Color(1, 1, 1, _backAlpha);
            _backPic.enabled = _backPic.texture != null && _backAlpha > 0f;

            // The shade: full while the place behind is changing, then the scene shows through.
            float shade = !_presenting ? 0f : loading || _veil >= 1f && !_ready ? 1f : Now.Live ? 0f : SlideShade;
            if (loading && _flying) shade = 0f;
            _veil = shade >= 1f ? Mathf.MoveTowards(_veil, 1f, dt / 0.25f) : Mathf.MoveTowards(_veil, shade, dt / (shade > _veil ? 0.35f : 0.8f));
            SetAlpha(_shade, _flying ? 0f : _veil);

            bool bandUp = _presenting && Now.Live && _applied && _title.text.Length > 0;
            _bandAlpha = Mathf.MoveTowards(_bandAlpha, bandUp ? 1f : 0f, dt / 0.35f);
            _band.alpha = _bandAlpha;
            ((RectTransform)_band.transform).anchoredPosition = new Vector2(0, -60f * Mathf.Pow(1f - _bandAlpha, 2f));

            _pill.alpha = _presenting ? 0f : 1f;
            _progress.enabled = _counter.enabled = _presenting && !_flying;
            _progress.rectTransform.anchorMax = new Vector2((_index + 1f) / _steps.Length, 1f);
            _counter.text = $"{_index + 1} / {_steps.Length}";
            _toast.alpha = Mathf.Clamp01(_toastUntil - Time.unscaledTime);
            SetAlpha(_blackout, Mathf.MoveTowards(_blackout.color.a, _black && _presenting ? 1f : 0f, dt / 0.3f));

            // The pointer goes away when it rests.
            if ((Input.mousePosition - _lastMouse).sqrMagnitude > 1f) _mouseMoved = Time.unscaledTime;
            _lastMouse = Input.mousePosition;
            if (_presenting) Cursor.visible = Time.unscaledTime - _mouseMoved < 2f && _mouseMoved > 0f;
        }

        void Say(string text)
        {
            _toast.text = text;
            _toastUntil = Time.unscaledTime + 3f;
        }

        // ---------- the colour key ----------

        void ClearKey()
        {
            foreach (var g in _keyItems) Destroy(g);
            _keyItems.Clear();
            _ramp.enabled = false;
            _rampMin.text = _rampMax.text = "";
        }

        void KeyRamp(string min, string max, System.Func<float, Color> colour)
        {
            ClearKey();
            if (_rampTex == null) _rampTex = new Texture2D(128, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < 128; x++) _rampTex.SetPixel(x, 0, colour(x / 127f));
            _rampTex.Apply();
            _ramp.texture = _rampTex;
            _ramp.enabled = true;
            _rampMin.text = min;
            _rampMax.text = max;
            // As wide as its words, so the ramp starts where the caption starts.
            float w = _rampMin.GetPreferredValues(min).x;
            Place(_rampMin.rectTransform, Vector2.zero, w + 4, 28);
            Place(_ramp.rectTransform, new Vector2(w + 16, -5), 420, 18);
            Place(_rampMax.rectTransform, new Vector2(w + 448, 0), 560, 28);
        }

        void KeySwatches(IEnumerable<(string label, Color color)> items)
        {
            ClearKey();
            float x = 0f;
            foreach (var (label, color) in items)
            {
                var box = Panel("KeyBox", _key, color);
                Place(box, new Vector2(x, -4), 20, 20);
                var t = Text("KeyText", _key, _bodyFont, 22, HudStyle.Text, new Vector2(x + 28, 1), 400, 30);
                t.text = label;
                t.textWrappingMode = TextWrappingModes.NoWrap;
                float w = t.GetPreferredValues(label).x;
                x += 28 + w + 30;
                _keyItems.Add(box.gameObject);
                _keyItems.Add(t.gameObject);
            }
        }

        // ---------- building blocks ----------

        static void SetAlpha(Image i, float a)
        {
            var c = i.color;
            c.a = a;
            i.color = c;
            i.enabled = a > 0.001f;
        }

        static void Corner(TextMeshProUGUI t, Vector2 at)
        {
            var rt = t.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.one;
            rt.anchoredPosition = at;
            t.alignment = TextAlignmentOptions.TopRight;
        }

        static void Place(RectTransform rt, Vector2 at, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = at;
            rt.sizeDelta = new Vector2(w, h);
        }

        static RectTransform Panel(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var i = go.GetComponent<Image>();
            i.color = color;
            i.raycastTarget = false;
            return i.rectTransform;
        }

        static Image Fill(string name, Transform parent, Color color)
        {
            var rt = Panel(name, parent, color);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt.GetComponent<Image>();
        }

        static RawImage Picture(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(parent, false);
            var i = go.GetComponent<RawImage>();
            i.raycastTarget = false;
            i.enabled = false;
            i.rectTransform.sizeDelta = new Vector2(1920, 1080);
            return i;
        }

        static TextMeshProUGUI Text(string name, Transform parent, TMP_FontAsset font, float size, Color color, Vector2 at, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color;
            t.richText = true;
            t.raycastTarget = false;
            t.alignment = TextAlignmentOptions.TopLeft;
            t.text = "";
            Place(t.rectTransform, at, w, h);
            return t;
        }
    }
}
