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
    }
}
