using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace CoolCairo
{
    // Arabic for every TextMesh Pro text, in Arabic mode only:
    //  - adds Noto Sans Arabic as a fallback font for all text;
    //  - gives each text a preprocessor that translates texts set in the scene, joins the
    //    letters and orders the line (ArabicText.ForTmp), and switches the text to
    //    right-to-left layout so TextMesh Pro wraps lines from the right;
    //  - texts aligned left are aligned right instead.
    // A small object checks every frame, before drawing, for texts created since.
    // In English nothing here runs.
    [DisallowMultipleComponent]
    public class ArabicTmp : MonoBehaviour, ITextPreprocessor
    {
        // TextMesh Pro reads this during the same layout pass that calls the preprocessor;
        // the public setter would ask for another layout pass from inside this one.
        static readonly FieldInfo s_rtl =
            typeof(TMP_Text).GetField("m_isRightToLeft", BindingFlags.NonPublic | BindingFlags.Instance);

        public static TMP_FontAsset ArabicFont { get; private set; }

        TMP_Text _text;

        public static void Boot()
        {
            AddFont();
            var go = new GameObject("ArabicText");
            DontDestroyOnLoad(go);
            go.AddComponent<Sweeper>();
        }

        static void AddFont()
        {
            if (ArabicFont != null) return;
            var font = Resources.Load<Font>("Lang/NotoSansArabic-Regular");
            if (font == null) { Debug.LogWarning("Arabic font missing"); return; }
            ArabicFont = TMP_FontAsset.CreateFontAsset(font, 56, 6, GlyphRenderMode.SDFAA, 2048, 2048,
                                                       AtlasPopulationMode.Dynamic, false);   // one large page: glyphs reached through <font> must not spill to a second
            // Noto Sans Arabic's own line box is far taller than the HUD fonts', so one-line
            // labels would overflow to "…". Use the default font's proportions instead.
            var def = TMP_Settings.defaultFontAsset;
            if (def != null && def.faceInfo.pointSize > 0)
            {
                var fi = ArabicFont.faceInfo;
                float k = fi.pointSize / def.faceInfo.pointSize;
                fi.lineHeight = def.faceInfo.lineHeight * k;
                fi.ascentLine = def.faceInfo.ascentLine * k;
                fi.descentLine = def.faceInfo.descentLine * k;
                ArabicFont.faceInfo = fi;
            }
            // Put every Arabic letter form in the atlas now: a glyph added while a text is being
            // drawn through <font> can be missing from that text until it changes.
            var sb = new System.Text.StringBuilder();
            for (int c = 0x0600; c <= 0x06FF; c++) sb.Append((char)c);
            for (int c = 0xFB50; c <= 0xFBFF; c++) sb.Append((char)c);
            for (int c = 0xFE70; c <= 0xFEFF; c++) sb.Append((char)c);
            sb.Append("0123456789 ");
            ArabicFont.TryAddCharacters(sb.ToString(), out _);
            ArabicFont.name = FontTagName;
            ArabicFont.hashCode = TMP_TextUtilities.GetHashCode(FontTagName);
            MaterialReferenceManager.AddFontAsset(ArabicFont);   // so <font=CoolCairoArabic> finds it
            if (TMP_Settings.fallbackFontAssets != null && !TMP_Settings.fallbackFontAssets.Contains(ArabicFont))
                TMP_Settings.fallbackFontAssets.Add(ArabicFont);
        }

        const string FontTagName = "CoolCairoArabic";

        // Runs of Arabic letters (with single spaces between words).
        static readonly System.Text.RegularExpressions.Regex s_arabicRun = new System.Text.RegularExpressions.Regex(
            "[\u0600-\u06FF\uFB50-\uFDFF\uFE70-\uFEFF]+(?: [\u0600-\u06FF\uFB50-\uFDFF\uFE70-\uFEFF]+)*");

        public static void Attach(TMP_Text t)
        {
            if (t == null || t.GetComponent<ArabicTmp>() != null) return;
            // Typing goes into an input field's own text: leave it as typed.
            var input = t.GetComponentInParent<TMP_InputField>();
            if (input != null && input.textComponent == t) return;
            t.gameObject.AddComponent<ArabicTmp>();
        }

        void Awake()
        {
            _text = GetComponent<TMP_Text>();
            if (_text == null) return;
            _text.textPreprocessor = this;
            // A text whose box still has Unity's starting size (200 x 50) has not been laid out yet;
            // wrapping a long note into it makes TextMesh Pro log a line-breaking error. Draw it
            // unwrapped this once: setting the wrapping back redraws it after the layout, same frame.
            var wrap = _text.textWrappingMode;
            bool early = wrap != TextWrappingModes.NoWrap && _text.rectTransform.rect.size == new Vector2(200f, 50f);
            if (early) _text.textWrappingMode = TextWrappingModes.NoWrap;
            _text.ForceMeshUpdate(true, true);
            if (early) _text.textWrappingMode = wrap;
        }

        public string PreprocessText(string text)
        {
            if (!L.Arabic || string.IsNullOrEmpty(text)) { SetRtl(false); return text; }
            if (L.TryExact(text, out var tr)) text = tr;
            var (shaped, rtl) = ArabicText.ForTmp(text);
            SetRtl(rtl);
            if (rtl && _text != null && _text.horizontalAlignment == HorizontalAlignmentOptions.Left)
                shaped = "<align=right>" + shaped;
            // Arabic letters always from Noto Sans Arabic: the HUD's monospaced font has Arabic
            // letters of its own, fixed-width, which do not join up.
            if (rtl && ArabicFont != null) shaped = s_arabicRun.Replace(shaped, "<font=" + FontTagName + ">$0</font>");
            // Letter spacing (used for the HUD's spaced-out titles) pulls joined Arabic letters
            // apart: cancel it for Arabic text. TMP adds <cspace> in em to characterSpacing / 100 em.
            if (rtl && _text != null && Mathf.Abs(_text.characterSpacing) > 0.01f)
                shaped = "<cspace=" + (-_text.characterSpacing / 100f).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "em>" + shaped;
            return shaped;
        }

        void SetRtl(bool rtl)
        {
            if (_text != null && s_rtl != null) s_rtl.SetValue(_text, rtl);
        }

        // Gives new texts their preprocessor before they are first drawn.
        sealed class Sweeper : MonoBehaviour
        {
            readonly System.Collections.Generic.HashSet<int> _seen = new System.Collections.Generic.HashSet<int>();

            void LateUpdate()
            {
                foreach (var t in FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (_seen.Add(t.GetInstanceID())) Attach(t);
            }
        }
    }
}
