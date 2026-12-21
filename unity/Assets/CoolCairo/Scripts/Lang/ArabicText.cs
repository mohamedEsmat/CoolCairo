using System.Collections.Generic;
using System.Text;

namespace CoolCairo
{
    // Arabic text for Unity's two text systems, which neither join Arabic letters nor order
    // right-to-left text by themselves. Two steps, both on plain strings:
    //  1. Shape: every Arabic letter becomes its joined form (isolated, final, initial or
    //     medial) from the Unicode presentation forms, and lam + alef become one ligature.
    //     The fonts we ship (Noto Sans Arabic) have all these forms.
    //  2. Order: a compact Unicode bidirectional algorithm (UAX #9 rules W1–W7, N1–N2,
    //     I1–I2, L1, L2, L4; no explicit embeddings or isolates) keeps numbers and Latin
    //     words readable inside right-to-left sentences, and mirrors brackets.
    // Rich-text tags (<color>, <b>, <size> ...) are kept and stay correctly nested.
    //
    // ForTmp: for TextMesh Pro in its right-to-left mode, which lays a line out from the
    //   right in logical order and wraps lines itself: only the left-to-right runs (numbers,
    //   Latin) are pre-reversed here.
    // ForLines: for IMGUI, which has no right-to-left mode: each given line comes back fully
    //   in visual order.
    public static class ArabicText
    {
        // ---------- letters ----------

        // Presentation forms per letter: isolated, final, initial, medial (0 = none).
        static char[] Four(int iso) => new[] { (char)iso, (char)(iso + 1), (char)(iso + 2), (char)(iso + 3) };
        static char[] Two(int iso) => new[] { (char)iso, (char)(iso + 1), '\0', '\0' };

        static readonly Dictionary<char, char[]> Forms = new Dictionary<char, char[]>
        {
            ['\u0621'] = new[] { '\uFE80', '\0', '\0', '\0' },   // hamza: never joins
            ['\u0622'] = Two(0xFE81), ['\u0623'] = Two(0xFE83), ['\u0624'] = Two(0xFE85),
            ['\u0625'] = Two(0xFE87), ['\u0626'] = Four(0xFE89), ['\u0627'] = Two(0xFE8D),
            ['\u0628'] = Four(0xFE8F), ['\u0629'] = Two(0xFE93), ['\u062A'] = Four(0xFE95),
            ['\u062B'] = Four(0xFE99), ['\u062C'] = Four(0xFE9D), ['\u062D'] = Four(0xFEA1),
            ['\u062E'] = Four(0xFEA5), ['\u062F'] = Two(0xFEA9), ['\u0630'] = Two(0xFEAB),
            ['\u0631'] = Two(0xFEAD), ['\u0632'] = Two(0xFEAF), ['\u0633'] = Four(0xFEB1),
            ['\u0634'] = Four(0xFEB5), ['\u0635'] = Four(0xFEB9), ['\u0636'] = Four(0xFEBD),
            ['\u0637'] = Four(0xFEC1), ['\u0638'] = Four(0xFEC5), ['\u0639'] = Four(0xFEC9),
            ['\u063A'] = Four(0xFECD), ['\u0641'] = Four(0xFED1), ['\u0642'] = Four(0xFED5),
            ['\u0643'] = Four(0xFED9), ['\u0644'] = Four(0xFEDD), ['\u0645'] = Four(0xFEE1),
            ['\u0646'] = Four(0xFEE5), ['\u0647'] = Four(0xFEE9), ['\u0648'] = Two(0xFEED),
            ['\u0649'] = Two(0xFEEF), ['\u064A'] = Four(0xFEF1),
            // A few letters for foreign names (V, P, G, Ch).
            ['\u0671'] = Two(0xFB50), ['\u067E'] = Four(0xFB56), ['\u0686'] = Four(0xFB7A),
            ['\u0698'] = Two(0xFB8A), ['\u06A4'] = Four(0xFB6A), ['\u06A9'] = Four(0xFB8E),
            ['\u06AF'] = Four(0xFB92), ['\u06CC'] = Four(0xFBFC),
        };

