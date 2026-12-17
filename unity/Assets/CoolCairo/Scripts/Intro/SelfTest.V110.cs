using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for app v1.10: the area-of-applicability line, effects borrowed from Cairo
    // where too few blocks could be converted, the -10 C cap, and the published cool-roof span.
    public partial class SelfTest
    {
        IEnumerator V110(DistrictView d)
        {
            var e = d.Data.enmap;
            Check("v1.10 applicability: Cairo's targeted plan is checked against the model's data",
                  e.HasAoa && e.aoaThreshold > 0f && e.aoaPlanTreated > 0 && e.aoaPlanOutside <= e.aoaPlanTreated &&
                  e.aoaOutsideToday <= e.aoaBlocks,
                  $"threshold {e.aoaThreshold}, {e.aoaPlanOutside}/{e.aoaPlanTreated} treated outside, {e.aoaOutsideToday}/{e.aoaBlocks} today");
            yield return null;
            var notes = Text(HudStyle.ModelText);
            Check("v1.10 notes: the model notes give the plan's applicability and the published cool-roof span",
                  notes.Contains(e.aoaPlanOutside == 0 ? "Plan within the model's data" : "Plan partly outside the model's data") &&
                  notes.Contains("published studies span"), notes.Length > 200 ? notes.Substring(notes.Length - 200) : notes);
            Check("v1.10 cap: Cairo's own tree and park effects are within the cap and measured here",
                  e.treesSource == "city" && e.pocketParkSource == "city" && e.treesCapped == 0 && e.pocketParkCapped == 0 &&
                  e.treesDeltaCStrong >= e.effectCapC && e.pocketParkDeltaCStrong >= e.effectCapC && e.effectCapC < 0f,
                  $"trees {e.treesDeltaC:0.00} ({e.treesDeltaCStrong:0.00}), parks {e.pocketParkDeltaC:0.00}, cap {e.effectCapC}");
            var bad = new List<string>();
            foreach (var city in CityCatalog.All.Where(c => c.Live && c.Key != "cairo" && c.Dir == null))
            {
                var text = Resources.Load<TextAsset>("Districts/" + city.Key);
                if (text == null) continue;
                var cd = DistrictData.FromJson(text.text);
                if (!cd.HasEnmap) continue;
                var ce = cd.enmap;
                bool thin = ce.treesEligibleBlocks < ce.minEligibleBlocks;
                bool ok = ce.effectCapC < 0f && ce.treesDeltaCStrong >= ce.effectCapC && ce.pocketParkDeltaCStrong >= ce.effectCapC &&
                          ce.TreesFromCairo == thin && (ce.pocketParkEligibleBlocks < ce.minEligibleBlocks) == ce.ParksFromCairo &&
                          (!thin || Mathf.Abs(ce.treesDeltaC - e.treesDeltaC) < 0.01f) && ce.HasAoa;
                if (!ok) bad.Add($"{city.Name}: trees {ce.treesDeltaC:0.00} from {ce.treesSource} ({ce.treesEligibleBlocks} blocks), " +
                                 $"parks {ce.pocketParkDeltaC:0.00} from {ce.pocketParkSource} ({ce.pocketParkEligibleBlocks}), aoa {ce.aoaBlocks}");
            }
            Check("v1.10 cities: thin tree and park effects use Cairo's, none beyond the cap, each plan checked for applicability",
                  bad.Count == 0, string.Join("; ", bad));

            // The lean plan: the targeted plan on only the blocks with heat exposure today removes the
            // same exposure (a block's cooling stays in the block) on fewer blocks, for less money.
            var m = d.Model;
            m.ResetAll();
            m.ApplyTargetedPlan();
            var full = PlanSummary.Of(m, "targeted");
            m.ResetAll();
            Button(PlanDashboard.LeanName).onClick.Invoke();
            var lean = PlanSummary.Of(m, "lean");
            m.ResetAll();
            yield return null;
            Check("v1.10 lean plan: the targeted plan's cut on only the blocks hotter than typical, for less",
                  lean.TreatedBlocks > 0 && lean.TreatedBlocks < full.TreatedBlocks && Mathf.Abs(full.Pct - lean.Pct) < 0.05f &&
                  (!full.HasCosts || lean.TotalCentral < full.TotalCentral) &&
                  Find(PlanDashboard.LeanName).GetComponentInChildren<TextMeshProUGUI>().text.Contains($"{lean.TreatedBlocks} of {full.TreatedBlocks}"),
                  $"targeted {full.Pct:0.00}% on {full.TreatedBlocks} blocks, ${full.TotalCentral / 1e6f:0.0} M; " +
                  $"lean {lean.Pct:0.00}% on {lean.TreatedBlocks} blocks, ${lean.TotalCentral / 1e6f:0.0} M");

            // Water: trees use ET0 × 0.5–0.7 per m² of canopy; roofs and pavements none; the no-water plan none.
            var w = WaterUse.Load();
            var cairo = w.For("Cairo");
            var tree = w.For(Intervention.Trees);
            float canopy = full.AreaM2[(int)Intervention.Trees];
            m.ResetAll();
            foreach (var b in m.TargetedPlanBlocks())
            {
                m.Apply(Intervention.CoolRoof, b, 1f);
                m.Apply(Intervention.CoolPavement, b, 1f);
            }
            var dry = PlanSummary.Of(m, "no water");
            m.ResetAll();
            m.ApplyTargetedPlan();
            yield return null;
            string resultsText = string.Join(" ", Find(PlanDashboard.PanelName).GetComponentsInChildren<TextMeshProUGUI>(true).Select(t => t.text));
            m.ResetAll();
            Check("water use: trees and parks need summer irrigation (ET0 × plant factor × area), roofs and pavements none",
                  cairo != null && cairo.et0MmDay > 7f && cairo.et0MmDay < 9.5f && tree != null && full.HasWater &&
                  Mathf.Abs(full.WaterLow[(int)Intervention.Trees] - canopy * cairo.et0MmDay * tree.low / 1000f) < 0.01f &&
                  full.WaterLow[(int)Intervention.CoolRoof] == 0f && full.WaterHigh[(int)Intervention.CoolPavement] == 0f &&
                  full.TotalWaterHigh > full.TotalWaterLow && lean.TotalWaterHigh < full.TotalWaterHigh &&
                  dry.HasPlan && dry.WaterText == "none" && resultsText.Contains("Summer water"),
                  $"ET0 {cairo?.et0MmDay:0.00} mm/day; targeted {full.WaterText} ({canopy:N0} m² canopy, " +
                  $"{full.AreaM2[(int)Intervention.PocketPark]:N0} m² parks); lean {lean.WaterText}; roofs + pavements {dry.WaterText}");
        }
    }
}
