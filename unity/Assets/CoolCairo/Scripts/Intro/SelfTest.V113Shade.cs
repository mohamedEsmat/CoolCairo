using System.Collections;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for the shade, street-watering and Maximum cooling scenarios.
    // Starts and ends with the standard plan and white paint.
    public partial class SelfTest
    {
        IEnumerator ShadeAndWateringChecks(DistrictView d, InterventionModel model, float standardExposure)
        {
            var keep = model.Capture();
            var brush = FindFirstObjectByType<InterventionBrush>();
            var trees = FindFirstObjectByType<TreeLayer>();
            var keepTool = brush.Tool;
            int blocks = d.Data.BlockCount;
            Check("shade: a standard plan is not a scenario", !model.IsScenario && model.ScenarioName == "", model.ScenarioName);

            Button(HudStyle.ToolButtonPrefix + Intervention.ShadeCanopy).onClick.Invoke();
            yield return null;
            string shadeHint = Text(HudStyle.ToolHint);
            bool shadeTool = brush.Tool == Intervention.ShadeCanopy;
            Button(HudStyle.ToolButtonPrefix + Intervention.StreetWatering).onClick.Invoke();
            yield return null;
            Check("shade: the SHADE and WATER tools work, and their hints say scenario",
                  shadeTool && brush.Tool == Intervention.StreetWatering && shadeHint.Contains("Scenario") && shadeHint.Contains("16–26") &&
                  Text(HudStyle.ToolHint).Contains("Scenario"), shadeHint);

            model.ResetAll();
            int b = Enumerable.Range(0, blocks).Where(model.IsValid).OrderByDescending(model.DarkGroundArea).First();
            float dark = model.DarkGroundArea(b);
            model.Apply(Intervention.ShadeCanopy, b, 1f);
            yield return null;
            yield return null;
            Check("shade: canopies cover 30% of the asphalt, cool the block by their lighter top, and stand on the map",
                  Mathf.Abs(model.ShadedFrac(b) - 0.30f * dark) < 1e-5f && trees.CanopyCount > 0 &&
                  Mathf.Abs(model.DeltaLst(b) - InterventionModel.DtsPerAlbedo * (InterventionModel.CanopyAlbedo - model.AsphaltAlbedo) * 0.30f * dark) < 1e-4f,
                  $"block {b}: {model.DeltaLst(b):0.00} °C, {trees.CanopyCount} canopies");

            foreach (var k in new[] { Intervention.Trees, Intervention.CoolPavement, Intervention.StreetWatering }) model.Apply(k, b, 0.6f);
            float used = model.TreePlantedFrac(b) + model.ShadedFrac(b) + model.PavementCoatedFrac(b) + model.WateredFrac(b);
            float parts = System.Enum.GetValues(typeof(Intervention)).Cast<Intervention>().Sum(k => model.MeasureDelta(k, b));
            float wet = model.WateredFrac(b) * model.StreetWateringDelta;
            Check("shade: the street measures share the asphalt without counting any of it twice",
                  used <= dark + 1e-5f && model.WateredFrac(b) > 0f && Mathf.Abs(parts - model.DeltaLst(b)) < 1e-4f &&
                  Mathf.Abs(wet - model.MeasureDelta(Intervention.StreetWatering, b)) < 1e-4f, $"{used:0.000} of {dark:0.000}");

            model.ResetAll();
            model.Apply(Intervention.StreetWatering, b, 1f);
            var s = PlanSummary.Of(model, "wet");
            Check("watering: counts at least 3.2 litres per m² a day, and no capital cost",
                  s.TotalWaterLow >= s.AreaM2[5] * 3.2f / 1000f - 1e-3f && s.TotalWaterHigh > s.TotalWaterLow && s.TotalHigh == 0f && s.HasCosts,
                  $"{s.AreaM2[5]:N0} m², {s.WaterText}");
            var (weak, strong) = model.DeltaRange(b);
            Check("watering: its range runs from 4 to 13 °C on the wet asphalt",
                  Mathf.Abs(weak - InterventionModel.WateringDeltaWeak * dark) < 1e-3f && Mathf.Abs(strong - InterventionModel.WateringDeltaStrong * dark) < 1e-3f,
                  $"{weak:0.0} to {strong:0.0} °C");

            // Maximum cooling, against the targeted plan with the same paint; one Undo takes it all back.
            model.ResetAll();
            model.Coating = RoofCoating.CoolingPaint;
            model.ApplyTargetedPlan();
            var paint = PlanSummary.Of(model, "paint");
            model.ResetAll();
            model.Coating = RoofCoating.Standard;
            Button(PlanDashboard.MaximumName).onClick.Invoke();
            yield return null;
            var max = PlanSummary.Of(model, "maximum");
            Debug.Log($"[SelfTest] maximum plan: treated {model.TreatedCooling()}, mean {max.MeanBefore:0.00} → {max.MeanAfter:0.00}, {max.PctText}, {max.CostText}, {max.WaterText}, {max.Measures}; " +
                      $"targeted with cooling paint: mean {paint.MeanAfter:0.00}, {paint.PctText}, {paint.CostText}");
            Check("maximum: cools more than the targeted plan with cooling paint, and is named a scenario",
                  max.MeanAfter < paint.MeanAfter && max.Pct >= paint.Pct && model.UsesCoolingPaint && !max.Waters && max.Shades &&
                  model.ScenarioName == "paint + shade" && max.SourceLabel.Contains("shade (scenario)"),
                  $"mean {paint.MeanAfter:0.00} → {max.MeanAfter:0.00} °C; {model.ScenarioName}");
            model.Undo();
            Check("maximum: one Undo takes back the plan and the paint", !model.HasPlan && model.Coating == RoofCoating.Standard);

            model.Restore(keep);
            brush.Tool = keepTool;
            yield return null;
            Check("shade: the standard plan comes back exactly", Mathf.Abs(model.TotalExposure() - standardExposure) < 1e-3f && !model.IsScenario);
        }
    }
}
