using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace CoolCairo
{
    // One reply of the assistant: the text (TMP rich text), questions to offer next, and optionally
    // a block the reply is about (the panel offers to show it on the map).
    public class AssistantAnswer
    {
        public string Topic;
        public string Text;
        public string[] FollowUps = new string[0];
        public int Block = -1;
    }

    // The ASK panel's answers. No language model: the question is matched to a topic by keywords,
    // and the answer is filled from this district's data and the live plan (the same numbers the
    // HUD shows). A real offline model is a later step (docs/feature_ideas.md).
    // Questions may be English or Arabic; both keyword lists are always active.
    public class AssistantBrain
    {
        readonly DistrictView _district;
        readonly Func<int> _pinned, _hovered;
        readonly Func<PlanDashboard> _dash;

        public AssistantBrain(DistrictView district, Func<int> pinned = null, Func<int> hovered = null,
                              Func<PlanDashboard> dash = null)
        {
            _district = district;
            _pinned = pinned ?? (() => -1);
            _hovered = hovered ?? (() => -1);
            _dash = dash ?? (() => null);
        }

        DistrictData D => _district.Data;
        InterventionModel M => _district.Model;

        static readonly string[] MeasureNames = PlanSummary.MeasureNames;
        static readonly Intervention[] Kinds =
            { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement, Intervention.PocketPark };

        public static readonly string[] Starters =
        {
            L.T("About this district"), L.T("Where to act first?"),
            L.T("Which measure is best?"), L.T("How accurate is this?"),
        };

        // ---------- topics ----------

        // (topic, keywords). A keyword may be several words; each one found adds its word count to
        // the topic's score, so "cool roof" beats "roof". Ties go to the earlier topic.
        static readonly (string topic, string[] words)[] Topics =
        {
            ("whoami", new[] { "are you ai", "are you an ai", "who are you", "what are you", "are you real", "chatgpt", "language model", "llm", "are you a bot" }),
            ("thanks", new[] { "thanks", "thank you", "thx", "shukran", "great job", "nice" }),
            ("help", new[] { "help", "what can you", "what can i ask", "what do you know", "options", "commands" }),
            ("greet", new[] { "hi", "hello", "hey", "salam", "marhaba", "good morning", "good evening", "ahlan" }),
            ("howto_paint", new[] { "how do i paint", "paint", "draw", "brush", "erase", "how to apply", "apply a measure", "add trees", "place" }),
            ("howto_undo", new[] { "undo", "reset", "clear", "start over", "remove plan" }),
            ("howto_swipe", new[] { "swipe", "before after", "before and after", "side by side", "2 up", "flip" }),
            ("howto_export", new[] { "pdf", "export", "report", "csv", "download", "share", "print" }),
            ("howto_analyze", new[] { "another city", "new city", "other city", "analyze", "analyse", "search", "globe", "my city", "add a city" }),
            ("howto_views", new[] { "views", "view", "layers", "layer", "colour", "color", "legend", "map shows", "what am i looking at" }),
            ("howto_keys", new[] { "keys", "keyboard", "shortcuts", "controls", "camera", "rotate", "zoom", "move around" }),
            ("compare", new[] { "plan a", "plan b", "compare", "comparison", "versus", "vs", "saved plan", "save plan" }),
            ("cost", new[] { "cost", "price", "how much", "budget", "money", "expensive", "cheap", "usd", "dollar", "afford" }),
            ("best", new[] { "best", "most effective", "which measure", "what works", "strongest", "biggest effect", "recommend", "should i use", "rank the measures" }),
            ("measure_roof", new[] { "cool roof", "cool roofs", "roof coating", "white roof", "roof paint", "roofs", "roof" }),
            ("measure_trees", new[] { "tree", "trees", "street trees", "shade trees", "planting" }),
            ("measure_pavement", new[] { "cool pavement", "cool pavements", "pavement", "pavements", "asphalt", "road", "roads", "street coating" }),
            ("measure_shade", new[] { "shade canopy", "shade canopies", "canopies", "shade sail", "shade sails", "parking shade" }),
            ("measure_watering", new[] { "street watering", "watering", "sprinkling", "wet streets", "water the streets" }),
            ("measure_park", new[] { "park", "parks", "pocket park", "pocket parks", "green space", "greening" }),
            ("plan", new[] { "my plan", "current plan", "the plan", "plan", "result", "results", "what did", "how much cooler", "effect", "impact", "did it work" }),
            ("riskiest", new[] { "riskiest", "risk", "priority", "act first", "where should", "most exposed", "worst", "vulnerable", "focus", "target" }),
            ("coolest", new[] { "coolest", "coldest", "lowest temperature", "least hot", "cooler blocks" }),
            ("hottest", new[] { "hottest", "hot spot", "hotspot", "warmest", "highest temperature", "max temperature", "hot blocks", "hottest block" }),
            ("residents", new[] { "residents", "people", "population", "how many live", "inhabitants", "worldpop", "who lives" }),
            ("exposure", new[] { "heat exposure", "exposure", "person degree", "person degrees", "person c", "typical block", "reference" }),
            ("temperature", new[] { "temperature", "average", "mean", "how hot", "degrees", "lst", "celsius", "range" }),
            ("surface_air", new[] { "air temperature", "surface temperature", "surface vs air", "feels like", "air", "weather", "thermometer" }),
            ("accuracy", new[] { "accurate", "accuracy", "r2", "r squared", "error", "mae", "reliable", "trust", "confidence", "validated", "uncertainty", "how good", "how sure" }),
            ("sources", new[] { "data", "source", "sources", "satellite", "landsat", "sentinel", "where does", "come from", "scenes", "osm", "openstreetmap", "imagery" }),
            ("enmap", new[] { "enmap", "hyperspectral", "spectral", "spectra", "unmixing", "library" }),
            ("materials", new[] { "materials", "made of", "surfaces", "dark roof", "sand", "vegetation", "green cover", "built up", "buildings" }),
            ("growth", new[] { "growth", "grew", "urban growth", "expansion", "new buildings", "denser", "change over time" }),
            ("block", new[] { "this block", "pinned", "selected block", "block", "here", "this place", "this area" }),
            ("overview", new[] { "district", "this district", "about this district", "tell me about this district", "overview", "summary", "summarise", "summarize", "where am i", "what is this" }),
            ("app", new[] { "coolcairo", "cool cairo", "this app", "the app", "what does the app", "purpose", "who made" }),
        };

        // Arabic keywords per topic (formal Arabic and common Egyptian wording). They are folded like
        // the question (see Fold), so hamza forms, taa marbuta and alef maqsura need no variants. An
        // Arabic keyword also matches with a leading conjunction / preposition / article
        // ("الأشجار", "بالأسطح", "وللسكان") and a short trailing pronoun or tanween alef ("تقريرا").
        // Write a plural or verb form explicitly when it is a different word.
        static readonly Dictionary<string, string[]> ArabicWords = new Dictionary<string, string[]>
        {
            ["whoami"] = new[] { "من أنت", "ما أنت", "أنت مين", "إنت مين", "أنت إيه", "ذكاء اصطناعي", "الذكاء الاصطناعي", "روبوت", "بوت", "شات جي بي تي", "نموذج لغوي", "هل أنت حقيقي", "هل أنت إنسان" },
            ["thanks"] = new[] { "شكرا", "شكرا لك", "شكرا جزيلا", "متشكر", "متشكرين", "تسلم", "تسلم إيدك", "أحسنت", "ممتاز", "رائع", "جميل" },
            ["help"] = new[] { "مساعدة", "ساعدني", "ماذا يمكنني أن أسأل", "يمكنني أن أسأل", "ماذا أسأل", "أسأل عن إيه", "أسأل عن ماذا", "ماذا تعرف", "بتعرف إيه", "ماذا تستطيع", "ماذا يمكنك", "أوامر", "خيارات" },
            ["greet"] = new[] { "مرحبا", "أهلا", "أهلا وسهلا", "السلام عليكم", "سلام", "صباح الخير", "مساء الخير", "هاي", "هلا" },
            ["howto_paint"] = new[] { "كيف أرسم", "أرسم", "رسم", "نرسم", "فرشاة", "ممحاة", "أمحو", "كيف أطبق", "تطبيق إجراء", "أطبق إجراء", "أضيف إجراء", "أضيف أشجار", "كيف أضيف", "أضع" },
            ["howto_undo"] = new[] { "تراجع", "أتراجع", "نتراجع", "إعادة ضبط", "إعادة تعيين", "مسح", "امسح الخطة", "مسح الخطة", "ابدأ من جديد", "أبدأ من جديد", "من البداية", "إلغاء الخطة", "احذف الخطة", "حذف" },
            ["howto_swipe"] = new[] { "قبل بعد", "قبل وبعد", "قبل و بعد", "سحب الفاصل", "فاصل", "تبديل", "جنبا إلى جنب", "جنب بعض", "شاشتين", "مقارنة قبل" },
            ["howto_export"] = new[] { "تصدير", "أصدر", "نصدر", "تقرير", "تنزيل", "حفظ التقرير", "طباعة", "اطبع", "مشاركة", "شارك", "ملف" },
            ["howto_analyze"] = new[] { "مدينة أخرى", "مدينة جديدة", "مدينة ثانية", "مدن أخرى", "مدينتي", "إضافة مدينة", "أضيف مدينة", "مكان آخر", "تحليل", "حلل", "أحلل", "بحث", "ابحث", "الكرة الأرضية" },
            ["howto_views"] = new[] { "طبقة", "طبقات", "ألوان", "لون", "مفتاح الألوان", "دليل الألوان", "ماذا تعرض الخريطة", "ماذا تعني الألوان", "طرق العرض", "العروض", "ماذا أرى", "ما الذي أراه" },
            ["howto_keys"] = new[] { "مفاتيح", "لوحة المفاتيح", "اختصارات", "تحكم", "كاميرا", "تدوير", "أدير", "تكبير", "تصغير", "زوم", "تحريك", "أتحرك", "تنقل" },
            ["compare"] = new[] { "قارن", "أقارن", "مقارنة", "خطة a", "خطة b", "خطة أ", "خطة ب", "مقابل", "الخطط المحفوظة", "خطة محفوظة", "حفظ الخطة", "احفظ الخطة" },
            ["cost"] = new[] { "تكلفة", "تكاليف", "تكلف", "يكلف", "كم تكلف", "كم يكلف", "كم سعر", "سعر", "أسعار", "ثمن", "بكام", "كام", "ميزانية", "فلوس", "مال", "أموال", "دولار", "جنيه", "مكلف", "غالي", "رخيص" },
            ["best"] = new[] { "أفضل", "أحسن", "أنسب", "أقوى", "أكثر فعالية", "الأكثر فعالية", "أي إجراء", "ما الإجراء", "ماذا ينفع", "تنصح", "تنصحني", "توصي", "توصية", "ترتيب الإجراءات", "أكبر أثر", "أكبر تأثير" },
            ["measure_roof"] = new[] { "سطح بارد", "السطح البارد", "أسطح باردة", "الأسطح الباردة", "سطح أبيض", "أسطح بيضاء", "الأسطح البيضاء", "طلاء أبيض", "الطلاء الأبيض", "طلاء الأسطح", "دهان الأسطح", "طلاء الأسقف", "طلاء التبريد", "طلاء", "دهان", "أسطح", "سطوح", "سقف", "أسقف" },
            ["measure_trees"] = new[] { "شجر", "أشجار", "أشجار الشوارع", "أشجار الظل", "تشجير", "زراعة", "زراعة أشجار", "أزرع", "نزرع" },
            ["measure_pavement"] = new[] { "رصف بارد", "الرصف البارد", "رصف", "رصيف", "أرصفة", "أسفلت", "إسفلت", "طرق", "شارع", "طلاء الشوارع", "طلاء الطرق" },
            ["measure_shade"] = new[] { "مظلة", "مظلات", "مظلات الظل", "مظلات المواقف", "تظليل", "شراع الظل", "ظل المواقف" },
            ["measure_watering"] = new[] { "رش الشوارع", "رش", "رش المياه", "رش الماء", "رش الطرق", "ترطيب", "ترطيب الشوارع", "سقي الشوارع", "ري الشوارع", "تبليل" },
            ["measure_park"] = new[] { "حديقة", "حدائق", "حديقة صغيرة", "حدائق صغيرة", "الحدائق الصغيرة", "منتزه", "مساحة خضراء", "مساحات خضراء", "المساحات الخضراء", "تخضير" },
            ["plan"] = new[] { "خطتي", "خطتك", "خطتنا", "خطة", "الخطة الحالية", "نتيجة", "نتائج", "تأثير", "أثر", "ماذا تحقق", "تحقق", "ماذا فعلت", "هل نجحت", "كم أبرد", "كم برد", "فائدة" },
            ["riskiest"] = new[] { "أخطر", "خطر", "خطر الحرارة", "أكثر خطرا", "الأكثر خطرا", "أعلى خطرا", "الأعلى خطرا", "أولوية", "أولويات", "أين نبدأ", "أين أبدأ", "نبدأ", "أبدأ", "أولا", "أين نتدخل", "نتدخل", "أكثر عرضة", "الأكثر عرضة", "أسوأ", "أكثر تضررا", "نركز", "تركيز", "استهداف", "نستهدف" },
            ["coolest"] = new[] { "أبرد", "أقل حرارة", "الأقل حرارة", "أكثر برودة", "الأكثر برودة", "أدنى حرارة", "أدنى درجة", "برودة" },
            ["hottest"] = new[] { "أشد", "أشد حرارة", "الأشد حرارة", "أكثر حرارة", "الأكثر حرارة", "أحر", "أسخن", "أعلى حرارة", "أعلى درجة", "أعلى درجة حرارة", "بقعة ساخنة", "بقع ساخنة", "نقاط ساخنة", "مربعات ساخنة", "المربعات الساخنة" },
            ["residents"] = new[] { "سكان", "ساكن", "سكاني", "عدد السكان", "كم شخص", "كام واحد", "ناس", "أشخاص", "نسمة", "يعيش", "يعيشون", "يسكن", "يسكنون", "من يسكن", "من يعيش", "تعداد" },
            ["exposure"] = new[] { "تعرض", "التعرض للحرارة", "التعرض الحراري", "يتعرض", "يتعرضون", "شخص درجة", "شخص م", "المربع المعتاد", "مربع معتاد", "مرجع" },
            ["temperature"] = new[] { "حرارة", "درجة الحرارة", "درجات الحرارة", "درجة", "درجات", "كم درجة", "متوسط", "معدل", "مئوية", "حار", "سخونة", "حرارة الأسطح", "مدى الحرارة" },
            ["surface_air"] = new[] { "هواء", "حرارة الهواء", "درجة حرارة الهواء", "حرارة السطح", "درجة حرارة السطح", "السطح والهواء", "السطح أم الهواء", "سطح مقابل هواء", "طقس", "ترمومتر", "مقياس الحرارة", "جو", "الإحساس بالحرارة" },
            ["accuracy"] = new[] { "دقة", "دقيق", "دقيقة", "ما مدى دقة", "مدى الدقة", "خطأ", "أخطاء", "هامش الخطأ", "موثوق", "موثوقة", "موثوقية", "موثوقية البيانات", "ثقة", "أثق", "نثق", "متأكد", "يقين", "عدم اليقين", "صحيح" },
            ["sources"] = new[] { "بيانات", "مصدر", "مصادر", "مصدر البيانات", "قمر صناعي", "أقمار صناعية", "الأقمار الصناعية", "قمر", "أقمار", "لاندسات", "سنتينل", "من أين تأتي", "من أين جاءت", "صور الأقمار", "صور", "مشهد", "مشاهد", "أوبن ستريت ماب" },
            ["enmap"] = new[] { "إنماب", "فائق الطيفية", "فائقة الطيفية", "فائق الطيف", "طيفي", "طيفية", "طيف", "أطياف", "مكتبة طيفية", "فصل الطيف" },
            ["materials"] = new[] { "مواد", "مم تتكون", "تتكون", "يتكون", "مصنوع", "مصنوعة", "مكونات", "سطح داكن", "أسطح داكنة", "سطح فاتح", "أسطح فاتحة", "رمال", "رمل", "غطاء نباتي", "نباتات", "خضرة", "مباني", "مبان", "أرض جرداء" },
            ["growth"] = new[] { "نمو", "النمو العمراني", "نمو عمراني", "توسع", "توسع عمراني", "التوسع العمراني", "زحف عمراني", "مباني جديدة", "تغير", "تغير مع الوقت", "تغير عبر الزمن", "أكثف", "كثافة" },
            ["block"] = new[] { "هذا المربع", "المربع المثبت", "المربع المحدد", "المربع المختار", "مربع", "هنا", "هذا المكان", "هذه المنطقة", "هذه البقعة" },
            ["overview"] = new[] { "حي", "هذا الحي", "عن هذا الحي", "عن الحي", "حدثني عن الحي", "نظرة عامة", "ملخص", "لخص", "تلخيص", "أين أنا", "ما هذا", "إيه ده", "المنطقة دي", "منطقة" },
            ["app"] = new[] { "كول كايرو", "كوول كايرو", "هذا التطبيق", "تطبيق", "برنامج", "الغرض", "الهدف", "من صنع", "من صمم", "من طور", "ما فائدة التطبيق" },
        };

        // Leading clitics an Arabic keyword may carry (and, so, with, for, like, the) and trailing
        // pronouns / tanween alef, after folding.
        static readonly HashSet<string> ArabicPrefixes = new HashSet<string>
        {
            "", "و", "ف", "ب", "ل", "ك", "ال", "وال", "فال", "بال", "كال", "لل", "ولل", "فلل",
            "وب", "ول", "وك", "فب", "فل", "فك",
        };
        static readonly HashSet<string> ArabicSuffixes = new HashSet<string> { "", "ه", "ها", "هم", "ي", "ك", "كم", "نا", "ا" };

        // Each topic with its Latin keywords (matched as whole words) and its folded Arabic keywords
        // (matched with clitics). The English list is unchanged, so English questions route as before.
        static readonly (string topic, string[] words, string[] arabic)[] Matchers = Topics.Select(t =>
        {
            var extra = ArabicWords.TryGetValue(t.topic, out var a)
                ? a.Select(w => Regex.Replace(Fold(w.ToLowerInvariant()), @"\s+", " ").Trim()).Distinct().ToArray()
                : new string[0];
            return (t.topic, t.words.Concat(extra.Where(w => !HasArabicLetter(w))).ToArray(), extra.Where(HasArabicLetter).ToArray());
        }).ToArray();

        // Arabic spelling variants folded to one form: diacritics and tatweel dropped; أ إ آ ٱ → ا,
        // ة → ه, ى → ي (and the Persian ی ک); Arabic-Indic digits → 0-9. Latin text is unchanged.
        static string Fold(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                char c = ch;
                if (c >= '\u0660' && c <= '\u0669') c = (char)('0' + (c - '\u0660'));
                else if (c >= '\u06F0' && c <= '\u06F9') c = (char)('0' + (c - '\u06F0'));
                else if ((c >= '\u064B' && c <= '\u065F') || c == '\u0670' || c == '\u0640') continue;
                else if (c == '\u0623' || c == '\u0625' || c == '\u0622' || c == '\u0671') c = '\u0627';
                else if (c == '\u0629') c = '\u0647';
                else if (c == '\u0649' || c == '\u06CC') c = '\u064A';
                else if (c == '\u06A9') c = '\u0643';
                sb.Append(c);
            }
            return sb.ToString();
        }

        static bool HasArabicLetter(string s) => s.Any(c => c >= '\u0621' && c <= '\u064A');

        static string Normalize(string q)
        {
            q = Fold(q.ToLowerInvariant()).Replace("²", "2").Replace("°", " ").Replace("/", " ");
            q = Regex.Replace(q, @"[^a-z0-9\u0621-\u064A\s]", " ");
            return " " + Regex.Replace(q, @"\s+", " ").Trim() + " ";
        }

        // An Arabic keyword in the normalised question, as a word of its own apart from the clitics.
        static bool HasArabicWord(string q, string w)
        {
            for (int i = q.IndexOf(w, StringComparison.Ordinal); i >= 0; i = q.IndexOf(w, i + 1, StringComparison.Ordinal))
            {
                int start = q.LastIndexOf(' ', i - 1) + 1;
                int end = q.IndexOf(' ', i + w.Length);
                if (end < 0) end = q.Length;
                if (ArabicPrefixes.Contains(q.Substring(start, i - start)) &&
                    ArabicSuffixes.Contains(q.Substring(i + w.Length, end - i - w.Length)))
                    return true;
            }
            return false;
        }

        static int Weight(string w) => 1 + w.Count(c => c == ' ') * 2;

        public static string TopicOf(string question)
        {
            string q = Normalize(question);
            string best = null;
            int bestScore = 0;
            foreach (var (topic, words, arabic) in Matchers)
            {
                int score = 0;
                foreach (var w in words)
                    if (q.Contains(" " + w + " ")) score += Weight(w);
                foreach (var w in arabic)
                    if (HasArabicWord(q, w)) score += Weight(w);
                if (score > bestScore) { best = topic; bestScore = score; }
            }
            return best ?? "fallback";
        }

        // The Arabic suggestion questions (the table's translations of Starters and follow-ups) and
        // the topic each must reach: for the self-test. Keep in step with Resources/Lang/ar/assistant.json.
        public static IEnumerable<(string question, string topic)> ArabicRoutingSamples() => new[]
        {
            ("عن هذا الحي", "overview"),
            ("أين نبدأ أولا؟", "riskiest"),
            ("ما أفضل إجراء تبريد؟", "best"),
            ("ما مدى دقة النتائج؟", "accuracy"),
            ("ماذا يمكنني أن أسأل؟", "help"),
            ("كيف أرسم إجراءات التبريد؟", "howto_paint"),
            ("ماذا تحقق خطتي؟", "plan"),
            ("مم تتكون الأسطح؟", "materials"),
            ("ما المربعات الأشد حرارة؟", "hottest"),
            ("ما التعرض للحرارة؟", "exposure"),
            ("ما البيانات المستخدمة؟", "sources"),
            ("ما هو EnMAP؟", "enmap"),
            ("حرارة السطح أم حرارة الهواء؟", "surface_air"),
            ("قارن الخطة أ بالخطة ب", "compare"),
            ("كيف أستخدم قبل/بعد؟", "howto_swipe"),
            ("كيف أصدر تقريرا؟", "howto_export"),
            ("كم تبلغ التكلفة؟", "cost"),
            ("ماذا تحقق الخطة الموجهة؟", "plan"),
            ("كيف أتراجع؟", "howto_undo"),
            ("حدثني عن أسطح باردة", "measure_roof"),
            ("حدثني عن أشجار الشوارع", "measure_trees"),
            ("حدثني عن رصف بارد", "measure_pavement"),
            ("حدثني عن حدائق صغيرة", "measure_park"),
            ("حدثني عن مظلات", "measure_shade"),
            ("حدثني عن رش الشوارع", "measure_watering"),
            ("هذا المربع", "block"),
            ("مرحبا", "greet"),
        };

        // A block named in the question: "block 412", "R12 C30", "r12·c30", "المربع 412", "ص12 ع30".
        public int BlockIn(string question)
        {
            var q = Fold(question.ToLowerInvariant());
            var rc = Regex.Match(q, @"(?:\br|(?<![\u0621-\u064A])ص)\s*([0-9]{1,3})\s*[·.,\- ]?\s*(?:c|ع)\s*([0-9]{1,3})\b");
            if (rc.Success)
            {
                int r = int.Parse(rc.Groups[1].Value), c = int.Parse(rc.Groups[2].Value);
                if (r < D.rows && c < D.cols) return r * D.cols + c;
            }
            var bn = Regex.Match(q, @"(?:\bblock|مربع)\s*(?:رقم\s*)?#?\s*([0-9]{1,5})\b");
            if (bn.Success && int.TryParse(bn.Groups[1].Value, out int b) && b < D.BlockCount) return b;
            return -1;
        }

        public AssistantAnswer Ask(string question)
        {
            int named = BlockIn(question ?? "");
            string topic = named >= 0 ? "block" : TopicOf(question ?? "");
            var a = topic switch
            {
                "whoami" => WhoAmI(),
                "thanks" => Say("thanks", L.T("You're welcome. Ask me anything else about this district or the plan."), Starters),
                "help" => Help(),
                "greet" => Greet(),
                "howto_paint" => HowToPaint(),
                "howto_undo" => Say(topic, L.T("<b>Undo</b>: CTRL+Z or the UNDO button takes back the last stroke or plan. <b>Reset</b> clears every measure (and can be undone too). Right-drag erases one area."),
                                    L.T("How do I paint measures?"), L.T("What does my plan do?")),
                "howto_swipe" => HowToSwipe(),
                "howto_export" => HowToExport(),
                "howto_analyze" => HowToAnalyze(),
                "howto_views" => HowToViews(),
                "howto_keys" => HowToKeys(),
                "compare" => Compare(),
                "cost" => Cost(),
                "best" => Best(),
                "measure_roof" => Measure(Intervention.CoolRoof),
                "measure_trees" => Measure(Intervention.Trees),
                "measure_pavement" => Measure(Intervention.CoolPavement),
                "measure_park" => Measure(Intervention.PocketPark),
                "measure_shade" => Measure(Intervention.ShadeCanopy),
                "measure_watering" => Measure(Intervention.StreetWatering),
                "plan" => Plan(),
                "riskiest" => Riskiest(),
                "hottest" => Extreme(hottest: true),
                "coolest" => Extreme(hottest: false),
                "residents" => Residents(),
                "exposure" => Exposure(),
                "temperature" => Temperature(),
                "surface_air" => SurfaceVsAir(),
                "accuracy" => Accuracy(),
                "sources" => Sources(),
                "enmap" => Enmap(),
                "materials" => Materials(),
                "growth" => Growth(),
                "block" => Block(named),
                "overview" => Overview(),
                "app" => App(),
                _ => Fallback(),
            };
            a.Topic = topic;
            return a;
        }

        static AssistantAnswer Say(string topic, string text, params string[] next) =>
            new AssistantAnswer { Topic = topic, Text = text, FollowUps = next };

        // ---------- figures ----------

        IEnumerable<int> Valid => Enumerable.Range(0, D.BlockCount).Where(M.IsValid);
        float Ref => D.model.heatReferenceC;
        string Where => CityCatalog.CairoSelected ? L.F($"{L.T(D.name)}, east Cairo") : L.F($"{L.T(D.name)}, {L.T(D.CityName)}");
        string Rc(int b) => L.F($"R{b / D.cols:00}·C{b % D.cols:00}");
        static string C(float t) => L.F($"{t:0.0} °C");
        static string Good(string s) => $"<color=#4CD08A>{s}</color>";
        static string Hot(string s) => $"<color=#FF8A3D>{s}</color>";
        string ResidentsSource => D.ResidentsFromGhsl ? L.T("GHS-POP (WorldPop has no file here)") : "WorldPop 2024";
        // A measure's name as shown (PlanSummary.MeasureNames stays English for logic and files).
        static string Name(int k) => L.T(MeasureNames[k]);
        static string Unit(UnitCosts.Item it) => it.unit == "tree" ? L.T("tree") : L.T("m²");

        bool[] TargetedMask()
        {
            var m = new bool[PlanSummary.Count];
            foreach (var k in M.TargetedMeasures) m[(int)k] = true;
            return m;
        }

        // The targeted plan from today (riskiest third, full adoption), without touching the plan.
        (float pct, int blocks) TargetedFromToday()
        {
            float before = M.TotalExposure(false);
            var p = M.Preview(TargetedMask(), RankBy.HeatRisk, 1f / 3f, 1f);
            return (before > 0f ? 100f * (before - p.exposure) / before : 0f, p.blocks);
        }

        // ---------- answers ----------

        AssistantAnswer WhoAmI() => Say("whoami",
            L.T("I'm a simple offline assistant built into Cool Cairo. There is no AI model behind me yet: I match your question to a topic and fill the answer from this district's own data and your live plan, so every number is the same one the panels show. A real offline AI model is planned for later."),
            L.T("What can I ask?"), L.T("About this district"));

        AssistantAnswer Help() => Say("help",
            L.T("I can answer about:\n• <b>The district</b>: overview, hottest / coolest blocks, residents, heat exposure, materials\n• <b>Your plan</b>: what it does, cost, which measure works best, plan A vs B\n• <b>The measures</b>: cool roofs, street trees, cool pavements, pocket parks\n• <b>The analysis</b>: accuracy, data sources, EnMAP, surface vs air temperature\n• <b>A block</b>: pin one (click it) and ask \"this block\", or say \"block R12 C30\"\n• <b>The app</b>: painting, undo, before/after, PDF export, analysing another city"),
            Starters);

        AssistantAnswer Greet()
        {
            var t = TargetedFromToday();
            return Say("greet",
                L.F($"Hi! You're looking at {Where}. {M.ResidentsAboveTypical(false):N0} residents here live in blocks hotter than the typical block ({C(Ref)} surface). The targeted plan would remove about {Good($"{t.pct:0}%")} of their heat exposure. What would you like to know?"),
                Starters);
        }

        AssistantAnswer Overview()
        {
            var valid = Valid.ToList();
            float res = M.TotalResidents();
            float above = M.ResidentsAboveTypical(false);
            var lst = valid.Select(M.BaselineLst).ToList();
            var t = TargetedFromToday();
            return Say("overview",
                L.F($"<b>{Where}</b>: {D.rows}×{D.cols} blocks of {D.blockSize:0} m ({valid.Count:N0} with data), summer 2023–25.") + "\n" +
                L.F($"• Surface temperature: mean {C(lst.Average())}, from {C(lst.Min())} to {C(lst.Max())}; typical block {C(Ref)}.") + "\n" +
                L.F($"• Residents: {res:N0} ({ResidentsSource}); {Hot($"{above:N0}")} ({(res > 0 ? above / res : 0):P0}) live in hotter-than-typical blocks.") + "\n" +
                L.F($"• Heat exposure today: {M.TotalExposure(false):N0} person·°C.") + "\n" +
                L.F($"• Targeted plan ({M.TargetedPlanName} on the riskiest third, {t.blocks} blocks): {Good($"−{t.pct:0}%")} of that exposure.") + "\n" +
                L.F($"• Model: <color={D.TrustColor}>{D.TrustLabel}</color>, R² {D.ModelR2:0.00}."),
                L.T("Where to act first?"), L.T("How accurate is this?"), L.T("What does my plan do?"));
        }

        AssistantAnswer Extreme(bool hottest)
        {
            var order = Valid.OrderBy(b => hottest ? -M.Lst(b) : M.Lst(b)).Take(3).ToList();
            if (order.Count == 0) return Say("hottest", L.T("This district has no blocks with data."));
            var lines = order.Select((b, i) =>
                L.F($"{i + 1}. {Rc(b)}: {(hottest ? Hot(C(M.Lst(b))) : C(M.Lst(b)))}, {M.Residents(b):N0} residents") +
                (M.Lst(b) < M.BaselineLst(b) - 0.05f ? L.F($" (was {C(M.BaselineLst(b))} before your plan)") : ""));
            string head = hottest
                ? (M.HasPlan ? L.T("The hottest blocks with your plan (summer surface temperature):") : L.T("The hottest blocks (summer surface temperature):"))
                : (M.HasPlan ? L.T("The coolest blocks with your plan:") : L.T("The coolest blocks:"));
            string tail = "\n" + (hottest
                ? L.T("Hottest isn't always most urgent: a hot block with few residents matters less. Ask \"where should we act first?\" for the riskiest blocks.")
                : L.T("Cool blocks usually have more greenery, pale paving or shade."));
            var a = Say(hottest ? "hottest" : "coolest", head + "\n" + string.Join("\n", lines) + tail,
                        hottest ? L.T("Where to act first?") : L.T("What are surfaces made of?"), L.T("Show me that block"));
            a.Block = order[0];
            return a;
        }

        AssistantAnswer Riskiest()
        {
            var top = M.RiskiestBlocks(3);
            if (top.Count == 0)
                return Say("riskiest", L.T("No block has heat exposure left: every resident is at or below the typical block's temperature."),
                           L.T("What does my plan do?"));
            var lines = top.Select((b, i) =>
                L.F($"{i + 1}. {Rc(b)}: {M.Exposure(b):N0} person·°C · {C(M.Lst(b))} · {M.Residents(b):N0} residents"));
            var t = TargetedFromToday();
            var a = Say("riskiest",
                (M.HasPlan
                    ? L.T("Act first where heat meets people. The blocks with the most heat exposure with your plan:")
                    : L.T("Act first where heat meets people. The blocks with the most heat exposure:")) + "\n" +
                string.Join("\n", lines) + "\n" +
                L.F($"The targeted plan treats the riskiest third ({t.blocks} blocks) with {M.TargetedPlanName}: {Good($"−{t.pct:0}%")} exposure. Open PLAN RESULTS → Riskiest for the top 10, or Build to try your own share."),
                L.T("Show me that block"), L.T("Which measure is best?"), L.T("How much would it cost?"));
            a.Block = top[0];
            return a;
        }

        AssistantAnswer Residents()
        {
            float res = M.TotalResidents(), above0 = M.ResidentsAboveTypical(false), above1 = M.ResidentsAboveTypical();
            string plan = M.HasPlan
                ? L.F($" With your plan: {Good($"{above1:N0}")} ({above0 - above1:N0} fewer).")
                : "";
            var most = Valid.OrderByDescending(M.Residents).First();
            var a = Say("residents",
                L.F($"About {res:N0} people live in this district ({ResidentsSource}, 100 m grid shared out to the blocks). {Hot($"{above0:N0}")} of them live in blocks hotter than the typical block ({C(Ref)}).{plan}") + "\n" +
                L.F($"The most populated block is {Rc(most)} with {M.Residents(most):N0} residents ({C(M.Lst(most))})."),
                L.T("What is heat exposure?"), L.T("Where to act first?"));
            a.Block = most;
            return a;
        }

        AssistantAnswer Exposure()
        {
            float e0 = M.TotalExposure(false), e1 = M.TotalExposure();
            return Say("exposure",
                L.F($"<b>Heat exposure</b> = residents × how much hotter their block is than the typical block ({C(Ref)}), summed over blocks, in person·°C. A block at or below typical counts zero; so does an empty block.") + "\n" +
                L.F($"Today: {e0:N0} person·°C.") +
                (M.HasPlan ? L.F($" With your plan: {Good($"{e1:N0}")} ({Good($"−{100f * (e0 - e1) / Mathf.Max(1f, e0):0}%")}).") : "") +
                "\n" + L.T("The typical block is the median surface temperature of the area's urban blocks, so about half the blocks start above it."),
                L.T("Where to act first?"), L.T("What does my plan do?"));
        }

        AssistantAnswer Temperature()
        {
            var valid = Valid.ToList();
            float mean0 = M.MeanLst(false), mean1 = M.MeanLst();
            var lst = valid.Select(M.BaselineLst).OrderBy(x => x).ToList();
            float spread = lst[(int)(lst.Count * 0.9f)] - lst[(int)(lst.Count * 0.1f)];
            return Say("temperature",
                L.T("Summer surface temperature (median of 2023–25 Landsat 8/9 daytime scenes, ~10:30 local):") + "\n" +
                (M.HasPlan ? L.F($"• District mean {C(mean0)} → {Good(C(mean1))} with your plan") : L.F($"• District mean {C(mean0)}")) + "\n" +
                L.F($"• Coolest block {C(lst[0])}, hottest {C(lst[lst.Count - 1])}; the middle 80% of blocks span {spread:0.0} °C") + "\n" +
                L.F($"• Typical block (reference for heat exposure): {C(Ref)}") + "\n" +
                L.T("These are surface, not air, temperatures."),
                L.T("Surface vs air temperature?"), L.T("Which blocks are hottest?"));
        }

        AssistantAnswer SurfaceVsAir() => Say("surface_air",
            L.T("The map shows <b>land surface temperature</b>: how hot roofs, roads and ground are, measured by Landsat's thermal sensor around 10:30 in the morning. On an average summer morning Nasr City's surface is about 13 °C hotter than the air measured at Cairo Airport at the same time, and the air peaks later, around 35 °C at 15:00 (see <i>Surface vs air temperature</i> in the Heat view's analysis maps). Dark roofs and asphalt run hotter still. Air temperature follows the surface but more weakly, so the cooling shown is surface cooling; the air near the ground cools by less. That's why results are given as heat exposure, a comparison between blocks, not as a forecast of what a thermometer would read."),
            L.T("How accurate is this?"), L.T("What is heat exposure?"));

        // Today's Sentinel-2 model where the city has one (v1.11), else the first one.
        float S2Score => D.model.IsV3 ? D.model.r2SpatialCv : D.enmap.r2Sentinel2;

        AssistantAnswer Accuracy()
        {
            var m = D.model;
            string model = M.UsesEnmap && D.HasEnmap
                ? L.F($"The heat model on EnMAP materials{(D.enmap.UsesSpectrum ? L.T(" and the full spectrum") : "")} explains {D.enmap.r2Enmap:P0} of the block-to-block differences in surface temperature (R² {D.enmap.r2Enmap:0.00}, typical error ±{D.enmap.maeEnmap:0.0} °C), tested on 1 km tiles it never saw (spatial cross-validation). With Sentinel-2 materials: R² {S2Score:0.00}.")
                : L.F($"The heat model explains {m.r2SpatialCv:P0} of the block-to-block differences (R² {m.r2SpatialCv:0.00}, typical error ±{m.maeSpatialCv:0.0} °C), tested on 1 km tiles it never saw (spatial cross-validation, {m.nBlocks:N0} blocks).");
            string quality = D.HasQuality
                ? "\n" + L.F($"Data confidence per block: {D.dataQuality.high:P0} high, {D.dataQuality.medium:P0} medium, {D.dataQuality.low:P0} low (building footprints, heights and residents checked against other sources). See the Data confidence view.")
                : "";
            string ranges = M.HasRanges && M.HasPlan
                ? "\n" + L.T("Plan results show a range (weak to strong end of each measure's published effect).")
                : "";
            return Say("accuracy",
                L.F($"Status: <color={D.TrustColor}>{D.TrustLabel}</color>. {D.TrustReason}") + "\n" +
                L.T("The temperatures themselves are measured, not modelled.") + " " + model + quality + ranges + "\n" +
                L.T("Use it to compare blocks and plans (screening), not for detailed design."),
                L.T("Which data is used?"), L.T("Surface vs air temperature?"));
        }

        AssistantAnswer Sources()
        {
            var lines = new List<string>();
            if (D.sources != null)
                foreach (var s in D.sources)
                {
                    int n = s.sceneIds?.Length ?? 0;
                    string scenes = n <= 0 ? "" : n == 1 ? L.T("1 scene") : L.F($"{n} scenes");
                    string dates = string.IsNullOrEmpty(s.firstDate) ? "" : L.F($", {s.firstDate} to {s.lastDate}");
                    lines.Add(L.F($"• <b>{s.satellite}</b>: {L.T(s.use)} ({scenes}{dates})"));
                }
            bool filled = D.dataQuality != null && D.dataQuality.footprintsFilled > 0.005f;
            lines.Add(L.F($"• <b>Buildings</b>: OpenStreetMap footprints{(filled ? L.T(", gaps filled with Google / Microsoft outlines") : "")}; heights from OSM tags, else GHSL or a default"));
            lines.Add(L.F($"• <b>Residents</b>: {ResidentsSource}"));
            return Say("sources",
                L.T("Everything comes from free, open data:") + "\n" + string.Join("\n", lines) + "\n" +
                L.T("The (i) button on the colour key shows the source, dates and resolution of the layer on screen."),
                L.T("How accurate is this?"), L.T("What is EnMAP?"));
        }

        AssistantAnswer Enmap()
        {
            if (!D.HasEnmap)
                return Say("enmap",
                    L.T("EnMAP is a German hyperspectral satellite: it sees each 30 m pixel in about 220 colours instead of a dozen, which tells roof, sand and asphalt materials apart much better. It isn't processed for this district (it needs a DLR login and a manual download), so materials here come from Sentinel-2."),
                    L.T("Which data is used?"), L.T("How accurate is this?"));
            var e = D.enmap;
            return Say("enmap",
                L.F($"EnMAP is a German hyperspectral satellite (~220 bands). The scene from {e.acquired} was unmixed into sand, pale roof, dusty roof, asphalt, vegetation and shade with a spectral library of {e.libraryPixels} pixels{(e.LibraryCheckedHere ? L.T(" checked by eye.") : L.T(" borrowed from Cairo (not yet checked here)."))}") + "\n" +
                L.F($"It explains surface heat better than Sentinel-2: R² {e.r2Enmap:0.00} vs {S2Score:0.00} on held-out tiles. Switch with DATA: EnMAP / Sentinel-2 on the colour key{(M.UsesEnmap ? L.T(" (EnMAP is on now)") : "")}."),
                L.T("What are surfaces made of?"), L.T("How accurate is this?"));
        }

        AssistantAnswer Materials()
        {
            var b = D.blocks;
            var valid = Valid.ToList();
            float Avg(float[] a) => a == null ? 0f : valid.Average(i => Mathf.Max(0f, a[i]));
            float height = valid.Average(i => b.meanHeightM[i]);
            string text = M.UsesEnmap && D.HasEnmap
                ? L.F($"Average block surfaces (EnMAP): {Avg(b.enmapSand):P0} sand, {Avg(b.enmapPaleRoof):P0} pale roof, {Avg(b.enmapDustyRoof):P0} dusty roof, {Avg(b.enmapAsphalt):P0} asphalt, {Avg(b.enmapVegetation):P0} green, {Avg(b.enmapShade):P0} shade.")
                : L.F($"Average block surfaces (Sentinel-2): {Avg(b.darkRoofFrac):P0} dark roof, {Avg(b.paleRoofFrac):P0} pale roof, {Avg(b.darkGroundFrac):P0} dark ground (asphalt), {Avg(b.soilFrac):P0} sand, {Avg(b.vegFrac):P0} green.");
            return Say("materials",
                text + "\n" + L.F($"Buildings cover {Avg(b.roofFrac):P0} of an average block, mean height {height:0} m. Dark roofs and asphalt run hottest; that's what cool roofs and pavements target. The Materials view maps it block by block."),
                L.T("Which measure is best?"), L.T("What is EnMAP?"));
        }

        AssistantAnswer Growth()
        {
            if (!D.HasGrowth)
                return Say("growth", L.T("There's no urban-growth data for this district (it needs Google Open Buildings 2.5D Temporal tiles)."),
                           L.T("About this district"));
            var g = D.growth;
            return Say("growth",
                L.F($"Building footprint area went from {g.builtFirstKm2:0.00} km² ({g.firstYear}) to {g.builtLastKm2:0.00} km² ({g.lastYear}). {g.newBlocks} blocks were newly built up and {g.denserBlocks} got denser (cover +{g.denserMin:P0} or more). The Growth view maps it."),
                L.T("About this district"));
        }

        AssistantAnswer Plan()
        {
            if (!M.HasPlan)
            {
                var t = TargetedFromToday();
                return Say("plan",
                    L.F($"There's no plan yet. Paint measures on the map (pick one at the bottom, then left-drag), or open PLAN RESULTS and click <b>Targeted plan</b>: {M.TargetedPlanName} on the riskiest third ({t.blocks} blocks) would remove about {Good($"{t.pct:0}%")} of today's heat exposure."),
                    L.T("How do I paint measures?"), L.T("Which measure is best?"), L.T("Where to act first?"));
            }
            var s = PlanSummary.Of(M, "Your plan");
            var removed = M.ExposureRemovedByMeasure();
            float total = removed.Sum();
            string shares = string.Join(L.T(", "), Enumerable.Range(0, removed.Length).Where(k => removed[k] > 0.005f * total)
                .OrderByDescending(k => removed[k]).Select(k => L.F($"{Name(k).ToLowerInvariant()} {removed[k] / total:P0}")));
            string split = total > 0f ? "\n" + L.F($"Share of the removal: {shares}") : "";
            string cost = s.HasCosts && s.TotalCentral > 0f
                ? "\n" + L.F($"Rough cost: {PlanSummary.Money(s.TotalCentral)} (range {PlanSummary.Money(s.TotalLow)}–{PlanSummary.Money(s.TotalHigh)}).")
                : "";
            return Say("plan",
                L.F($"Your plan ({s.Measures} on {s.TreatedBlocks} blocks):") + "\n" +
                L.F($"• Heat exposure {s.ExposureBefore:N0} → {Good($"{s.ExposureAfter:N0}")} person·°C: {Good(s.PctText)}") + "\n" +
                L.F($"• Residents in hotter-than-typical blocks {s.AboveBefore:N0} → {Good($"{s.AboveAfter:N0}")}") + "\n" +
                L.F($"• District mean surface {C(s.MeanBefore)} → {Good(C(s.MeanAfter))}") + split + cost + "\n" +
                L.F($"Computed with {s.SourceLabel}."),
                L.T("How much would it cost?"), L.T("Which measure is best?"), L.T("Compare plan A and B"));
        }

        AssistantAnswer Cost()
        {
            var costs = UnitCosts.Load();
            string units = string.Join("\n", Kinds.Select(k =>
            {
                var it = costs.For(k);
                return it == null ? null
                    : L.F($"• {Name((int)k)}: {it.central:0.##} {L.T(costs.currency)} per {Unit(it)} (range {it.low:0.##}–{it.high:0.##}; {it.source}, {it.year})");
            }).Where(x => x != null));
            if (!M.HasPlan)
                return Say("cost", L.T("No plan yet, so nothing to price. Unit costs used:") + "\n" + units,
                           L.T("What does the targeted plan do?"), L.T("How do I paint measures?"));
            var s = PlanSummary.Of(M, "Your plan");
            if (!s.HasCosts) return Say("cost", L.T("Unit costs aren't complete in this build, so the plan can't be priced."), L.T("What does my plan do?"));
            string parts = string.Join("\n", Enumerable.Range(0, PlanSummary.Count).Where(k => s.CostCentral[k] > 0.5f)
                .Select(k => k == (int)Intervention.Trees && s.Trees >= 1f
                    ? L.F($"• {Name(k)}: {PlanSummary.Money(s.CostCentral[k])} (~{s.Trees:N0} trees)")
                    : L.F($"• {Name(k)}: {PlanSummary.Money(s.CostCentral[k])} ({s.AreaM2[k]:N0} m²)")));
            string per = s.CostPerResident > 0f
                ? "\n" + L.F($"About {PlanSummary.Money(s.CostPerResident)} per resident taken out of above-typical heat.")
                : "";
            return Say("cost",
                L.F($"Your plan costs about <b>{PlanSummary.Money(s.TotalCentral)}</b> (range {PlanSummary.Money(s.TotalLow)}–{PlanSummary.Money(s.TotalHigh)}):") + "\n" +
                parts + per + "\n" + L.T("Published unit costs, not local quotes; prices are in their source year."),
                L.T("Which measure is best?"), L.T("Compare plan A and B"));
        }

        AssistantAnswer Best()
        {
            float before = M.TotalExposure(false);
            var ranked = Kinds.Select(k => (k, pct: before > 0f ? 100f * (before - M.ExposureIfEverywhere(k)) / before : 0f))
                              .OrderByDescending(x => x.pct).ToList();
            var lines = ranked.Select((x, i) => L.F($"{i + 1}. {Name((int)x.k)}: −{x.pct:0}%"));
            var t = TargetedFromToday();
            string top = Name((int)ranked[0].k).ToLowerInvariant();
            return Say("best",
                L.T("Each measure on its own, in every block at full adoption (share of today's heat exposure removed):") + "\n" +
                string.Join("\n", lines) + "\n" +
                L.F($"Here {top} do the most. Combining measures on the riskiest blocks is usually best value: the targeted plan ({M.TargetedPlanName} on a third of the blocks) gets {Good($"−{t.pct:0}%")}.") + "\n" +
                L.F($"Figures use {(M.UsesEnmap ? "EnMAP" : "Sentinel-2")} materials."),
                L.T("How much would it cost?"), L.F($"Tell me about {top}"));
        }

        AssistantAnswer Measure(Intervention k)
        {
            float before = M.TotalExposure(false);
            float pct = before > 0f ? 100f * (before - M.ExposureIfEverywhere(k)) / before : 0f;
            var it = UnitCosts.Load().For(k, M.Coating);
            string cost = it == null ? "" : " " + L.F($"Cost about {it.central:0.##} {L.T(UnitCosts.Load().currency)} per {Unit(it)}.");
            string coat = M.UsesCoolingPaint ? L.T(", cooling paint: a scenario from field trials")
                : M.Coating == RoofCoating.HighPerformance ? L.T(", high-performance paint") : L.T(", standard white; press C for cooling paint");
            string what = k switch
            {
                Intervention.CoolRoof =>
                    L.F($"<b>Cool roofs</b>: reflective white coating on roofs (albedo {M.CoatingAlbedo:0.00}{coat}). A block whose whole area were dark roof would cool by {-M.CoolRoofDarkDelta:0.0} °C; pale roofs gain less ({-M.CoolRoofPaleDelta:0.0} °C)."),
                Intervention.Trees =>
                    L.F($"<b>Street trees</b>: shade trees over asphalt, up to {M.TreeMaxShare:P0} of a block's dark ground. Per unit of block area planted: {M.TreesDelta:0.0} °C."),
                Intervention.CoolPavement =>
                    L.F($"<b>Cool pavements</b>: reflective coating on asphalt and dark ground. Per unit of block area coated: {M.CoolPavementDelta:0.0} °C."),
                Intervention.ShadeCanopy =>
                    L.F($"<b>Shade canopies</b> (scenario): light canopies over up to {InterventionModel.ShadeMaxShare:P0} of a block's dark ground. The ground below is about {InterventionModel.ShadedGroundLow:0}–{InterventionModel.ShadedGroundHigh:0} °C cooler at the hottest hours (tests in Phoenix), but a satellite sees only the canopy tops: {M.ShadeDelta:0.0} °C per unit of block area."),
                Intervention.StreetWatering =>
                    L.F($"<b>Street watering</b> (scenario): wetting bare asphalt on heatwave days. While wet it is {-M.StreetWateringDelta:0} °C cooler (range 4 to 13, tests in Paris), and needs at least 3.2 litres per m² a day."),
                _ =>
                    L.F($"<b>Pocket parks</b>: greening bare sand, up to {M.ParkMaxShare:P0} of it per block. Per unit of block area greened: {M.PocketParkDelta:0.0} °C."),
            };
            int tool = (int)k;
            return Say("measure_" + k,
                what + cost + "\n" +
                L.F($"In every block, on its own, it would remove {Good($"−{pct:0}%")} of today's heat exposure. To use it: choose {Name(tool).ToUpperInvariant()} at the bottom and left-drag over blocks."),
                L.T("Which measure is best?"), L.T("How much would it cost?"));
        }

        AssistantAnswer Compare()
        {
            var dash = _dash();
            PlanSummary a = dash?.SavedA, b = dash?.SavedB;
            if (a == null && b == null)
                return Say("compare",
                    L.T("No saved plans yet. Open PLAN RESULTS → Compare, press <b>Save A</b> for the plan on screen, change the plan, then <b>Save B</b>. The page lines them up against today, and the COMPARE row on the colour key swipes between them."),
                    L.T("What does my plan do?"), L.T("How do I use before/after?"));
            string Line(string n, PlanSummary s) => s == null ? L.F($"• {n}: not saved")
                : L.F($"• {n} ({s.Measures}, {s.TreatedBlocks} blocks): {Good(s.PctText)} exposure") +
                  (s.HasCosts && s.TotalCentral > 0f ? L.T(", ") + PlanSummary.Money(s.TotalCentral) : "") +
                  (s.CostPerResident > 0f ? L.F($", {PlanSummary.Money(s.CostPerResident)}/resident") : "");
            string verdict = "";
            if (a != null && b != null)
            {
                var better = a.Pct >= b.Pct ? (L.T("Plan A"), a, b) : (L.T("Plan B"), b, a);
                verdict = "\n" + L.F($"{better.Item1} removes more ({better.Item2.Pct:0}% vs {better.Item3.Pct:0}%).");
                if (a.CostPerResident > 0f && b.CostPerResident > 0f)
                    verdict += " " + L.F($"Better value per resident: {(a.CostPerResident <= b.CostPerResident ? L.T("plan A") : L.T("plan B"))}.");
            }
            return Say("compare", L.T("Saved plans:") + "\n" + Line(L.T("Plan A"), a) + "\n" + Line(L.T("Plan B"), b) + verdict,
                       L.T("How much would it cost?"), L.T("How do I use before/after?"));
        }

        AssistantAnswer Block(int named)
        {
            int b = named >= 0 ? named : _pinned() >= 0 ? _pinned() : _hovered();
            if (b < 0 || !M.IsValid(b))
                return Say("block",
                    b >= 0 ? L.F($"Block {Rc(b)} has no data (outside the urban area or no satellite reading).")
                           : L.T("Which block? Click one on the map to pin it, then ask again, or name it like \"block R12 C30\"."),
                    L.T("Which blocks are hottest?"), L.T("Where to act first?"));
            var d = D;
            float t0 = M.BaselineLst(b), t1 = M.Lst(b);
            var valid = Valid.ToList();
            int rank = valid.Count(i => M.BaselineLst(i) < t0) * 100 / Mathf.Max(1, valid.Count);
            string now = t1 < t0 - 0.01f ? L.F($" → {Good(C(t1))} with your plan") : "";
            string conf = d.HasQuality ? "\n" + Regex.Replace(DistrictUI.ConfidenceText(d, b), "<.*?>", "") : "";
            string note = DistrictUI.TreatNote(M, d, b);
            float e0 = M.Exposure(b, false);
            string verdict = e0 <= 0f
                ? (M.Residents(b) < 1f ? L.T("No residents, so no heat exposure here.") : L.T("At or below the typical block: no excess heat."))
                : M.Exposure(b) < e0 - 0.5f
                    ? L.F($"Heat exposure {e0:N0} person·°C → {Good($"{M.Exposure(b):N0}")}.")
                    : L.F($"Heat exposure {e0:N0} person·°C.");
            var best = Kinds.OrderBy(k => M.FullAdoptionDelta(k, b)).First();
            float bestDelta = M.FullAdoptionDelta(best, b);
            string advice = bestDelta < -0.1f
                ? "\n" + L.F($"Best single measure here: {Name((int)best).ToLowerInvariant()} ({bestDelta:0.0} °C at full adoption).")
                : "";
            var a = Say("block",
                L.F($"<b>Block {Rc(b)}</b>: surface {C(t0)}{now}, {(t0 - Ref):+0.0;−0.0} °C vs typical; hotter than {rank}% of blocks.") + "\n" +
                L.F($"{M.Residents(b):N0} residents. {verdict}{advice}{conf}") + (note.Length > 0 ? "\n" + note : ""),
                L.T("Where to act first?"), L.T("Which measure is best?"));
            a.Block = b;
            return a;
        }

        AssistantAnswer HowToPaint() => Say("howto_paint",
            L.T("1. Pick a measure in the bottom dock: COOL ROOF, TREES, COOL PAVEMENT or POCKET PARK.\n2. Left-drag over blocks to paint it; right-drag erases. (With PAINT closed, dragging moves the map.) The slider sets the brush size.\n3. Rings show what's painted; the cards at the top update live.\nShortcut: PLAN RESULTS → Targeted plan, or Build to choose measures, share of blocks and adoption."),
            L.T("What does my plan do?"), L.T("How do I undo?"));

        AssistantAnswer HowToSwipe() => Say("howto_swipe",
            L.T("Use the COMPARE row on the colour key (or press B): <b>Swipe</b> drags a divider between before and after, <b>Flip</b> toggles them in place (T), <b>2-Up</b> shows both side by side. LEFT SIDE chooses Today, Plan A or Plan B."),
            L.T("Compare plan A and B"), L.T("How do I export a report?"));

        AssistantAnswer HowToExport() => Say("howto_export",
            L.T("Open PLAN RESULTS → Compare. <b>Report PNG + PDF</b> writes a one-page report of today and your saved plans; <b>CSV</b> writes the plan summary and per-block table; <b>Folder</b> opens where they're saved."),
            L.T("Compare plan A and B"), L.T("How much would it cost?"));

        AssistantAnswer HowToAnalyze() => Say("howto_analyze",
            L.T("Press GLOBE (top left) and search any place. Cities already analysed open straight away. For a new place, <b>ANALYZE</b> first checks the archive (Landsat and Sentinel-2 summer scenes, OSM buildings, WorldPop). On a PC with the analysis set up, RUN ANALYSIS builds the district in about 20–30 minutes; otherwise SAVE REQUEST records it. The analysis needs internet; I don't."),
            L.T("Which data is used?"), L.T("About this district"));

        AssistantAnswer HowToViews() => Say("howto_views",
            L.F($"Views (left side): <b>Materials</b> what surfaces are made of; <b>Surface heat</b> measured summer temperature; <b>Heat risk</b> heat exposure (heat × residents); {(D.HasGrowth ? L.T("<b>Growth</b> urban growth; ") : "")}{(D.HasQuality ? L.T("<b>Data confidence</b> how sure each block's inputs are. ") : "")}The colour key on the right explains the colours; its (i) button gives the source and dates."),
            L.T("What is heat exposure?"), L.T("How accurate is this?"));

        AssistantAnswer HowToKeys() => Say("howto_keys",
            L.T("Mouse: left-drag moves the map · right-drag turns it · with PAINT open they paint and erase (M switches) · ALT+drag or Q/E rotate · scroll zoom · W A S D move.\nKeys: 1 / 2 / 3 camera 3D / top / low · CTRL+Z undo · P plan results · C roof coating · B before/after · T flip · H hide panels · F11 fullscreen · ESC unpin."),
            L.T("How do I paint measures?"), L.T("What can I ask?"));

        AssistantAnswer App() => Say("app",
            L.T("Cool Cairo finds where summer heat hits people hardest, block by block, and tests cooling plans before anyone builds them. It combines satellite surface temperature (Landsat), materials (Sentinel-2, EnMAP), buildings (OpenStreetMap) and residents (WorldPop) in a 3D district, then lets you paint cool roofs, trees, cool pavements and pocket parks and see the effect and cost."),
            L.T("About this district"), L.T("What can I ask?"));

        AssistantAnswer Fallback() => Say("fallback",
            L.T("I don't have an answer for that. I only know this district, the plan and the app. Try one of these, or ask \"what can I ask?\"."),
            Starters);
    }
}
