using System;
using System.Collections;
using System.IO;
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
            yield return MasterplanChecks(d, review);
            Button(PlanReview.CloseName).onClick.Invoke();
            yield return null;
            Check("plan review: × puts the map and its panels back",
                  !review.Running && m.Count == 0 && !InterventionBrush.Suspended && !d.PhotoGround &&
                  !Find(PlanReview.PanelName).activeSelf && Find(HudStyle.Kpis).transform.localScale.x > 0.5f &&
                  Find(HudStyle.Legend).transform.localScale.x > 0.5f && Find(GameDock.ButtonPrefix + "View").activeSelf, $"running {review.Running}, {m.Count} blocks");
        }

        // Opening a real drawing: the example that ships with the app, a GeoJSON with map
        // coordinates, and files that cannot be used.
        IEnumerator MasterplanChecks(DistrictView d, PlanReview review)
        {
            var m = review.Model;
            string example = Path.Combine(PlanReview.DrawingsFolder, "Example_compound.dxf");
            bool opened = review.OpenDrawing(example);
            yield return null;
            var i = review.Import;
            var r = review.Result;
            Check("masterplan: the example DXF opens on empty land and gets a score",
                  opened && r != null && m.Imported && i.Blocks.Count == 30 && i.BuiltAlready == 0 && i.OutsideBlocks == 0 &&
                  r.Site.SequenceEqual(i.Blocks.Keys.OrderBy(b => b)) && review.DrawnVertices > 1000 && Text(PlanReview.FileTextName).Contains("Example_compound.dxf"),
                  r == null ? Text(PlanReview.ScoreName) : $"score {r.Score}, {i.Blocks.Count} blocks, {review.DrawnVertices} vertices");
            if (r == null) yield break;
            var layers = i.Plan.Layers.ToDictionary(l => l.Name, l => l.Surface);
            Check("masterplan: layers are recognised by name, heights from 'G+4', the frame is left out",
                  layers["A-BLDG-VILLAS G+1"] == PlanSurface.Building && layers["A-ROAD-ASPHALT"] == PlanSurface.Paving && layers["L-TREES"] == PlanSurface.Green &&
                  layers["SITE_BOUNDARY"] == PlanSurface.SiteEdge && layers["TITLE-FRAME"] == PlanSurface.Ignore && i.BuildingsNoHeight == 0 && i.Buildings == 73 &&
                  i.Plan.Shapes.Where(s => s.Layer == "A-BLDG-APARTMENTS G+4").All(s => Math.Abs(s.HeightM - 16) < 0.01), $"{layers.Count} layers, {i.Buildings} buildings");
            // The outlines in the file add up to 37,104 m2.
            double roofs = i.Blocks.Values.Sum(x => x[4]) * d.Data.blockSize * d.Data.blockSize;
            Check("masterplan: the roof area scored is the roof area drawn (within 5%)", Math.Abs(roofs / 37104 - 1) < 0.05, $"{roofs:N0} of 37,104 m2");
            int first = r.Score;
            string off = "";
            foreach (PlanFix f in Enum.GetValues(typeof(PlanFix)))
            {
                var fix = review.Result.Fixes.FirstOrDefault(x => x.Kind == f);
                if (fix == null) continue;
                Button(PlanReview.FixPrefix + f).onClick.Invoke();
                if (review.Result.Score != fix.ScoreWith || review.Result.Score < first) off += $"{f}: {fix.ScoreWith} promised, {review.Result.Score} given; ";
                Button(PlanReview.FixPrefix + f).onClick.Invoke();
            }
            Check("masterplan: the suggestions work on a drawing too and give the score they promise",
                  off == "" && review.Result.Score == first && review.Result.Fixes.Count >= 3, off + $"{review.Result.Fixes.Count} suggestions");

            // Without its landscape layers the drawing must say the score is rough, and score no better.
            foreach (string name in new[] { "L-PARK", "L-GARDEN", "L-TREES" })
                while (i.Plan.Layers.First(l => l.Name == name).Surface != PlanSurface.Ignore) review.CycleLayer(i.Plan.Layers.FindIndex(l => l.Name == name));
            Check("masterplan: changing a layer rescores; with no greenery drawn it warns that the score is rough",
                  review.Result.Score <= first && Find(PlanReview.WarnName).activeSelf && Text(PlanReview.WarnName).Contains("No greenery"), $"{first} -> {review.Result.Score}; {Text(PlanReview.WarnName)}");
            int yards = review.Result.Score;
            Button(PlanReview.RestName).onClick.Invoke();
            Check("masterplan: bare sand instead of yards scores worse", i.Rest == MasterplanImport.Undrawn.Sand && review.Result.Score < yards, $"{yards} -> {review.Result.Score}");
            var before = i.Blocks.Keys.OrderBy(b => b).ToList();
            Button(PlanReview.MovePrefix + "North").onClick.Invoke();
            Button(PlanReview.MovePrefix + "South").onClick.Invoke();
            Check("masterplan: moved north and back south, it stands where it was", i.Blocks.Keys.OrderBy(b => b).SequenceEqual(before), $"{before.Count} blocks");

            string folder = Path.Combine(Application.temporaryCachePath, "masterplan-test");
            Directory.CreateDirectory(folder);
            string bad = Path.Combine(folder, "plan.dwg");
            File.WriteAllText(bad, "AC1032");
            bool dwg = review.OpenDrawing(bad);
            string said = Text(PlanReview.ScoreName);
            File.WriteAllText(bad = Path.Combine(folder, "broken.dxf"), "hello\nworld\n");
            bool broken = review.OpenDrawing(bad);
            Check("masterplan: a DWG is refused with the way out, a broken file with a reason, and the open drawing stays",
                  !dwg && said.Contains("Save As, DXF") && !broken && Text(PlanReview.ScoreName).Contains("not a readable") && review.Import == i, said);

            // 4 x 4 blocks of lawn with one building each, in longitude and latitude, over the example site.
            int corner = before[0];
            double s0 = d.Data.blockSize, x0 = d.Data.originX + corner % d.Data.cols * s0, y0 = d.Data.originY + corner / d.Data.cols * s0;
            string Ring(double x, double y, double w, double h) => "[[" + string.Join(",", new[] { (x, y), (x + w, y), (x + w, y + h), (x, y + h), (x, y) }.Select(q =>
            {
                PlanTools.UtmToLonLat(d.Data.crs, q.Item1, q.Item2, out double lon, out double lat);
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, "[{0:R},{1:R}]", lon, lat);
            })) + "]]";
            var features = new System.Collections.Generic.List<string> { "{\"type\":\"Feature\",\"properties\":{\"landuse\":\"grass\"},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":" + Ring(x0, y0, 4 * s0, 4 * s0) + "}}" };
            for (int k = 0; k < 16; k++)
                features.Add("{\"type\":\"Feature\",\"properties\":{\"building\":\"yes\",\"building:levels\":\"4\"},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":" + Ring(x0 + k % 4 * s0 + 30, y0 + k / 4 * s0 + 30, 30, 30) + "}}");
            string geo = Path.Combine(folder, "plan.geojson");
            File.WriteAllText(geo, "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", features) + "]}");
            bool placed = review.OpenDrawing(geo) && review.Import.Plan.Placed;
            var want = Enumerable.Range(0, 16).Select(k => corner + k % 4 + k / 4 * d.Data.cols).OrderBy(b => b).ToList();
            var got = review.Import.Blocks;
            Check("masterplan: a GeoJSON with map coordinates lands on its own blocks with the right shares",
                  placed && got.Keys.OrderBy(b => b).SequenceEqual(want) && got.Values.All(x => Math.Abs(x[4] - 1.0 / 9) < 0.02 && Math.Abs(x[5] - 12.8) < 0.1) && !Find(PlanReview.MovePrefix + "North").activeInHierarchy,
                  $"{got.Count} blocks, roof share {got.Values.First()[4]:0.000}, {got.Values.First()[5]:0.0} m");
            Directory.Delete(folder, true);
            Button(PlanReview.CloseFileName).onClick.Invoke();
            Check("masterplan: closing the drawing brings the block types back", review.Import == null && m.Count == 0 && Find(PlanReview.TypePrefix + "0").activeInHierarchy, $"{m.Count} blocks");
        }
    }
}
