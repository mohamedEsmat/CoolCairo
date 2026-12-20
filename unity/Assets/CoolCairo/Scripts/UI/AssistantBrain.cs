using System;
using System.Collections.Generic;
using System.Linq;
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
            "About this district", "Where to act first?",
            "Which measure is best?", "How accurate is this?",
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

        static string Normalize(string q)
        {
            q = q.ToLowerInvariant().Replace("²", "2").Replace("°", " ").Replace("/", " ");
            q = Regex.Replace(q, @"[^a-z0-9\s]", " ");
            return " " + Regex.Replace(q, @"\s+", " ").Trim() + " ";
        }

        public static string TopicOf(string question)
        {
            string q = Normalize(question);
            string best = null;
            int bestScore = 0;
            foreach (var (topic, words) in Topics)
            {
                int score = 0;
                foreach (var w in words)
                    if (q.Contains(" " + w + " ")) score += 1 + w.Count(c => c == ' ') * 2;
                if (score > bestScore) { best = topic; bestScore = score; }
            }
            return best ?? "fallback";
        }

        // A block named in the question: "block 412", "R12 C30", "r12·c30".
        public int BlockIn(string question)
        {
            var q = question.ToLowerInvariant();
            var rc = Regex.Match(q, @"\br\s*(\d{1,3})\s*[·.,\- ]?\s*c\s*(\d{1,3})\b");
            if (rc.Success)
            {
                int r = int.Parse(rc.Groups[1].Value), c = int.Parse(rc.Groups[2].Value);
                if (r < D.rows && c < D.cols) return r * D.cols + c;
            }
            var bn = Regex.Match(q, @"\bblock\s*#?\s*(\d{1,5})\b");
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
                "thanks" => Say("thanks", "You're welcome. Ask me anything else about this district or the plan.", Starters),
                "help" => Help(),
                "greet" => Greet(),
                "howto_paint" => HowToPaint(),
                "howto_undo" => Say(topic, "<b>Undo</b>: CTRL+Z or the UNDO button takes back the last stroke or plan. " +
                                           "<b>Reset</b> clears every measure (and can be undone too). Right-drag erases one area.",
                                    "How do I paint measures?", "What does my plan do?"),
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
        string Where => CityCatalog.CairoSelected ? $"{D.name}, east Cairo" : $"{D.name}, {D.CityName}";
        string Rc(int b) => $"R{b / D.cols:00}·C{b % D.cols:00}";
        static string C(float t) => $"{t:0.0} °C";
        static string Good(string s) => $"<color=#4CD08A>{s}</color>";
        static string Hot(string s) => $"<color=#FF8A3D>{s}</color>";
        string ResidentsSource => D.ResidentsFromGhsl ? "GHS-POP (WorldPop has no file here)" : "WorldPop 2024";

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
            "I'm a simple offline assistant built into Cool Cairo. There is no AI model behind me yet: I match your " +
            "question to a topic and fill the answer from this district's own data and your live plan, so every number " +
            "is the same one the panels show. A real offline AI model is planned for later.",
            "What can I ask?", "About this district");

        AssistantAnswer Help() => Say("help",
            "I can answer about:\n" +
            "• <b>The district</b>: overview, hottest / coolest blocks, residents, heat exposure, materials\n" +
            "• <b>Your plan</b>: what it does, cost, which measure works best, plan A vs B\n" +
            "• <b>The measures</b>: cool roofs, street trees, cool pavements, pocket parks\n" +
            "• <b>The analysis</b>: accuracy, data sources, EnMAP, surface vs air temperature\n" +
            "• <b>A block</b>: pin one (click it) and ask \"this block\", or say \"block R12 C30\"\n" +
            "• <b>The app</b>: painting, undo, before/after, PDF export, analysing another city",
            Starters);

        AssistantAnswer Greet()
        {
            var t = TargetedFromToday();
            return Say("greet",
                $"Hi! You're looking at {Where}. {M.ResidentsAboveTypical(false):N0} residents here live in blocks hotter than " +
                $"the typical block ({C(Ref)} surface). The targeted plan would remove about {Good($"{t.pct:0}%")} of their heat exposure. " +
                "What would you like to know?", Starters);
        }

        AssistantAnswer Overview()
        {
            var valid = Valid.ToList();
            float res = M.TotalResidents();
            float above = M.ResidentsAboveTypical(false);
            var lst = valid.Select(M.BaselineLst).ToList();
            var t = TargetedFromToday();
            return Say("overview",
                $"<b>{Where}</b>: {D.rows}×{D.cols} blocks of {D.blockSize:0} m ({valid.Count:N0} with data), summer 2023–25.\n" +
                $"• Surface temperature: mean {C(lst.Average())}, from {C(lst.Min())} to {C(lst.Max())}; typical block {C(Ref)}.\n" +
                $"• Residents: {res:N0} ({ResidentsSource}); {Hot($"{above:N0}")} ({(res > 0 ? above / res : 0):P0}) live in hotter-than-typical blocks.\n" +
                $"• Heat exposure today: {M.TotalExposure(false):N0} person·°C.\n" +
                $"• Targeted plan ({M.TargetedPlanName} on the riskiest third, {t.blocks} blocks): {Good($"−{t.pct:0}%")} of that exposure.\n" +
                $"• Model: <color={D.TrustColor}>{D.TrustLabel}</color>, R² {D.ModelR2:0.00}.",
                "Where to act first?", "How accurate is this?", "What does my plan do?");
        }

        AssistantAnswer Extreme(bool hottest)
        {
            var order = Valid.OrderBy(b => hottest ? -M.Lst(b) : M.Lst(b)).Take(3).ToList();
            if (order.Count == 0) return Say("hottest", "This district has no blocks with data.");
            var lines = order.Select((b, i) =>
                $"{i + 1}. {Rc(b)}: {(hottest ? Hot(C(M.Lst(b))) : C(M.Lst(b)))}, {M.Residents(b):N0} residents" +
                (M.Lst(b) < M.BaselineLst(b) - 0.05f ? $" (was {C(M.BaselineLst(b))} before your plan)" : ""));
            string head = hottest
                ? $"The hottest blocks{(M.HasPlan ? " with your plan" : "")} (summer surface temperature):"
                : $"The coolest blocks{(M.HasPlan ? " with your plan" : "")}:";
            string tail = hottest
                ? "\nHottest isn't always most urgent: a hot block with few residents matters less. Ask \"where should we act first?\" for the riskiest blocks."
                : "\nCool blocks usually have more greenery, pale paving or shade.";
            var a = Say(hottest ? "hottest" : "coolest", head + "\n" + string.Join("\n", lines) + tail,
                        hottest ? "Where to act first?" : "What are surfaces made of?", "Show me that block");
            a.Block = order[0];
            return a;
        }

        AssistantAnswer Riskiest()
        {
            var top = M.RiskiestBlocks(3);
            if (top.Count == 0)
                return Say("riskiest", "No block has heat exposure left: every resident is at or below the typical block's temperature.",
                           "What does my plan do?");
            var lines = top.Select((b, i) =>
                $"{i + 1}. {Rc(b)}: {M.Exposure(b):N0} person·°C · {C(M.Lst(b))} · {M.Residents(b):N0} residents");
            var t = TargetedFromToday();
            var a = Say("riskiest",
                $"Act first where heat meets people. The blocks with the most heat exposure{(M.HasPlan ? " with your plan" : "")}:\n" +
                string.Join("\n", lines) +
                $"\nThe targeted plan treats the riskiest third ({t.blocks} blocks) with {M.TargetedPlanName}: {Good($"−{t.pct:0}%")} exposure. " +
                "Open PLAN RESULTS → Riskiest for the top 10, or Build to try your own share.",
                "Show me that block", "Which measure is best?", "How much would it cost?");
            a.Block = top[0];
            return a;
        }

        AssistantAnswer Residents()
        {
            float res = M.TotalResidents(), above0 = M.ResidentsAboveTypical(false), above1 = M.ResidentsAboveTypical();
            string plan = M.HasPlan
                ? $" With your plan: {Good($"{above1:N0}")} ({above0 - above1:N0} fewer)."
                : "";
            var most = Valid.OrderByDescending(M.Residents).First();
            var a = Say("residents",
                $"About {res:N0} people live in this district ({ResidentsSource}, 100 m grid shared out to the blocks). " +
                $"{Hot($"{above0:N0}")} of them live in blocks hotter than the typical block ({C(Ref)}).{plan}\n" +
                $"The most populated block is {Rc(most)} with {M.Residents(most):N0} residents ({C(M.Lst(most))}).",
                "What is heat exposure?", "Where to act first?");
            a.Block = most;
            return a;
        }

        AssistantAnswer Exposure()
        {
            float e0 = M.TotalExposure(false), e1 = M.TotalExposure();
            return Say("exposure",
                $"<b>Heat exposure</b> = residents × how much hotter their block is than the typical block ({C(Ref)}), " +
                "summed over blocks, in person·°C. A block at or below typical counts zero; so does an empty block.\n" +
                $"Today: {e0:N0} person·°C." +
                (M.HasPlan ? $" With your plan: {Good($"{e1:N0}")} ({Good($"−{100f * (e0 - e1) / Mathf.Max(1f, e0):0}%")})." : "") +
                "\nThe typical block is the median surface temperature of the area's urban blocks, so about half the blocks start above it.",
                "Where to act first?", "What does my plan do?");
        }

        AssistantAnswer Temperature()
        {
            var valid = Valid.ToList();
            float mean0 = M.MeanLst(false), mean1 = M.MeanLst();
            var lst = valid.Select(M.BaselineLst).OrderBy(x => x).ToList();
            float spread = lst[(int)(lst.Count * 0.9f)] - lst[(int)(lst.Count * 0.1f)];
            return Say("temperature",
                $"Summer surface temperature (median of 2023–25 Landsat 8/9 daytime scenes, ~10:30 local):\n" +
                $"• District mean {C(mean0)}" + (M.HasPlan ? $" → {Good(C(mean1))} with your plan" : "") + "\n" +
                $"• Coolest block {C(lst[0])}, hottest {C(lst[lst.Count - 1])}; the middle 80% of blocks span {spread:0.0} °C\n" +
                $"• Typical block (reference for heat exposure): {C(Ref)}\n" +
                "These are surface, not air, temperatures.",
                "Surface vs air temperature?", "Which blocks are hottest?");
        }

        AssistantAnswer SurfaceVsAir() => Say("surface_air",
            "The map shows <b>land surface temperature</b>: how hot roofs, roads and ground are, measured by Landsat's thermal " +
            "sensor around 10:30 in the morning. On an average summer morning Nasr City's surface is about 13 °C hotter than the " +
            "air measured at Cairo Airport at the same time, and the air peaks later, around 35 °C at 15:00 (see <i>Surface vs " +
            "air temperature</i> in the Heat view's analysis maps). Dark roofs and asphalt run hotter still. Air temperature follows the surface but more weakly, so the cooling shown is surface " +
            "cooling; the air near the ground cools by less. That's why results are given as heat exposure, a comparison between " +
            "blocks, not as a forecast of what a thermometer would read.",
            "How accurate is this?", "What is heat exposure?");

        // Today's Sentinel-2 model where the city has one (v1.11), else the first one.
        float S2Score => D.model.IsV3 ? D.model.r2SpatialCv : D.enmap.r2Sentinel2;

        AssistantAnswer Accuracy()
        {
            var m = D.model;
            string model = M.UsesEnmap && D.HasEnmap
                ? $"The heat model on EnMAP materials{(D.enmap.UsesSpectrum ? " and the full spectrum" : "")} explains {D.enmap.r2Enmap:P0} of the block-to-block differences in surface temperature " +
                  $"(R² {D.enmap.r2Enmap:0.00}, typical error ±{D.enmap.maeEnmap:0.0} °C), tested on 1 km tiles it never saw " +
                  $"(spatial cross-validation). With Sentinel-2 materials: R² {S2Score:0.00}."
                : $"The heat model explains {m.r2SpatialCv:P0} of the block-to-block differences (R² {m.r2SpatialCv:0.00}, " +
                  $"typical error ±{m.maeSpatialCv:0.0} °C), tested on 1 km tiles it never saw (spatial cross-validation, {m.nBlocks:N0} blocks).";
            string quality = D.HasQuality
                ? $"\nData confidence per block: {D.dataQuality.high:P0} high, {D.dataQuality.medium:P0} medium, {D.dataQuality.low:P0} low " +
                  "(building footprints, heights and residents checked against other sources). See the Data confidence view."
                : "";
            string ranges = M.HasRanges && M.HasPlan
                ? "\nPlan results show a range (weak to strong end of each measure's published effect)."
                : "";
            return Say("accuracy",
                $"Status: <color={D.TrustColor}>{D.TrustLabel}</color>. {D.TrustReason}\n" +
                "The temperatures themselves are measured, not modelled. " + model + quality + ranges +
                "\nUse it to compare blocks and plans (screening), not for detailed design.",
                "Which data is used?", "Surface vs air temperature?");
        }

        AssistantAnswer Sources()
        {
            var lines = new List<string>();
            if (D.sources != null)
                foreach (var s in D.sources)
                {
                    int n = s.sceneIds?.Length ?? 0;
                    lines.Add($"• <b>{s.satellite}</b>: {s.use}" + (n > 0 ? $" ({n} scene{(n == 1 ? "" : "s")}" : " (") +
                              (string.IsNullOrEmpty(s.firstDate) ? ")" : $", {s.firstDate} to {s.lastDate})"));
                }
            lines.Add("• <b>Buildings</b>: OpenStreetMap footprints" +
                      (D.dataQuality != null && D.dataQuality.footprintsFilled > 0.005f ? ", gaps filled with Google / Microsoft outlines" : "") +
                      "; heights from OSM tags, else GHSL or a default");
            lines.Add($"• <b>Residents</b>: {ResidentsSource}");
            return Say("sources",
                "Everything comes from free, open data:\n" + string.Join("\n", lines) +
                "\nThe (i) button on the colour key shows the source, dates and resolution of the layer on screen.",
                "How accurate is this?", "What is EnMAP?");
        }

        AssistantAnswer Enmap()
        {
            if (!D.HasEnmap)
                return Say("enmap",
                    "EnMAP is a German hyperspectral satellite: it sees each 30 m pixel in about 220 colours instead of a dozen, " +
                    "which tells roof, sand and asphalt materials apart much better. It isn't processed for this district " +
                    "(it needs a DLR login and a manual download), so materials here come from Sentinel-2.",
                    "Which data is used?", "How accurate is this?");
            var e = D.enmap;
            return Say("enmap",
                $"EnMAP is a German hyperspectral satellite (~220 bands). The scene from {e.acquired} was unmixed into sand, pale roof, " +
                $"dusty roof, asphalt, vegetation and shade with a spectral library of {e.libraryPixels} pixels" +
                (e.LibraryCheckedHere ? " checked by eye." : " borrowed from Cairo (not yet checked here).") +
                $"\nIt explains surface heat better than Sentinel-2: R² {e.r2Enmap:0.00} vs {S2Score:0.00} on held-out tiles. " +
                $"Switch with DATA: EnMAP / Sentinel-2 on the colour key{(M.UsesEnmap ? " (EnMAP is on now)" : "")}.",
                "What are surfaces made of?", "How accurate is this?");
        }

        AssistantAnswer Materials()
        {
            var b = D.blocks;
            var valid = Valid.ToList();
            float Avg(float[] a) => a == null ? 0f : valid.Average(i => Mathf.Max(0f, a[i]));
            string text = M.UsesEnmap && D.HasEnmap
                ? $"Average block surfaces (EnMAP): {Avg(b.enmapSand):P0} sand, {Avg(b.enmapPaleRoof):P0} pale roof, " +
                  $"{Avg(b.enmapDustyRoof):P0} dusty roof, {Avg(b.enmapAsphalt):P0} asphalt, {Avg(b.enmapVegetation):P0} green, {Avg(b.enmapShade):P0} shade."
                : $"Average block surfaces (Sentinel-2): {Avg(b.darkRoofFrac):P0} dark roof, {Avg(b.paleRoofFrac):P0} pale roof, " +
                  $"{Avg(b.darkGroundFrac):P0} dark ground (asphalt), {Avg(b.soilFrac):P0} sand, {Avg(b.vegFrac):P0} green.";
            return Say("materials",
                text + $"\nBuildings cover {Avg(b.roofFrac):P0} of an average block, mean height {valid.Average(i => b.meanHeightM[i]):0} m. " +
                "Dark roofs and asphalt run hottest; that's what cool roofs and pavements target. The Materials view maps it block by block.",
                "Which measure is best?", "What is EnMAP?");
        }

        AssistantAnswer Growth()
        {
            if (!D.HasGrowth)
                return Say("growth", "There's no urban-growth data for this district (it needs Google Open Buildings 2.5D Temporal tiles).",
                           "About this district");
            var g = D.growth;
            return Say("growth",
                $"Building footprint area went from {g.builtFirstKm2:0.00} km² ({g.firstYear}) to {g.builtLastKm2:0.00} km² ({g.lastYear}). " +
                $"{g.newBlocks} blocks were newly built up and {g.denserBlocks} got denser (cover +{g.denserMin:P0} or more). " +
                "The Growth view maps it.", "About this district");
        }

        AssistantAnswer Plan()
        {
            if (!M.HasPlan)
            {
                var t = TargetedFromToday();
                return Say("plan",
                    "There's no plan yet. Paint measures on the map (pick one at the bottom, then left-drag), or open PLAN RESULTS and click " +
                    $"<b>Targeted plan</b>: {M.TargetedPlanName} on the riskiest third ({t.blocks} blocks) would remove about " +
                    $"{Good($"{t.pct:0}%")} of today's heat exposure.",
                    "How do I paint measures?", "Which measure is best?", "Where to act first?");
            }
            var s = PlanSummary.Of(M, "Your plan");
            var removed = M.ExposureRemovedByMeasure();
            float total = removed.Sum();
            string split = total > 0f
                ? "\nShare of the removal: " + string.Join(", ", Enumerable.Range(0, removed.Length).Where(k => removed[k] > 0.005f * total)
                      .OrderByDescending(k => removed[k]).Select(k => $"{MeasureNames[k].ToLowerInvariant()} {removed[k] / total:P0}"))
                : "";
            string cost = s.HasCosts && s.TotalCentral > 0f
                ? $"\nRough cost: {PlanSummary.Money(s.TotalCentral)} (range {PlanSummary.Money(s.TotalLow)}–{PlanSummary.Money(s.TotalHigh)})."
                : "";
            return Say("plan",
                $"Your plan ({s.Measures} on {s.TreatedBlocks} blocks):\n" +
                $"• Heat exposure {s.ExposureBefore:N0} → {Good($"{s.ExposureAfter:N0}")} person·°C: {Good(s.PctText)}\n" +
                $"• Residents in hotter-than-typical blocks {s.AboveBefore:N0} → {Good($"{s.AboveAfter:N0}")}\n" +
                $"• District mean surface {C(s.MeanBefore)} → {Good(C(s.MeanAfter))}" + split + cost +
                $"\nComputed with {s.SourceLabel}.",
                "How much would it cost?", "Which measure is best?", "Compare plan A and B");
        }

        AssistantAnswer Cost()
        {
            var costs = UnitCosts.Load();
            string units = string.Join("\n", Kinds.Select(k =>
            {
                var it = costs.For(k);
                return it == null ? null
                    : $"• {MeasureNames[(int)k]}: {it.central:0.##} {costs.currency} per {(it.unit == "tree" ? "tree" : "m²")} (range {it.low:0.##}–{it.high:0.##}; {it.source}, {it.year})";
            }).Where(x => x != null));
            if (!M.HasPlan)
                return Say("cost", "No plan yet, so nothing to price. Unit costs used:\n" + units,
                           "What does the targeted plan do?", "How do I paint measures?");
            var s = PlanSummary.Of(M, "Your plan");
            if (!s.HasCosts) return Say("cost", "Unit costs aren't complete in this build, so the plan can't be priced.", "What does my plan do?");
            string parts = string.Join("\n", Enumerable.Range(0, PlanSummary.Count).Where(k => s.CostCentral[k] > 0.5f)
                .Select(k => $"• {MeasureNames[k]}: {PlanSummary.Money(s.CostCentral[k])}" +
                             (k == (int)Intervention.Trees && s.Trees >= 1f ? $" (~{s.Trees:N0} trees)" : $" ({s.AreaM2[k]:N0} m²)")));
            string per = s.CostPerResident > 0f ? $"\nAbout {PlanSummary.Money(s.CostPerResident)} per resident taken out of above-typical heat." : "";
            return Say("cost",
                $"Your plan costs about <b>{PlanSummary.Money(s.TotalCentral)}</b> (range {PlanSummary.Money(s.TotalLow)}–{PlanSummary.Money(s.TotalHigh)}):\n" +
                parts + per + "\nPublished unit costs, not local quotes; prices are in their source year.",
                "Which measure is best?", "Compare plan A and B");
        }

        AssistantAnswer Best()
        {
            float before = M.TotalExposure(false);
            var ranked = Kinds.Select(k => (k, pct: before > 0f ? 100f * (before - M.ExposureIfEverywhere(k)) / before : 0f))
                              .OrderByDescending(x => x.pct).ToList();
            var lines = ranked.Select((x, i) => $"{i + 1}. {MeasureNames[(int)x.k]}: −{x.pct:0}%");
            var t = TargetedFromToday();
            return Say("best",
                "Each measure on its own, in every block at full adoption (share of today's heat exposure removed):\n" +
                string.Join("\n", lines) +
                $"\nHere {MeasureNames[(int)ranked[0].k].ToLowerInvariant()} do the most. Combining measures on the riskiest blocks is usually " +
                $"best value: the targeted plan ({M.TargetedPlanName} on a third of the blocks) gets {Good($"−{t.pct:0}%")}." +
                $"\nFigures use {(M.UsesEnmap ? "EnMAP" : "Sentinel-2")} materials.",
                "How much would it cost?", $"Tell me about {MeasureNames[(int)ranked[0].k].ToLowerInvariant()}");
        }

        AssistantAnswer Measure(Intervention k)
        {
            float before = M.TotalExposure(false);
            float pct = before > 0f ? 100f * (before - M.ExposureIfEverywhere(k)) / before : 0f;
            var it = UnitCosts.Load().For(k, M.Coating);
            string cost = it == null ? "" : $" Cost about {it.central:0.##} {UnitCosts.Load().currency} per {(it.unit == "tree" ? "tree" : "m²")}.";
            string what = k switch
            {
                Intervention.CoolRoof =>
                    $"<b>Cool roofs</b>: reflective white coating on roofs (albedo {M.CoatingAlbedo:0.00}" +
                    (M.UsesCoolingPaint ? ", cooling paint: a scenario from field trials"
                     : M.Coating == RoofCoating.HighPerformance ? ", high-performance paint" : ", standard white; press C for cooling paint") +
                    $"). A block whose whole area were dark roof would cool by {-M.CoolRoofDarkDelta:0.0} °C; pale roofs gain less ({-M.CoolRoofPaleDelta:0.0} °C).",
                Intervention.Trees =>
                    $"<b>Street trees</b>: shade trees over asphalt, up to {M.TreeMaxShare:P0} of a block's dark ground. " +
                    $"Per unit of block area planted: {M.TreesDelta:0.0} °C.",
                Intervention.CoolPavement =>
                    $"<b>Cool pavements</b>: reflective coating on asphalt and dark ground. Per unit of block area coated: {M.CoolPavementDelta:0.0} °C.",
                Intervention.ShadeCanopy =>
                    $"<b>Shade canopies</b> (scenario): light canopies over up to {InterventionModel.ShadeMaxShare:P0} of a block's dark ground. The ground below is about " +
                    $"{InterventionModel.ShadedGroundLow:0}–{InterventionModel.ShadedGroundHigh:0} °C cooler at the hottest hours (tests in Phoenix), but a satellite sees only the canopy tops: {M.ShadeDelta:0.0} °C per unit of block area.",
                Intervention.StreetWatering =>
                    $"<b>Street watering</b> (scenario): wetting bare asphalt on heatwave days. While wet it is {-M.StreetWateringDelta:0} °C cooler (range 4 to 13, tests in Paris), and needs at least 3.2 litres per m² a day.",
                _ =>
                    $"<b>Pocket parks</b>: greening bare sand, up to {M.ParkMaxShare:P0} of it per block. Per unit of block area greened: {M.PocketParkDelta:0.0} °C.",
            };
            int tool = (int)k;
            return Say("measure_" + k,
                what + cost + $"\nIn every block, on its own, it would remove {Good($"−{pct:0}%")} of today's heat exposure. " +
                $"To use it: choose {MeasureNames[tool].ToUpperInvariant()} at the bottom and left-drag over blocks.",
                "Which measure is best?", "How much would it cost?");
        }

        AssistantAnswer Compare()
        {
            var dash = _dash();
            PlanSummary a = dash?.SavedA, b = dash?.SavedB;
            if (a == null && b == null)
                return Say("compare",
                    "No saved plans yet. Open PLAN RESULTS → Compare, press <b>Save A</b> for the plan on screen, change the plan, " +
                    "then <b>Save B</b>. The page lines them up against today, and the COMPARE row on the colour key swipes between them.",
                    "What does my plan do?", "How do I use before/after?");
            string Line(string n, PlanSummary s) => s == null ? $"• {n}: not saved"
                : $"• {n} ({s.Measures}, {s.TreatedBlocks} blocks): {Good(s.PctText)} exposure" +
                  (s.HasCosts && s.TotalCentral > 0f ? $", {PlanSummary.Money(s.TotalCentral)}" : "") +
                  (s.CostPerResident > 0f ? $", {PlanSummary.Money(s.CostPerResident)}/resident" : "");
            string verdict = "";
            if (a != null && b != null)
            {
                var better = a.Pct >= b.Pct ? ("A", a, b) : ("B", b, a);
                verdict = $"\nPlan {better.Item1} removes more ({better.Item2.Pct:0}% vs {better.Item3.Pct:0}%).";
                if (a.CostPerResident > 0f && b.CostPerResident > 0f)
                    verdict += $" Better value per resident: plan {(a.CostPerResident <= b.CostPerResident ? "A" : "B")}.";
            }
            return Say("compare", "Saved plans:\n" + Line("Plan A", a) + "\n" + Line("Plan B", b) + verdict,
                       "How much would it cost?", "How do I use before/after?");
        }

        AssistantAnswer Block(int named)
        {
            int b = named >= 0 ? named : _pinned() >= 0 ? _pinned() : _hovered();
            if (b < 0 || !M.IsValid(b))
                return Say("block",
                    b >= 0 ? $"Block {Rc(b)} has no data (outside the urban area or no satellite reading)."
                           : "Which block? Click one on the map to pin it, then ask again, or name it like \"block R12 C30\".",
                    "Which blocks are hottest?", "Where to act first?");
            var d = D;
            float t0 = M.BaselineLst(b), t1 = M.Lst(b);
            var valid = Valid.ToList();
            int rank = valid.Count(i => M.BaselineLst(i) < t0) * 100 / Mathf.Max(1, valid.Count);
            string now = t1 < t0 - 0.01f ? $" → {Good(C(t1))} with your plan" : "";
            string conf = d.HasQuality ? "\n" + Regex.Replace(DistrictUI.ConfidenceText(d, b), "<.*?>", "") : "";
            string note = DistrictUI.TreatNote(M, d, b);
            float e0 = M.Exposure(b, false);
            string verdict = e0 <= 0f
                ? (M.Residents(b) < 1f ? "No residents, so no heat exposure here." : "At or below the typical block: no excess heat.")
                : $"Heat exposure {e0:N0} person·°C" + (M.Exposure(b) < e0 - 0.5f ? $" → {Good($"{M.Exposure(b):N0}")}" : "") + ".";
            var best = Kinds.OrderBy(k => M.FullAdoptionDelta(k, b)).First();
            float bestDelta = M.FullAdoptionDelta(best, b);
            string advice = bestDelta < -0.1f
                ? $"\nBest single measure here: {MeasureNames[(int)best].ToLowerInvariant()} ({bestDelta:0.0} °C at full adoption)."
                : "";
            var a = Say("block",
                $"<b>Block {Rc(b)}</b>: surface {C(t0)}{now}, {(t0 - Ref):+0.0;−0.0} °C vs typical; hotter than {rank}% of blocks.\n" +
                $"{M.Residents(b):N0} residents. {verdict}{advice}{conf}" + (note.Length > 0 ? "\n" + note : ""),
                "Where to act first?", "Which measure is best?");
            a.Block = b;
            return a;
        }

        AssistantAnswer HowToPaint() => Say("howto_paint",
            "1. Pick a measure in the bottom dock: COOL ROOF, TREES, COOL PAVEMENT or POCKET PARK.\n" +
            "2. Left-drag over blocks to paint it; right-drag erases. (With PAINT closed, dragging moves the map.) The slider sets the brush size.\n" +
            "3. Rings show what's painted; the cards at the top update live.\n" +
            "Shortcut: PLAN RESULTS → Targeted plan, or Build to choose measures, share of blocks and adoption.",
            "What does my plan do?", "How do I undo?");

        AssistantAnswer HowToSwipe() => Say("howto_swipe",
            "Use the COMPARE row on the colour key (or press B): <b>Swipe</b> drags a divider between before and after, " +
            "<b>Flip</b> toggles them in place (T), <b>2-Up</b> shows both side by side. LEFT SIDE chooses Today, Plan A or Plan B.",
            "Compare plan A and B", "How do I export a report?");

        AssistantAnswer HowToExport() => Say("howto_export",
            "Open PLAN RESULTS → Compare. <b>Report PNG + PDF</b> writes a one-page report of today and your saved plans; " +
            "<b>CSV</b> writes the plan summary and per-block table; <b>Folder</b> opens where they're saved.",
            "Compare plan A and B", "How much would it cost?");

        AssistantAnswer HowToAnalyze() => Say("howto_analyze",
            "Press GLOBE (top left) and search any place. Cities already analysed open straight away. For a new place, " +
            "<b>ANALYZE</b> first checks the archive (Landsat and Sentinel-2 summer scenes, OSM buildings, WorldPop). On a PC with the " +
            "analysis set up, RUN ANALYSIS builds the district in about 20–30 minutes; otherwise SAVE REQUEST records it. " +
            "The analysis needs internet; I don't.",
            "Which data is used?", "About this district");

        AssistantAnswer HowToViews() => Say("howto_views",
            "Views (left side): <b>Materials</b> what surfaces are made of; <b>Surface heat</b> measured summer temperature; " +
            "<b>Heat risk</b> heat exposure (heat × residents); " + (D.HasGrowth ? "<b>Growth</b> urban growth; " : "") +
            (D.HasQuality ? "<b>Data confidence</b> how sure each block's inputs are. " : "") +
            "The colour key on the right explains the colours; its (i) button gives the source and dates.",
            "What is heat exposure?", "How accurate is this?");

        AssistantAnswer HowToKeys() => Say("howto_keys",
            "Mouse: left-drag moves the map · right-drag turns it · with PAINT open they paint and erase (M switches) · ALT+drag or Q/E rotate · scroll zoom · W A S D move.\n" +
            "Keys: 1 / 2 / 3 camera 3D / top / low · CTRL+Z undo · P plan results · C roof coating · B before/after · T flip · H hide panels · F11 fullscreen · ESC unpin.",
            "How do I paint measures?", "What can I ask?");

        AssistantAnswer App() => Say("app",
            "Cool Cairo finds where summer heat hits people hardest, block by block, and tests cooling plans before anyone builds them. " +
            "It combines satellite surface temperature (Landsat), materials (Sentinel-2, EnMAP), buildings (OpenStreetMap) and residents " +
            "(WorldPop) in a 3D district, then lets you paint cool roofs, trees, cool pavements and pocket parks and see the effect and cost.",
            "About this district", "What can I ask?");

        AssistantAnswer Fallback() => Say("fallback",
            "I don't have an answer for that. I only know this district, the plan and the app. Try one of these, or ask \"what can I ask?\".",
            Starters);
    }
}
