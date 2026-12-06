using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for the app v1.5 features (branch v1.5-features). Each leaves the app as
    // it found it: default view, default colours, no plan.
    public partial class SelfTest
    {
        IEnumerator V15(DistrictView d, DistrictUI ui)
        {
            yield return ReportScope(d);
            yield return HeatIsland(d, ui);
            yield return RiskClasses(d);
        }

        // 1. The plan report says what the numbers are for.
        IEnumerator ReportScope(DistrictView d)
        {
            var font = FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None).First().font;
            var page = ReportPage.Build(d, Texture2D.whiteTexture, new[] { PlanSummary.Of(d.Model, "Current plan") }, font, font, null);
            string all = string.Join("\n", page.GetComponentsInChildren<TextMeshProUGUI>(true).Select(t => t.text));
            Object.Destroy(page);
            Check("v1.5 report: the footer says it is for screening, not detailed design",
                  all.Contains("For screening, not detailed design"), "missing");
            yield return null;
        }

        // 2. Heat-island index in the block card.
        IEnumerator HeatIsland(DistrictView d, DistrictUI ui)
        {
            int hot = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderByDescending(d.Model.BaselineLst).First();
            float cool = ui.CoolTenthC;
            string text = ui.HeatIslandText(hot);
            float expected = d.Model.BaselineLst(hot) - cool;
            Check("v1.5 heat island: the coolest tenth of Nasr City's blocks averages ~43.2 °C, the hottest block's index is its difference",
                  Mathf.Abs(cool - 43.19f) < 0.05f && text.Contains("Heat-island index") && text.Contains($"+{expected:0.0} °C"),
                  $"cool {cool:0.00}, {text}");
            yield return null;
        }

        // 3. Heat-risk classes: smooth by default, five fixed steps, or five equal-count groups.
        IEnumerator RiskClasses(DistrictView d)
        {
            Check("v1.5 classes: the heat-risk view is smooth by default", d.Classing == RiskClassing.Smooth, $"{d.Classing}");
            d.SetMode(ViewMode.Risk);
            yield return null;
            Check("v1.5 classes: the CLASSES row shows in Heat risk", Find(DistrictUI.ClassRow).activeInHierarchy);
            var risky = Enumerable.Range(0, d.Data.BlockCount)
                .Where(b => d.Model.IsValid(b) && d.Model.Residents(b) >= 1f && d.Model.Exposure(b, false) > 0f).ToArray();

            Button(DistrictUI.ClassButtonPrefix + RiskClassing.Fixed).onClick.Invoke();
            yield return null;
            int b0 = risky.OrderByDescending(b => d.Model.Exposure(b, false)).First();
            Check("v1.5 classes: 5 fixed steps colour by class (the riskiest block is Extreme) and the key lists the 5 words",
                  d.Classing == RiskClassing.Fixed && d.RiskClass(d.Model.Exposure(b0)) == 4 &&
                  d.BlockRiskColor(b0) == d.ClassColor(4) && Find(DistrictUI.ClassKeys).activeInHierarchy &&
                  Find(DistrictUI.ClassKeys).transform.childCount == 5 && !Find(HudStyle.LegendScale).activeSelf &&
                  d.RiskClassLegend().First().label.StartsWith("Low: under 10"),
                  $"{d.Classing}, class {d.RiskClass(d.Model.Exposure(b0))}");

            Button(DistrictUI.ClassButtonPrefix + RiskClassing.EqualCount).onClick.Invoke();
            yield return null;
            var counts = new int[5];
            foreach (var b in risky) counts[d.RiskClass(d.Model.Exposure(b, false))]++;
            Check("v1.5 classes: equal count puts about a fifth of the risky blocks in each class",
                  counts.All(c => Mathf.Abs(c - risky.Length / 5f) <= 3f), string.Join("/", counts));

            Button(DistrictUI.ClassButtonPrefix + RiskClassing.Smooth).onClick.Invoke();
            yield return null;
            Check("v1.5 classes: Smooth brings the ramp and the scale back",
                  d.Classing == RiskClassing.Smooth && d.BlockRiskColor(b0) == d.RiskColor(d.Model.Exposure(b0)) &&
                  Find(HudStyle.LegendScale).activeSelf && !Find(DistrictUI.ClassKeys).activeSelf);
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
        }
    }
}
