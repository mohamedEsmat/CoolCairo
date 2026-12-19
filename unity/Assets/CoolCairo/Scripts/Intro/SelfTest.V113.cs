using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for Plan Review (first version): New Cairo opens, the app's scores match the
    // Python model, drawing, suggestions and closing work. Runs last: it leaves the app in New Cairo.
    public partial class SelfTest
    {
        IEnumerator OpenCity(string key, string district)
        {
            Button(HudStyle.GlobeButton).onClick.Invoke();
            IntroController intro = null;
            float waited = 0f;
            while (((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) && waited < 20f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            intro?.ChooseCity(Array.FindIndex(CityCatalog.All, c => c.Key == key));
            intro?.SkipIntro();
            DistrictView d = null;
            waited = 0f;
            while (((d = FindFirstObjectByType<DistrictView>()) == null || d.Model == null || d.Data.name != district) && waited < 60f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            yield return null;
            yield return null;
        }

        IEnumerator PlanReviewMode()
        {
            Check("plan review: other cities do not offer it",
                  !FindFirstObjectByType<PlanReview>().Available && Find(PlanReview.StartName) == null, "Casablanca");
            yield return OpenCity("newcairo", "New Cairo");
            var d = FindFirstObjectByType<DistrictView>();
            var review = FindFirstObjectByType<PlanReview>();
            bool open = d != null && d.Data.name == "New Cairo" && review != null && review.Available;
            Check("plan review: New Cairo opens from the city list and offers it, marked in development",
                  open && Find(PlanReview.StartName).activeInHierarchy &&
                  Find(PlanReview.StartName).GetComponentInChildren<TMPro.TextMeshProUGUI>().text.Contains("in development"),
                  d == null ? "no district" : d.Data.name);
            if (!open) yield break;
            var m = review.Model;
            Button(PlanReview.StartName).onClick.Invoke();
            yield return null;
            Check("plan review: it opens on the photo with the paint tools off and asks for more blocks",
                  review.Running && InterventionBrush.Suspended && d.PhotoGround == d.HasPhoto && review.Result == null &&
                  Text(PlanReview.ScoreName).Contains($"Draw {m.Data.minBlocks} more"), Text(PlanReview.ScoreName));

            // The plan Python also scored: every block's value and the score must agree.
            var t = m.Data.selftest;
            var blocks = t.blocks.Select(m.FromGlobal).ToArray();
            review.Paint(blocks.Select((b, i) => (b, t.types[i])));
            var r = review.Result;
            double worst = r == null ? 99 : Enumerable.Range(0, blocks.Length).Max(i => Math.Abs(r.Lst[r.Site.IndexOf(blocks[i])] - t.lstC[i]));
            Check("plan review: the app's live model matches the Python model on a drawn plan (0.001 °C, same score)",
                  r != null && blocks.All(b => b >= 0) && r.Site.Count == blocks.Length && worst < 1e-3 && r.Score == t.score,
                  r == null ? "no result" : $"worst {worst:0.00000} °C, score {r.Score} vs {t.score}, {r.Site.Count} of {blocks.Length} blocks");

            int Uniform(int type)
            {
                review.Paint(blocks.Select(b => (b, type)));
                return review.Result.Score;
            }
            int park = Uniform(PlanReviewModel.Park), villas = Uniform(PlanReviewModel.Villas),
                dense = Uniform(PlanReviewModel.DenseApartments), asphalt = Uniform(PlanReviewModel.Asphalt);
            Check("plan review: a park scores best, then villas, dense apartments and a car park",
                  park > villas && villas > dense && dense > asphalt, $"{park} > {villas} > {dense} > {asphalt}");

            Button(PlanReview.ExampleName).onClick.Invoke();
            r = review.Result;
            int drawn = r.Score;
            Check("plan review: the example plan gets a score, reasons, hot spots and priced suggestions",
                  Text(PlanReview.ScoreName).Contains(drawn.ToString()) && Text(PlanReview.ReasonName).Length > 10 &&
                  r.HotSpots.Count == Mathf.CeilToInt(r.Site.Count / 3f) && r.Fixes.Count == 4 &&
                  r.Fixes.All(f => f.CostHigh > f.CostLow && f.CostLow > 0f) && review.DrawnVertices > 0,
                  $"score {drawn}; {Text(PlanReview.ReasonName)}; {r.Fixes.Count} suggestions");
            var lst = r.HotSpots.Select(b => r.Lst[r.Site.IndexOf(b)]).ToList();
            Button(PlanReview.HeatViewName).onClick.Invoke();
            var marked = FindFirstObjectByType<BlockHighlight>().MarkedBlocks;
            Check("plan review: 'Show hot spots' outlines the plan's hottest third",
                  review.HeatShown && marked.SequenceEqual(r.HotSpots) && lst.Min() >= r.Lst.Where((_, i) => !r.HotSpots.Contains(r.Site[i])).Max() - 1e-9,
                  $"{marked.Count} blocks");
            Button(PlanReview.PlanViewName).onClick.Invoke();

            // Each suggestion: the score it promises is the score it gives; none makes the plan worse.
            string off = "";
            foreach (PlanFix f in Enum.GetValues(typeof(PlanFix)))
            {
                int promised = review.Result.Fixes.First(x => x.Kind == f).ScoreWith;
                Button(PlanReview.FixPrefix + f).onClick.Invoke();
                int got = review.Result.Score;
                if (got != promised || got < drawn || !m.FixOn(f)) off += $"{f}: {promised} promised, {got} given; ";
                Button(PlanReview.FixPrefix + f).onClick.Invoke();
                if (review.Result.Score != drawn) off += $"{f} off: {review.Result.Score}; ";
            }
            Check("plan review: each suggestion gives the score it promises, and dropping it restores the plan", off == "", off);
            foreach (PlanFix f in Enum.GetValues(typeof(PlanFix))) Button(PlanReview.FixPrefix + f).onClick.Invoke();
            Check("plan review: all changes together raise the score, with the first score kept beside it",
                  review.Result.Score > drawn && review.Result.ScoreAsDrawn == drawn && Text(PlanReview.ScoreName).Contains($"as drawn: {drawn}") &&
                  Text(PlanReview.TotalName).Contains("All changes"), $"{drawn} -> {review.Result.Score}; {Text(PlanReview.TotalName)}");

            int built = Enumerable.Range(0, d.Data.BlockCount).First(b => !m.CanBuild(b));
            int count = m.Count;
            Check("plan review: land that is already built cannot be drawn on", !m.Set(built, 0) && m.Count == count, $"block {built}");
            Check("plan review: it says it is a ranking in development, with the test behind it",
                  Text(PlanReview.NoteName).Contains("not a temperature forecast") && Text(PlanReview.NoteName).Contains("31 real"), Text(PlanReview.NoteName));
            Button(PlanReview.ClearName).onClick.Invoke();
            Button(PlanReview.CloseName).onClick.Invoke();
            yield return null;
            Check("plan review: × puts the map and its panels back",
                  !review.Running && m.Count == 0 && !InterventionBrush.Suspended && !d.PhotoGround &&
                  !Find(PlanReview.PanelName).activeSelf && Find(HudStyle.Kpis).transform.localScale.x > 0.5f &&
                  Find(HudStyle.Legend).transform.localScale.x > 0.5f && Find(GameDock.ButtonPrefix + "View").activeSelf, $"running {review.Running}, {m.Count} blocks");
        }
    }
}
