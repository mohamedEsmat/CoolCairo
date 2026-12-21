using System.Collections.Generic;
using UnityEngine;

namespace CoolCairo
{
    // Arabic for IMGUI (the globe screen), which can neither join Arabic letters, lay text out
    // right-to-left nor wrap it that way. In Arabic mode these wrap the text themselves (by
    // measuring the words), put each line in visual order (ArabicText.ForLines), align
    // left-aligned text to the right and use a font with Arabic letters. In English they are
    // GUI.Label and GUI.Button unchanged.
    //   ArabicGui.Label(rect, L.T("Choose a city"), style);
    //   if (ArabicGui.Button(rect, L.T("OPEN  ›"), style)) ...
    public static class ArabicGui
    {
        static readonly Dictionary<GUIStyle, GUIStyle> s_styles = new Dictionary<GUIStyle, GUIStyle>();
        static readonly Dictionary<(string, int, int, int), string> s_text = new Dictionary<(string, int, int, int), string>();
        static Font s_font;

        public static void Label(Rect r, string text, GUIStyle style)
        {
            if (!L.Arabic) { GUI.Label(r, text, style); return; }
            var st = Styled(style);
            GUI.Label(r, Visual(text, style, st, r.width), st);
        }

        public static bool Button(Rect r, string text, GUIStyle style)
        {
            if (!L.Arabic) return GUI.Button(r, text, style);
            var st = Styled(style);
            return GUI.Button(r, Visual(text, style, st, r.width), st);
        }

        // The text as it must be handed to IMGUI with Styled(style), for other GUI calls.
        public static string Text(string text, GUIStyle style, float width)
        {
            if (!L.Arabic) return text;
            return Visual(text, style, Styled(style), width);
        }

        // A copy of the style for Arabic: aligned right instead of left, a font with Arabic
        // letters, and no wrapping of its own (the lines come wrapped).
        public static GUIStyle Styled(GUIStyle style)
        {
            if (!L.Arabic || style == null) return style;
            if (s_styles.TryGetValue(style, out var st)) return st;
            st = new GUIStyle(style) { wordWrap = false };
            st.alignment = style.alignment switch
            {
                TextAnchor.UpperLeft => TextAnchor.UpperRight,
                TextAnchor.MiddleLeft => TextAnchor.MiddleRight,
                TextAnchor.LowerLeft => TextAnchor.LowerRight,
                _ => style.alignment,
            };
            var f = style.font != null ? style.font : GUI.skin.font;
            if (f == null || !f.HasCharacter('\uFE8D')) st.font = ArabicFont();
            s_styles[style] = st;
            return st;
        }

        static Font ArabicFont()
        {
            if (s_font == null)
                s_font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Tahoma", "Arial" }, 16);
            return s_font;
        }

        static string Visual(string text, GUIStyle original, GUIStyle st, float width)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (L.TryExact(text, out var tr)) text = tr;
            if (!ArabicText.HasArabic(text)) return text;
            float avail = original.wordWrap ? width - st.padding.horizontal : 0f;
            var key = (text, Mathf.RoundToInt(avail), st.fontSize, st.font != null ? st.font.GetInstanceID() : 0);
            if (s_text.TryGetValue(key, out var hit)) return hit;
            if (s_text.Count > 2000) s_text.Clear();
            var content = new GUIContent();
            string result = ArabicText.ForLines(text, avail, w =>
            {
                content.text = w;
                return st.CalcSize(content).x - st.padding.horizontal;
            });
            s_text[key] = result;
            return result;
        }
    }
}
