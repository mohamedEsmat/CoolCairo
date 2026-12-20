using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace CoolCairo
{
    // Times painting with the largest brush, for every measure, cooling paint and the eraser.
    // Used by the self-test and by `-demoview brushspeed`, which also times each listener.
    public static class BrushSpeed
    {
        public class Result { public string Name; public float Median, P95, Work; }

        public static IEnumerator Run(DistrictView d, List<Result> results, bool perBlock = false, int frames = 45)
        {
            var brush = UnityEngine.Object.FindFirstObjectByType<InterventionBrush>();
            var model = d.Model;
            var keepTool = brush.Tool;
            int keepRadius = brush.Radius;
            var keepCoating = model.Coating;
            var keep = model.Capture();
            model.ResetAll();
            brush.Radius = 5;
            var cases = new List<(string name, Intervention tool, RoofCoating coating, float amount)>
            {
                ("cool roofs, white", Intervention.CoolRoof, RoofCoating.Standard, 0.03f),
                ("cool roofs, cooling paint", Intervention.CoolRoof, RoofCoating.CoolingPaint, 0.03f),
                ("street trees", Intervention.Trees, RoofCoating.Standard, 0.03f),
                ("cool pavement", Intervention.CoolPavement, RoofCoating.Standard, 0.03f),
                ("pocket parks", Intervention.PocketPark, RoofCoating.Standard, 0.03f),
                ("shade canopies", Intervention.ShadeCanopy, RoofCoating.Standard, 0.03f),
                ("street watering", Intervention.StreetWatering, RoofCoating.Standard, 0.03f),
                ("erase trees", Intervention.Trees, RoofCoating.Standard, -0.03f),
            };
            foreach (var (name, tool, coating, amount) in cases)
            {
                brush.Tool = tool;
                model.Coating = coating;
                for (int i = 0; i < 5; i++) yield return null;
                var times = new List<float>();
                var work = new List<float>();
                var watch = new Stopwatch();
                for (int i = 0; i < frames; i++)
                {
                    // A stroke that wanders over the middle of the district.
                    int row = 6 + i % 12, col = 6 + i / 4 % 12;
                    int centre = row * d.Data.cols + col;
                    watch.Restart();
                    if (perBlock) foreach (int b in brush.Footprint(centre)) model.Apply(tool, b, amount);
                    else brush.PaintAround(centre, amount);
                    work.Add((float)watch.Elapsed.TotalMilliseconds);
                    yield return null;
                    times.Add(Time.unscaledDeltaTime * 1000f);
                }
                times.Sort();
                work.Sort();
                results.Add(new Result
                {
                    Name = name, Median = times[times.Count / 2], P95 = times[(int)(times.Count * 0.95f)], Work = work[work.Count / 2],
                });
            }
            brush.Tool = keepTool;
            brush.Radius = keepRadius;
            model.Restore(keep);
            model.Coating = keepCoating;
            yield return null;
        }

        // How long each listener of the model takes for one change (median of 15).
        public static string Listeners(InterventionModel model)
        {
            var field = typeof(InterventionModel).GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic);
            var all = ((Action)field.GetValue(model)).GetInvocationList().Cast<Action>();
            var lines = new List<string>();
            foreach (var a in all)
            {
                var ms = new List<double>();
                for (int i = 0; i < 15; i++)
                {
                    var w = Stopwatch.StartNew();
                    a();
                    ms.Add(w.Elapsed.TotalMilliseconds);
                }
                ms.Sort();
                lines.Add($"{a.Method.DeclaringType?.Name}.{a.Method.Name} {ms[7]:0.00} ms");
            }
            return string.Join("; ", lines);
        }

        public static void Log(string title, List<Result> results)
        {
            foreach (var r in results)
                Debug.Log($"[BrushSpeed] {title} | {r.Name} | frame median {r.Median:0.0} ms, p95 {r.P95:0.0} ms | painting work {r.Work:0.0} ms");
        }
    }
}