        // Lam + alef: isolated and final ligature.
        static readonly Dictionary<char, (char iso, char fin)> LamAlef = new Dictionary<char, (char, char)>
        {
            ['\u0622'] = ('\uFEF5', '\uFEF6'), ['\u0623'] = ('\uFEF7', '\uFEF8'),
            ['\u0625'] = ('\uFEF9', '\uFEFA'), ['\u0627'] = ('\uFEFB', '\uFEFC'),
        };

        static bool IsMark(char c) =>
            (c >= '\u0610' && c <= '\u061A') || (c >= '\u064B' && c <= '\u065F') || c == '\u0670' ||
            (c >= '\u06D6' && c <= '\u06DC') || (c >= '\u06DF' && c <= '\u06E4') ||
            c == '\u06E7' || c == '\u06E8' || (c >= '\u06EA' && c <= '\u06ED');

        // Joins the letter after it (dual-joining letters, tatweel, zero-width joiner).
        static bool JoinsNext(char c) =>
            c == '\u0640' || c == '\u200D' || (Forms.TryGetValue(c, out var f) && f[2] != '\0');

        // Joins the letter before it.
        static bool JoinsPrevious(char c) =>
            c == '\u0640' || c == '\u200D' || (Forms.TryGetValue(c, out var f) && f[1] != '\0');

