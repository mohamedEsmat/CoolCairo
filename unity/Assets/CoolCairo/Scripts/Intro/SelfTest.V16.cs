using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Self-test checks for the app v1.6 UX changes (branch v1.6-ux). Each leaves the app as it
    // found it.
    public partial class SelfTest
    {
        IEnumerator V16(DistrictView d, DistrictUI ui)
        {
            yield return InfoCardClean();
            yield return PageButtonsFade(d);
            yield return ToolsMovesWithFold();
            yield return FilterChip(d);
        }

        // The (i) card holds only its title and text: no stray copy of the block card's box plot.
        IEnumerator InfoCardClean()
        {
            var card = Find(LayerInfo.CardName).transform;
            Check("v1.6 (i) card: only a title and a text, no orange square", card.childCount == 2,
                  string.Join(", ", card.Cast<Transform>().Select(t => t.name)));
            yield return null;
        }

        // Analysis maps: Previous / Next fade out where there is no page to go to.
        IEnumerator PageButtonsFade(DistrictView d)
        {
            var mode = d.Mode;
            d.SetMode(ViewMode.Heat);
            yield return null;
            Button("FiguresButton").onClick.Invoke();
            yield return null;
            float Alpha(string n) => Find(n).GetComponent<CanvasGroup>().alpha;
            bool first = Alpha("FigurePrev") < 0.5f && Alpha("FigureNext") > 0.99f;
            Button("FigureNext").onClick.Invoke();
            Button("FigureNext").onClick.Invoke();
            bool last = Alpha("FigurePrev") > 0.99f && Alpha("FigureNext") < 0.5f;
            Check("v1.6 maps: Previous is faded on the first map, Next on the last", first && last,
                  $"first {first}, last {last}");
            Button("FigureClose").onClick.Invoke();
            d.SetMode(mode);
            yield return null;
        }

        // Folding the result cards moves TOOLS up with ASK and PLAN RESULTS.
        IEnumerator ToolsMovesWithFold()
        {
            var folds = FindFirstObjectByType<PanelFolds>();
            var tools = (RectTransform)Find(PlanTools.ToggleName).transform;
            var ask = (RectTransform)Find(AssistantPanel.ToggleName).transform;
            float t0 = tools.anchoredPosition.y, a0 = ask.anchoredPosition.y;
            folds.Toggle(PanelFolds.ResultsFold);
            float t1 = tools.anchoredPosition.y, a1 = ask.anchoredPosition.y;
            folds.Toggle(PanelFolds.ResultsFold);
            Check("v1.6 fold: TOOLS moves with ASK when the result cards fold, and back",
                  t1 > t0 + 60 && Mathf.Approximately(t1 - t0, a1 - a0) && Mathf.Approximately(tools.anchoredPosition.y, t0),
                  $"tools {t0:0} → {t1:0}, ask {a0:0} → {a1:0}");
            yield return null;
        }

        // A filter shows a chip on the map; the chip and "Remove filter" both clear it.
        IEnumerator FilterChip(DistrictView d)
        {
            var tools = FindFirstObjectByType<PlanTools>();
            var chip = Find(PlanTools.FilterChip);
            var reset = Button(PlanTools.FilterReset);
            bool offAtStart = !chip.activeSelf && !reset.interactable;
            tools.SetFilter(PlanTools.FilterBy.Temperature, tools.FilterChart.Max - 1f, tools.FilterChart.Max);
            yield return Settle(d);
            bool on = chip.activeSelf && reset.interactable && tools.FilterOn;
            chip.GetComponent<Button>().onClick.Invoke();
            yield return Settle(d);
            bool cleared = !chip.activeSelf && !tools.FilterOn && !d.Filtered;
            Check("v1.6 filter: the chip shows while a filter is on and clears it; Remove filter is faded with no filter",
                  offAtStart && on && cleared, $"start {offAtStart}, on {on}, cleared {cleared}");
            Check("v1.6 filter: the button says Remove filter",
                  reset.GetComponentInChildren<TMPro.TextMeshProUGUI>().text.ToLower().Contains("remove filter"));
        }
    }
}
