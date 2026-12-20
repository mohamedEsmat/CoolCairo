using System.Collections;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for the cooling-paint scenario. Starts and ends with standard white paint.
    public partial class SelfTest
    {
        IEnumerator CoolingPaintChecks(InterventionModel model, int blockCount, float standardExposure, float standardDusty)
        {
            string button = PlanDashboard.RoofPaintPrefix;
            var white = PlanSummary.Of(model, "white");
            Button(button + RoofCoating.CoolingPaint).onClick.Invoke();
            yield return null;
            yield return null;
            var paint = PlanSummary.Of(model, "paint");
            float gain = InterventionModel.CoolingPaintAlbedo - model.DarkRoofAlbedo;
            Check("paint: the ROOF PAINT button switches to cooling paint, with its published block effect",
                  model.UsesCoolingPaint && Mathf.Abs(model.CoolRoofDarkDelta - InterventionModel.CoolingPaintDtsPerAlbedo * gain) < 1e-3f &&
                  model.CoolRoofDarkDelta < standardDusty - 1f,
                  $"{standardDusty:0.0} → {model.CoolRoofDarkDelta:0.0} °C per unit of dusty roof (albedo {model.DarkRoofAlbedo:0.00})");
            Check("paint: lowers exposure and the district average more than white paint",
                  model.TotalExposure() < standardExposure && paint.MeanAfter < white.MeanAfter,
                  $"exposure {standardExposure:N0} → {model.TotalExposure():N0}; mean {white.MeanAfter:0.00} → {paint.MeanAfter:0.00} °C; range {paint.RangeText}");
            float weak = model.AtEnd(EffectEnd.Weak, () => model.CoolRoofDarkDelta);
            Check("paint: the weak end uses white paint's sensitivity",
                  Mathf.Abs(weak - InterventionModel.DtsPerAlbedo * gain) < 1e-3f, $"{weak:0.00}");
            Check("paint: the roof itself is 10 to 24 °C cooler, and only cooling paint shows it",
                  paint.RoofDelta < -10f && paint.RoofDelta > -24f && white.RoofDelta == 0f, $"{paint.RoofDelta:0.0} °C");
            Check("paint: saves more air-conditioning power than white, and costs more",
                  paint.HasPower && white.PowerLow > 0f && paint.PowerLow > white.PowerLow && paint.TotalCentral > white.TotalCentral,
                  $"{white.PowerText} → {paint.PowerText}; {white.CostText} → {paint.CostText}");
            Check("paint: the hint calls it a scenario", Text(HudStyle.ToolHint).Contains("Scenario"), Text(HudStyle.ToolHint));
            int most = Enumerable.Range(0, blockCount).OrderByDescending(b => model.RoofCoatedFrac(b)).First();
            float block = model.MeasureDelta(Intervention.CoolRoof, most), roofs = model.PaintedRoofDelta(most);
            Check("paint: a block cools less than its roofs do",
                  roofs < -10f && block < 0f && block > roofs, $"block {most}: {block:0.0} °C, its roofs {roofs:0.0} °C");
            Button(button + RoofCoating.Standard).onClick.Invoke();
            yield return null;
            Check("paint: white gives the standard plan back exactly",
                  model.Coating == RoofCoating.Standard && Mathf.Abs(model.TotalExposure() - standardExposure) < 1e-3f);
        }
    }
}
