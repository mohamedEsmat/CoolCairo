using System.Collections;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for the Night option of the Surface heat view. Ends on the typical day.
    public partial class SelfTest
    {
        IEnumerator NightView(DistrictView d)
        {
            var data = d.Data;
            var m = d.Model;
            m.ResetAll();
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
            var valid = Enumerable.Range(0, data.BlockCount).Where(m.IsValid).ToArray();
            Check("night: 8 nights with a value for every measured block, near 28 °C",
                  data.HasNight && data.nightHeat.nights == 8 && valid.All(i => data.blocks.nightC[i] > 24f && data.blocks.nightC[i] < 33f),
                  data.HasNight ? $"{data.nightHeat.nights} nights, typical {data.nightHeat.typicalC}" : "no data");
            Check("night: the map opens on the morning, with the TIME row", !d.Night && Find(DistrictUI.TimeRow).activeInHierarchy);

            int b = valid.OrderByDescending(m.DarkGroundArea).First();
            float day = d.ShownLst(b), exposure = m.TotalExposure(false), min = d.HeatMin, max = d.HeatMax;
            Color before = d.GroundShown(b);
            var dots = FindFirstObjectByType<ResidentLayer>().ResidentsByBin();
            Button(DistrictUI.TimeNightButton).onClick.Invoke();
            yield return Settle(d);
            string note = Text(DistrictUI.LayerNote), title = Text(HudStyle.LegendTitle);
            Check("night: Night shows the night temperatures, and the key and note say so",
                  d.Night && Mathf.Approximately(d.ShownLst(b), data.blocks.nightC[b]) && d.HeatMax - d.HeatMin < 3f && d.HeatMax < 33f &&
                  title.Contains("Night") && note.Contains("ECOSTRESS") && note.Contains("not single blocks"), $"{title} | {note}");
            Check("night: DAYS and SUMMERS are hidden, since they are about the day",
                  !Find(DistrictUI.DaysRow).activeInHierarchy && !Find(DistrictUI.ClimateRow).activeInHierarchy);
            m.Apply(Intervention.CoolRoof, b, 1f);
            m.ClimateShiftC = data.climate2050.deltaC;
            yield return null;
            Check("night: a plan and the 2045 shift leave the night map as measured",
                  Mathf.Approximately(d.ShownLst(b), data.blocks.nightC[b]), $"{d.ShownLst(b)}");
            m.ClimateShiftC = 0f;
            m.ResetAll();
            yield return null;
            Check("night: heat exposure and the resident colours stay on the day map",
                  Mathf.Abs(m.TotalExposure(false) - exposure) < 0.5f &&
                  dots.SequenceEqual(FindFirstObjectByType<ResidentLayer>().ResidentsByBin()), $"{m.TotalExposure(false):N0} vs {exposure:N0}");
            d.SetScene(0);
            bool sceneLeaves = !d.Night && d.Scene == 0;
            d.SetNight(true);
            bool nightLeaves = d.Night && d.Scene == -1;
            Button(DistrictUI.TimeDayButton).onClick.Invoke();
            yield return Settle(d);
            Check("night: Morning brings the day map back, and a single scene and the night never mix",
                  sceneLeaves && nightLeaves && !d.Night && Mathf.Approximately(d.ShownLst(b), day) && d.HeatMin == min && d.HeatMax == max &&
                  Near(before, d.GroundShown(b)) && Find(DistrictUI.DaysRow).activeInHierarchy, $"{d.ShownLst(b)} vs {day}");
        }
    }
}