        public static bool HasArabic(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
                if ((c >= '\u0600' && c <= '\u06FF') || (c >= '\u0750' && c <= '\u077F') ||
                    (c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF')) return true;
            return false;
        }

        // ---------- tokens: characters and rich-text tags ----------

        struct Tok
        {
            public string Tag;       // null for a character
            public char Ch;
            public string Name;      // tag name, lower case
            public bool Closing, Standalone;
        }

        static readonly HashSet<string> PairedTags = new HashSet<string>
        {
            "b", "i", "u", "s", "color", "size", "alpha", "mark", "font", "font-weight", "voffset", "cspace",
            "mspace", "indent", "line-indent", "line-height", "margin", "margin-left", "margin-right",
            "lowercase", "uppercase", "allcaps", "smallcaps", "sup", "sub", "link", "nobr", "style",
            "rotate", "gradient", "width", "align", "material",
        };
        static readonly HashSet<string> SingleTags = new HashSet<string> { "br", "sprite", "space", "pos", "page" };

        static List<Tok> Tokenize(string s)
        {
            var toks = new List<Tok>(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '<' && TryTag(s, i, out int end, out var tag)) { toks.Add(tag); i = end; continue; }
                toks.Add(new Tok { Ch = s[i] });
            }
            return toks;
        }

        static bool TryTag(string s, int i, out int end, out Tok tag)
        {
            tag = default;
            end = s.IndexOf('>', i + 1);
            if (end < 0) return false;
            int lt = s.IndexOf('<', i + 1);
            if (lt >= 0 && lt < end) return false;
            string inner = s.Substring(i + 1, end - i - 1);
            if (inner.Length == 0) return false;
            bool closing = inner[0] == '/';
            string body = closing ? inner.Substring(1) : inner;
            string name;
            if (body.StartsWith("#")) name = "color";
            else
            {
                int stop = body.IndexOfAny(new[] { '=', ' ' });
                name = (stop < 0 ? body : body.Substring(0, stop)).Trim().ToLowerInvariant();
            }
            bool single = SingleTags.Contains(name);
            if (!single && !PairedTags.Contains(name)) return false;
            tag = new Tok { Tag = s.Substring(i, end - i + 1), Name = name, Closing = closing, Standalone = single };
            return true;
        }

        // ---------- shaping ----------

        // Joined forms for every Arabic letter; tags and marks are see-through for joining.
        static void Shape(List<Tok> toks)
        {
            var idx = new List<int>();
            for (int i = 0; i < toks.Count; i++)
                if (toks[i].Tag == null && !IsMark(toks[i].Ch)) idx.Add(i);
            int n = idx.Count;
            var c = new char[n];
            for (int k = 0; k < n; k++) c[k] = toks[idx[k]].Ch;
            var drop = new bool[n];
            var outc = (char[])c.Clone();

            for (int k = 0; k < n; k++)
            {
                if (drop[k] || !Forms.TryGetValue(c[k], out var f)) continue;
                bool joinPrev = k > 0 && !drop[k - 1] && JoinsNext(c[k - 1]) && f[1] != '\0';
                // A lam-alef ligature never joins the letter after it.
                if (k > 0 && drop[k - 1]) joinPrev = false;
                if (c[k] == '\u0644' && k + 1 < n && LamAlef.TryGetValue(c[k + 1], out var la))
                {
                    outc[k] = joinPrev ? la.fin : la.iso;
                    drop[k + 1] = true;
                    continue;
                }
                bool joinNext = k + 1 < n && f[2] != '\0' && JoinsPrevious(c[k + 1]);
                char form = joinPrev && joinNext ? f[3] : joinPrev ? f[1] : joinNext ? f[2] : f[0];
                outc[k] = form != '\0' ? form : f[0];
            }

            for (int k = n - 1; k >= 0; k--)
            {
                if (drop[k]) { toks.RemoveAt(idx[k]); continue; }
                var t = toks[idx[k]];
                t.Ch = outc[k];
                toks[idx[k]] = t;
            }
        }

        // ---------- bidirectional types and levels ----------

        enum BT : byte { L, R, AL, EN, ES, ET, AN, CS, NSM, BN, B, S, WS, ON }

        static BT Classify(char c)
        {
            if (c == '\t') return BT.S;
            if (c == ' ' || c == '\u2009' || c == '\u2002' || c == '\u2003' || c == '\u3000') return BT.WS;
            if (c >= '0' && c <= '9') return BT.EN;
            if (c == '\u00B2' || c == '\u00B3' || c == '\u00B9' || (c >= '\u2070' && c <= '\u2079') ||
                (c >= '\u06F0' && c <= '\u06F9')) return BT.EN;
            if (c == '+' || c == '-' || c == '\u2212' || c == '\u207A' || c == '\u207B') return BT.ES;
            if (c == '#' || c == '$' || c == '%' || c == '\u00B0' || c == '\u00B1' || c == '\u2030' ||
                c == '\u2031' || c == '\u00A2' || c == '\u00A3' || c == '\u00A5' || c == '\u20AC' ||
                c == '\u066A' || (c >= '\u2032' && c <= '\u2034')) return BT.ET;
            if (c == ',' || c == '.' || c == '/' || c == ':' || c == '\u00A0' || c == '\u060C' || c == '\u202F') return BT.CS;
            if ((c >= '\u0660' && c <= '\u0669') || c == '\u066B' || c == '\u066C') return BT.AN;
            if (IsMark(c)) return BT.NSM;
            if ((c >= '\u0600' && c <= '\u06FF') || (c >= '\u0750' && c <= '\u077F') || (c >= '\u08A0' && c <= '\u08FF') ||
                (c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFE')) return BT.AL;
            if (c >= '\u0590' && c <= '\u05FF') return BT.R;
            if (c == '\u200F') return BT.R;
            if (c == '\u200E') return BT.L;
            if (c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF') return BT.BN;
            if (char.IsLetter(c)) return BT.L;
            return BT.ON;
        }

        static bool Neutral(BT t) => t == BT.WS || t == BT.ON || t == BT.S || t == BT.B || t == BT.BN;

        // Embedding levels for one line, paragraph level 0 (left-to-right) or 1 (right-to-left).
        static int[] Levels(char[] ch, int para)
        {
            int n = ch.Length;
            var orig = new BT[n];
            var t = new BT[n];
            for (int i = 0; i < n; i++) orig[i] = t[i] = Classify(ch[i]);
            BT sos = para == 1 ? BT.R : BT.L;

            // W1: marks take the type before them.
            for (int i = 0; i < n; i++) if (t[i] == BT.NSM) t[i] = i == 0 ? sos : t[i - 1];
            // W2: European digits after Arabic letters are Arabic numbers.
            BT strong = sos;
            for (int i = 0; i < n; i++)
            {
                if (t[i] == BT.L || t[i] == BT.R || t[i] == BT.AL) strong = t[i];
                else if (t[i] == BT.EN && strong == BT.AL) t[i] = BT.AN;
            }
            // W3
            for (int i = 0; i < n; i++) if (t[i] == BT.AL) t[i] = BT.R;
            // Not in UAX #9: a sign that starts a number (−4.4, +2) stays in front of it, as in
            // English, instead of moving to its other side in right-to-left text.
            for (int i = 0; i < n - 1; i++)
                if (t[i] == BT.ES && (t[i + 1] == BT.EN || t[i + 1] == BT.AN) &&
                    (i == 0 || t[i - 1] == BT.WS || t[i - 1] == BT.ON || t[i - 1] == BT.S || t[i - 1] == BT.B))
                    t[i] = t[i + 1];
            // W4: one separator between two numbers of the same kind joins them.
            for (int i = 1; i < n - 1; i++)
            {
                if (t[i] == BT.ES && t[i - 1] == BT.EN && t[i + 1] == BT.EN) t[i] = BT.EN;
                else if (t[i] == BT.CS && t[i - 1] == BT.EN && t[i + 1] == BT.EN) t[i] = BT.EN;
                else if (t[i] == BT.CS && t[i - 1] == BT.AN && t[i + 1] == BT.AN) t[i] = BT.AN;
            }
            // W5: % ° etc. next to European numbers belong to them.
            for (int i = 0; i < n; i++)
            {
                if (t[i] != BT.ET) continue;
                int j = i;
                while (j < n && t[j] == BT.ET) j++;
                bool nextToEn = (i > 0 && t[i - 1] == BT.EN) || (j < n && t[j] == BT.EN);
                if (nextToEn) for (int k = i; k < j; k++) t[k] = BT.EN;
                i = j - 1;
            }
            // W6
            for (int i = 0; i < n; i++) if (t[i] == BT.ES || t[i] == BT.ET || t[i] == BT.CS) t[i] = BT.ON;
            // W7: European numbers after Latin text are left-to-right like it.
            strong = sos;
            for (int i = 0; i < n; i++)
            {
                if (t[i] == BT.L || t[i] == BT.R) strong = t[i];
                else if (t[i] == BT.EN && strong == BT.L) t[i] = BT.L;
            }
            // N1, N2: spaces and punctuation take the direction around them, else the paragraph's.
            BT embed = para == 1 ? BT.R : BT.L;
            for (int i = 0; i < n; i++)
            {
                if (!Neutral(t[i])) continue;
                int j = i;
                while (j < n && Neutral(t[j])) j++;
                BT before = i == 0 ? sos : StrongOf(t[i - 1]);
                BT after = j == n ? sos : StrongOf(t[j]);
                BT dir = before == after ? before : embed;
                for (int k = i; k < j; k++) t[k] = dir;
                i = j - 1;
            }
            // I1, I2
            var lev = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (para == 0) lev[i] = t[i] == BT.R ? 1 : t[i] == BT.L ? 0 : 2;
                else lev[i] = t[i] == BT.R ? 1 : 2;
            }
            // L1: spaces at the end of the line go to the paragraph level.
            for (int i = n - 1; i >= 0 && (orig[i] == BT.WS || orig[i] == BT.S || orig[i] == BT.BN); i--) lev[i] = para;
            return lev;
        }

        static BT StrongOf(BT t) => t == BT.L ? BT.L : BT.R;   // R, EN and AN count as right-to-left (N1)

        static char Mirror(char c)
        {
            switch (c)
            {
                case '(': return ')';
                case ')': return '(';
                case '[': return ']';
                case ']': return '[';
                case '{': return '}';
                case '}': return '{';
                // Not mirrored in Unicode, but "45.9 → 41.5" must point from the first value
                // to the second when read right to left.
                case '\u2192': return '\u2190';
                case '\u2190': return '\u2192';
                case '\u00AB': return '\u00BB';
                case '\u00BB': return '\u00AB';
                case '\u2039': return '\u203A';
                case '\u203A': return '\u2039';
                default: return c;
            }
        }

        // ---------- output ----------

        // Open tags in force at each character, so reordered text can be re-tagged.
        sealed class Stacks
        {
            public readonly List<List<string>> PerChar = new List<List<string>>();
            public List<string> End;
        }

        static Stacks TagStacks(List<Tok> toks, List<string> start)
        {
            var st = new Stacks();
            var cur = start;
            foreach (var t in toks)
            {
                if (t.Tag == null || t.Standalone) { st.PerChar.Add(cur); continue; }
                var next = new List<string>(cur);
                if (!t.Closing) next.Add(t.Tag);
                else
                {
                    for (int k = next.Count - 1; k >= 0; k--)
                        if (NameOf(next[k]) == t.Name) { next.RemoveAt(k); break; }
                }
                cur = next;
            }
            st.End = cur;
            return st;
        }

        static string NameOf(string openTag)
        {
            string body = openTag.Substring(1, openTag.Length - 2);
            if (body.StartsWith("#")) return "color";
            int stop = body.IndexOfAny(new[] { '=', ' ' });
            return (stop < 0 ? body : body.Substring(0, stop)).Trim().ToLowerInvariant();
        }

        static void Transition(StringBuilder sb, ref List<string> cur, List<string> to)
        {
            if (ReferenceEquals(cur, to)) return;
            int p = 0;
            while (p < cur.Count && p < to.Count && cur[p] == to[p]) p++;
            for (int k = cur.Count - 1; k >= p; k--)
            {
                string name = NameOf(cur[k]);
                // TextMesh Pro has no </alpha>: full opacity ends an <alpha=...> instead.
                if (name == "alpha") sb.Append("<alpha=#FF>");
                else sb.Append("</").Append(name).Append('>');
            }
            for (int k = p; k < to.Count; k++) sb.Append(to[k]);
            cur = to;
        }

        // Character tokens (and standalone tags) of a token list, i.e. what bidi orders.
        static List<int> Units(List<Tok> toks, int from, int to)
        {
            var u = new List<int>();
            for (int i = from; i < to; i++) if (toks[i].Tag == null || toks[i].Standalone) u.Add(i);
            return u;
        }

        static char UnitChar(Tok t) => t.Tag == null ? t.Ch : '\uFFFC';   // standalone tag: a neutral object

        static readonly Dictionary<string, (string text, bool rtl)> s_tmpCache = new Dictionary<string, (string, bool)>();

        // For TextMesh Pro in right-to-left mode. rtl = false: the text has no Arabic and is
        // returned unchanged, for the normal left-to-right mode.
        public static (string text, bool rtl) ForTmp(string s)
        {
            if (!HasArabic(s)) return (s, false);
            lock (s_tmpCache)
            {
                if (s_tmpCache.TryGetValue(s, out var hit)) return hit;
                if (s_tmpCache.Count > 4000) s_tmpCache.Clear();
                var r = (BuildTmp(s), true);
                s_tmpCache[s] = r;
                return r;
            }
        }

        static string BuildTmp(string s)
        {
            var toks = Tokenize(s);
            Shape(toks);
            var stacks = TagStacks(toks, new List<string>());
            // Stack before each token, to know what is open where a run starts and ends.
            var sb = new StringBuilder(s.Length + 16);
            var cur = new List<string>();
            int unit = 0;   // index into stacks.PerChar, counting units in token order
            var unitOfTok = new int[toks.Count];
            for (int i = 0; i < toks.Count; i++) unitOfTok[i] = toks[i].Tag == null || toks[i].Standalone ? unit++ : -1;

            int lineStart = 0;
            for (int i = 0; i <= toks.Count; i++)
            {
                bool lineEnd = i == toks.Count || (toks[i].Tag == null && toks[i].Ch == '\n') ||
                               (toks[i].Tag != null && toks[i].Name == "br");
                if (!lineEnd) continue;
                EmitTmpLine(toks, lineStart, i, stacks, unitOfTok, sb, ref cur);
                if (i < toks.Count)
                {
                    if (toks[i].Tag == null) { Transition(sb, ref cur, stacks.PerChar[unitOfTok[i]]); sb.Append('\n'); }
                    else sb.Append(toks[i].Tag);
                }
                lineStart = i + 1;
            }
            Transition(sb, ref cur, stacks.End);
            return sb.ToString();
        }

        static void EmitTmpLine(List<Tok> toks, int from, int to, Stacks stacks, int[] unitOfTok,
                                StringBuilder sb, ref List<string> cur)
        {
            var units = Units(toks, from, to);
            int n = units.Count;
            var ch = new char[n];
            for (int k = 0; k < n; k++) ch[k] = UnitChar(toks[units[k]]);
            var lev = Levels(ch, 1);

            // Logical order, but each left-to-right run (level 2) reversed: TextMesh Pro then
            // lays everything out from the right, which turns these runs the right way round.
            var order = new List<int>(n);
            for (int k = 0; k < n; k++)
            {
                if (lev[k] < 2) { order.Add(k); continue; }
                int j = k;
                while (j < n && lev[j] >= 2) j++;
                for (int m = j - 1; m >= k; m--) order.Add(m);
                k = j - 1;
            }
            foreach (int k in order)
            {
                var t = toks[units[k]];
                Transition(sb, ref cur, stacks.PerChar[unitOfTok[units[k]]]);
                if (t.Tag != null) sb.Append(t.Tag);
                else sb.Append(lev[k] % 2 == 1 ? Mirror(t.Ch) : t.Ch);
            }
        }

        // ---------- IMGUI: fully visual lines ----------

        // Shaped text split into words with their widths measured by the caller, wrapped
        // greedily, each line returned in visual order. measure(null) is never called.
        public static string ForLines(string s, float width, System.Func<string, float> measure)
        {
            var toks = Tokenize(s);
            Shape(toks);
            bool rtl = HasArabic(s);
            int para = rtl ? 1 : 0;
            var stacks = TagStacks(toks, new List<string>());
            int unit = 0;
            var unitOfTok = new int[toks.Count];
            for (int i = 0; i < toks.Count; i++) unitOfTok[i] = toks[i].Tag == null || toks[i].Standalone ? unit++ : -1;

            var lines = new List<(int from, int to)>();
            int start = 0;
            for (int i = 0; i <= toks.Count; i++)
            {
                bool hard = i == toks.Count || (toks[i].Tag == null && toks[i].Ch == '\n') ||
                            (toks[i].Tag != null && toks[i].Name == "br");
                if (!hard) continue;
                Wrap(toks, start, i, width, measure, lines);
                start = i + 1;
            }

            var sb = new StringBuilder(s.Length + 32);
            for (int li = 0; li < lines.Count; li++)
            {
                if (li > 0) sb.Append('\n');
                var (from, to) = lines[li];
                var units = Units(toks, from, to);
                int n = units.Count;
                var ch = new char[n];
                for (int k = 0; k < n; k++) ch[k] = UnitChar(toks[units[k]]);
                var lev = Levels(ch, para);
                var order = new int[n];
                for (int k = 0; k < n; k++) order[k] = k;
                int max = 0, minOdd = int.MaxValue;
                foreach (int l in lev) { if (l > max) max = l; if (l % 2 == 1 && l < minOdd) minOdd = l; }
                for (int level = max; level >= minOdd && level >= 1; level--)
                {
                    for (int k = 0; k < n; k++)
                    {
                        if (lev[order[k]] < level) continue;
                        int j = k;
                        while (j < n && lev[order[j]] >= level) j++;
                        System.Array.Reverse(order, k, j - k);
                        k = j - 1;
                    }
                }
                var cur = new List<string>();
                foreach (int k in order)
                {
                    var t = toks[units[k]];
                    Transition(sb, ref cur, stacks.PerChar[unitOfTok[units[k]]]);
                    if (t.Tag != null) sb.Append(t.Tag);
                    else sb.Append(lev[k] % 2 == 1 ? Mirror(t.Ch) : t.Ch);
                }
                Transition(sb, ref cur, new List<string>());
            }
            return sb.ToString();
        }

        // Greedy word wrap on token ranges; widths come from the shaped words themselves.
        static void Wrap(List<Tok> toks, int from, int to, float width, System.Func<string, float> measure,
                         List<(int, int)> lines)
        {
            if (width <= 0f || measure == null) { lines.Add((from, to)); return; }
            float space = measure(" ");
            int lineFrom = from;
            float used = 0f;
            int i = from;
            while (i < to)
            {
                // One word: up to the next space.
                int j = i;
                var w = new StringBuilder();
                while (j < to && !(toks[j].Tag == null && toks[j].Ch == ' '))
                {
                    if (toks[j].Tag == null) w.Append(toks[j].Ch);
                    j++;
                }
                float ww = w.Length > 0 ? measure(w.ToString()) : 0f;
                float need = used > 0f ? used + space + ww : ww;
                if (used > 0f && need > width)
                {
                    lines.Add((lineFrom, i - 1));   // drop the space that ended the line
                    lineFrom = i;
                    used = ww;
                }
                else used = need;
                i = j + 1;
            }
            lines.Add((lineFrom, to));
        }
    }
}
