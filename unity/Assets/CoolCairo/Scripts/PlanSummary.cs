using System;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace CoolCairo
{
    // Published unit capital costs per measure (Resources/unit_costs.json, with sources).
    // Low / central / high in US dollars of the given year; trees per tree, the rest per m².
    [Serializable]
    public class UnitCosts
    {
        [Serializable]
        public class Item
        {
            public string measure;   // Intervention name: CoolRoof, Trees, CoolPavement, PocketPark
            public string unit;      // "m2" or "tree"
            public float low, central, high;
            public int year;         // price year of the source (not inflation-adjusted)
            public string source, url, note;
        }

        public string currency = "USD";
        public string note;
        public float treeCanopyM2;        // canopy per street tree, to count trees from planted area
        public string treeCanopySource;
        public Item[] items;

        static UnitCosts s_loaded;

        public static UnitCosts Load()
        {
            if (s_loaded != null) return s_loaded;
            var text = Resources.Load<TextAsset>("unit_costs");
            s_loaded = text != null ? JsonUtility.FromJson<UnitCosts>(text.text) : new UnitCosts { items = new Item[0] };
            return s_loaded;
        }

        public Item For(Intervention kind) => items?.FirstOrDefault(i => i.measure == kind.ToString());
        // Cooling paint has its own price.
        public const string CoolingPaintItem = "CoolingPaint";
        public Item For(Intervention kind, RoofCoating coating) =>
            (kind == Intervention.CoolRoof && coating == RoofCoating.CoolingPaint
                ? items?.FirstOrDefault(i => i.measure == CoolingPaintItem) : null) ?? For(kind);
        // "USD, 2004–2019 prices": each measure keeps its source's price year.
        public string PriceLabel => items == null || items.Length == 0 ? currency
            : $"{currency}, {items.Min(i => i.year)}–{items.Max(i => i.year)} prices";
        // The same for the screen; PriceLabel stays English for the CSV.
        public string PriceText => items == null || items.Length == 0 ? currency
            : L.F($"{currency}, {items.Min(i => i.year)}–{items.Max(i => i.year)} prices");

        public bool Complete => Enum.GetValues(typeof(Intervention)).Cast<Intervention>()
            .All(k => k == Intervention.StreetWatering || For(k) != null);   // watering: a running cost, not priced
    }

    // Air-conditioning electricity saved by lighter roofs (Resources/power_use.json, with sources).
    [Serializable]
    public class PowerUse
    {
        [Serializable]
        public class City { public string city; public float kwhPerAlbedo; public string from; }

        public string note, source;
        public float cop, poorRoofFactor;
        public City[] cities;

        static PowerUse s_loaded;

        public static PowerUse Load()
        {
            if (s_loaded != null) return s_loaded;
            var text = Resources.Load<TextAsset>("power_use");
            s_loaded = text != null ? JsonUtility.FromJson<PowerUse>(text.text) : new PowerUse { cities = new City[0] };
            return s_loaded;
        }

        public City For(string city) => cities?.FirstOrDefault(c => c.city == city);
    }

    // Summer irrigation water for the planted measures (Resources/water_use.json, with sources):
    // reference evapotranspiration (ET0, mm/day = litres per m² per day) × a plant factor × the planted area.
    // Low end: what the plants use; high end: a landscape allowance that includes irrigation losses.
    [Serializable]
    public class WaterUse
    {
        [Serializable]
        public class City { public string city; public float et0MmDay, monthlyMin, monthlyMax; }

        [Serializable]
        public class Item { public string measure; public float low, high, mmDay; public string source, note; }   // mmDay: a floor, litres per m² per day

        public string note, et0Source;
        public City[] cities;
        public Item[] items;

        static WaterUse s_loaded;

        public static WaterUse Load()
        {
            if (s_loaded != null) return s_loaded;
            var text = Resources.Load<TextAsset>("water_use");
            s_loaded = text != null ? JsonUtility.FromJson<WaterUse>(text.text) : new WaterUse { cities = new City[0], items = new Item[0] };
            return s_loaded;
        }

        public City For(string city) => cities?.FirstOrDefault(c => c.city == city);
        public Item For(Intervention kind) => items?.FirstOrDefault(i => i.measure == kind.ToString());
    }

    // Everything one plan does, in numbers: the plan panel's compare page and the exports read it.
    public class PlanSummary
    {
        public static readonly string[] MeasureNames = { "Cool roofs", "Street trees", "Cool pavements", "Pocket parks", "Shade canopies", "Street watering" };
        public static readonly int Count = MeasureNames.Length;

        public string Name;
        public MaterialSource Source;
        public RoofCoating Coating;
        public bool HasPlan;
        public float ExposureBefore, ExposureAfter, Pct, WeakPct, StrongPct;
        public float AboveBefore, AboveAfter;      // residents in above-typical heat
        public float MeanBefore, MeanAfter;        // district mean surface temperature
        public int TreatedBlocks;
        public float ResidentsInCooled;
        public float[] AreaM2 = new float[Count];      // roofs coated, tree canopy, pavement coated, park greened, ground shaded, street watered
        public float Trees;                        // tree canopy / canopy per tree
        public float[] CostLow = new float[Count], CostCentral = new float[Count], CostHigh = new float[Count];
        public bool HasCosts;
        public float[] WaterLow = new float[Count], WaterHigh = new float[Count];   // m³ per summer day; roofs and pavements 0
        public bool HasWater;                                               // the city's summer ET0 is known
        public float Et0;                                                   // mm/day, June–August 2023–25
        public bool HasPower;                                               // the energy study covers the city
        public float PowerLow, PowerHigh;                                   // kWh/year saved if every top floor is cooled
        public float RoofDelta;                                             // painted roofs themselves, full sun (cooling paint)

        public float TotalWaterLow => WaterLow.Sum();
        public float TotalWaterHigh => WaterHigh.Sum();

        public float TotalLow => CostLow.Sum();
        public float TotalCentral => CostCentral.Sum();
        public float TotalHigh => CostHigh.Sum();
        public float Removed => ExposureBefore - ExposureAfter;   // person·°C
        public float AboveRemoved => AboveBefore - AboveAfter;
        // Central cost per person·°C removed and per resident taken out of above-typical heat.
        public float CostPerExposure => Removed > 0.5f ? TotalCentral / Removed : 0f;
        public float CostPerResident => AboveRemoved >= 1f ? TotalCentral / AboveRemoved : 0f;

        public string Measures => HasPlan
            ? string.Join(" + ", Enumerable.Range(0, AreaM2.Length).Where(k => AreaM2[k] > 0.5f).Select(k => L.T(MeasureNames[k].ToLowerInvariant())))
            : L.T("no plan");
        // English for the CSV.
        string MeasuresCsv => HasPlan
            ? string.Join(" + ", Enumerable.Range(0, AreaM2.Length).Where(k => AreaM2[k] > 0.5f).Select(k => MeasureNames[k].ToLowerInvariant()))
            : "no plan";

        public static PlanSummary Of(InterventionModel m, string name)
        {
            var s = new PlanSummary
            {
                Name = name, Source = m.Source, Coating = m.Coating, HasPlan = m.HasPlan,
                ExposureBefore = m.TotalExposure(false), ExposureAfter = m.TotalExposure(),
                AboveBefore = m.ResidentsAboveTypical(false), AboveAfter = m.ResidentsAboveTypical(),
                MeanBefore = m.MeanLst(false), MeanAfter = m.MeanLst(),
                TreatedBlocks = m.TreatedBlocks(), ResidentsInCooled = m.ResidentsInCooledBlocks(),
                AreaM2 = m.TreatedAreaM2(), RoofDelta = m.PaintedRoofDelta(),
            };
            var power = PowerUse.Load();
            var powerCity = power.For(m.CityName);
            s.HasPower = powerCity != null && power.cop > 0f;
            if (s.HasPower)
            {
                s.PowerLow = m.CoatedRoofs().gain * powerCity.kwhPerAlbedo / power.cop;
                s.PowerHigh = s.PowerLow * power.poorRoofFactor;
            }
            s.Pct = Percent(s.ExposureBefore, s.ExposureAfter);
            s.WeakPct = s.StrongPct = s.Pct;
            if (s.HasPlan && m.HasRanges)
            {
                var (weak, strong) = m.ExposureRange();
                s.WeakPct = Percent(s.ExposureBefore, weak);
                s.StrongPct = Percent(s.ExposureBefore, strong);
            }

            var costs = UnitCosts.Load();
            s.HasCosts = costs.Complete;
            s.Trees = costs.treeCanopyM2 > 0f ? s.AreaM2[(int)Intervention.Trees] / costs.treeCanopyM2 : 0f;
            for (int k = 0; k < Count; k++)
            {
                var item = costs.For((Intervention)k, s.Coating);
                if (item == null) continue;
                float qty = item.unit == "tree" ? s.Trees : s.AreaM2[k];
                s.CostLow[k] = qty * item.low;
                s.CostCentral[k] = qty * item.central;
                s.CostHigh[k] = qty * item.high;
            }
            var water = WaterUse.Load();
            var city = water.For(m.CityName);
            s.HasWater = city != null && city.et0MmDay > 0f;
            if (s.HasWater)
            {
                s.Et0 = city.et0MmDay;
                for (int k = 0; k < Count; k++)
                {
                    var item = water.For((Intervention)k);
                    if (item == null) continue;   // cool roofs and pavements: no water
                    // mm/day over m² = litres/day; /1000 = m³/day.
                    s.WaterLow[k] = s.AreaM2[k] * Mathf.Max(item.mmDay, city.et0MmDay * item.low) / 1000f;
                    s.WaterHigh[k] = s.AreaM2[k] * Mathf.Max(item.mmDay, city.et0MmDay * item.high) / 1000f;
                }
            }
            return s;
        }

        // The district as measured, with no measures: the locked baseline every plan is read against.
        // It does not depend on the materials source or a saved plan (surface temperature is measured).
        public static PlanSummary Today(InterventionModel m)
        {
            float e = m.TotalExposure(false), above = m.ResidentsAboveTypical(false), mean = m.MeanLst(false);
            return new PlanSummary
            {
                Name = "Today", Source = m.Source, Coating = m.Coating, HasPlan = false, HasCosts = true,
                ExposureBefore = e, ExposureAfter = e, AboveBefore = above, AboveAfter = above, MeanBefore = mean, MeanAfter = mean,
            };
        }

        static float Percent(float before, float after) => before > 0f ? 100f * (before - after) / before : 0f;

        public string SourceLabel => (Source == MaterialSource.Enmap ? "EnMAP" : "Sentinel-2") +
                                     (Coating == RoofCoating.CoolingPaint ? L.T(" · cooling paint (scenario)")
                                      : Coating == RoofCoating.HighPerformance ? L.T(" · high-perf. roof 0.90") : L.T(" · white roof 0.70")) +
                                     (Shades && Waters ? L.T(" · shade and watering (scenario)")
                                      : Shades ? L.T(" · shade (scenario)") : Waters ? L.T(" · watering (scenario)") : "");
        // English for the CSV.
        string SourceLabelCsv => (Source == MaterialSource.Enmap ? "EnMAP" : "Sentinel-2") +
                                 (Coating == RoofCoating.CoolingPaint ? " · cooling paint (scenario)"
                                  : Coating == RoofCoating.HighPerformance ? " · high-perf. roof 0.90" : " · white roof 0.70") +
                                 (Shades || Waters ? $" · {(Shades ? "shade" : "")}{(Shades && Waters ? " and " : "")}{(Waters ? "watering" : "")} (scenario)" : "");

        public bool Shades => AreaM2[(int)Intervention.ShadeCanopy] > 0.5f;
        public bool Waters => AreaM2[(int)Intervention.StreetWatering] > 0.5f;

        // "5.1–17 GWh/yr", "none" without coated roofs, "–" without a plan or where the study has no city.
        public string PowerText => !HasPlan || !HasPower ? "–" : PowerHigh < 1f ? L.T("none")
            : PowerHigh >= 1e6f ? L.F($"{Sig2(PowerLow) / 1e6f:0.#}–{Sig2(PowerHigh) / 1e6f:0.#} GWh/yr")
            : L.F($"{Sig2(PowerLow) / 1e3f:0.#}–{Sig2(PowerHigh) / 1e3f:0.#} MWh/yr");

        public string PaintText => !HasPlan || AreaM2[0] < 0.5f ? "–"
            : Coating == RoofCoating.CoolingPaint ? L.T("cooling") : Coating == RoofCoating.HighPerformance ? L.T("white 0.90") : L.T("white");
        // English for the CSV.
        string PaintCsv => !HasPlan || AreaM2[0] < 0.5f ? "–"
            : Coating == RoofCoating.CoolingPaint ? "cooling" : Coating == RoofCoating.HighPerformance ? "white 0.90" : "white";

        public string PctText => !HasPlan ? "0%"
            : Mathf.RoundToInt(WeakPct) == Mathf.RoundToInt(StrongPct) ? $"−{Pct:0}%"
            : L.F($"−{Pct:0}% (−{WeakPct:0} to −{StrongPct:0})");

        // "−72 to −83%", or one figure when the evidence gives no range.
        public string RangeText => !HasPlan ? "–"
            : Mathf.RoundToInt(WeakPct) == Mathf.RoundToInt(StrongPct) ? $"−{Pct:0}%" : L.F($"−{WeakPct:0} to −{StrongPct:0}%");

        public static string Money(float usd)
        {
            if (usd >= 1e6f) return L.F($"${usd / 1e6f:0.0} M");
            if (usd >= 1e3f) return L.F($"${usd / 1e3f:0} k");
            return L.F($"${usd:0}");
        }

        public string CostText => !HasCosts ? L.T("unit costs missing") : !HasPlan ? "–" : MoneyRange(TotalLow, TotalHigh);

        // "420–590 m³/day", "none" for a plan with no planting, "–" without a plan or without the city's ET0.
        // Two significant figures: the plant factors are not more precise than that.
        public string WaterText => WaterRange(L.T("m³/day"));
        public string WaterCell => WaterRange(L.T("m³/d"));   // the compare table's narrow cell

        string WaterRange(string unit) => !HasPlan || !HasWater ? "–"
            : TotalWaterHigh < 0.5f ? L.T("none")
            : TotalWaterHigh < 10f ? $"{TotalWaterLow:0.0}–{TotalWaterHigh:0.0} {unit}"
            : $"{Sig2(TotalWaterLow):N0}–{Sig2(TotalWaterHigh):N0} {unit}";

        static float Sig2(float v)
        {
            if (v <= 0f) return 0f;
            float step = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(v)) - 1f);
            return Mathf.Round(v / step) * step;
        }

        // "$13.8–47.8 M", "$260–1,200 k": one unit for both ends, short enough for a table cell.
        public static string MoneyRange(float low, float high)
        {
            if (high >= 1e6f) return L.F($"${low / 1e6f:0.0}–{high / 1e6f:0.0} M");
            if (high >= 1e3f) return L.F($"${low / 1e3f:N0}–{high / 1e3f:N0} k");
            return L.F($"${low:0}–{high:0}");
        }

        // ---------- CSV ----------

        static string F(float v, string fmt = "0.###") => v.ToString(fmt, CultureInfo.InvariantCulture);
        static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        // One row per metric, one column per plan (and the units).
        public static string SummaryCsv(DistrictData d, params PlanSummary[] plans)
        {
            var sb = new StringBuilder();
            sb.AppendLine("metric,unit," + string.Join(",", plans.Select(p => Q(p.Name))));
            void Row(string metric, string unit, Func<PlanSummary, string> value) =>
                sb.AppendLine($"{Q(metric)},{Q(unit)}," + string.Join(",", plans.Select(p => Q(value(p)))));
            Row("district", "", _ => $"{d.name}, {d.CityName}");
            Row("measures", "", p => p.MeasuresCsv);
            Row("materials and roof coating", "", p => p.SourceLabelCsv);
            Row("heat exposure today", "person·°C", p => F(p.ExposureBefore, "0"));
            Row("heat exposure with plan", "person·°C", p => F(p.ExposureAfter, "0"));
            Row("heat exposure removed", "%", p => F(p.Pct, "0.0"));
            Row("removed, weak evidence end", "%", p => F(p.WeakPct, "0.0"));
            Row("removed, strong evidence end", "%", p => F(p.StrongPct, "0.0"));
            Row("residents in above-typical heat today", "residents", p => F(p.AboveBefore, "0"));
            Row("residents in above-typical heat with plan", "residents", p => F(p.AboveAfter, "0"));
            Row("district mean surface temperature today", "°C", p => F(p.MeanBefore, "0.00"));
            Row("district mean surface temperature with plan", "°C", p => F(p.MeanAfter, "0.00"));
            Row("blocks treated", "blocks", p => p.TreatedBlocks.ToString(CultureInfo.InvariantCulture));
            Row("roofs coated", "m²", p => F(p.AreaM2[0], "0"));
            Row("tree canopy planted", "m²", p => F(p.AreaM2[1], "0"));
            Row("street trees", "trees", p => F(p.Trees, "0"));
            Row("pavement coated", "m²", p => F(p.AreaM2[2], "0"));
            Row("pocket parks greened", "m²", p => F(p.AreaM2[3], "0"));
            Row("ground shaded by canopies (scenario)", "m²", p => F(p.AreaM2[4], "0"));
            Row("street watered, not priced (scenario)", "m²", p => F(p.AreaM2[5], "0"));
            var c = UnitCosts.Load();
            Row($"capital cost, low ({c.PriceLabel})", c.currency, p => F(p.TotalLow, "0"));
            Row($"capital cost, central ({c.PriceLabel})", c.currency, p => F(p.TotalCentral, "0"));
            Row($"capital cost, high ({c.PriceLabel})", c.currency, p => F(p.TotalHigh, "0"));
            Row("central cost per person·°C removed", c.currency, p => F(p.CostPerExposure, "0"));
            Row("central cost per resident out of above-typical heat", c.currency, p => F(p.CostPerResident, "0"));
            Row("roof paint", "", p => p.PaintCsv);
            Row("painted roofs themselves, full sun", "°C", p => p.RoofDelta < 0f ? F(p.RoofDelta, "0.0") : "");
            Row("air-conditioning electricity saved, low", "kWh/yr", p => p.HasPower ? F(p.PowerLow, "0") : "");
            Row("air-conditioning electricity saved, high", "kWh/yr", p => p.HasPower ? F(p.PowerHigh, "0") : "");
            var w = WaterUse.Load();
            Row("summer irrigation water, low", "m³/day", p => p.HasWater ? F(p.TotalWaterLow, "0.0") : "");
            Row("summer irrigation water, high", "m³/day", p => p.HasWater ? F(p.TotalWaterHigh, "0.0") : "");
            Row("summer reference evapotranspiration (ET0)", "mm/day", p => p.HasWater ? F(p.Et0, "0.00") : "");
            sb.AppendLine();
            sb.AppendLine("# unit costs (published; capital only, no maintenance or water; each at its source's price year, not inflation-adjusted)");
            sb.AppendLine("measure,unit,low,central,high,price_year,source,url,note");
            foreach (var i in c.items ?? new UnitCosts.Item[0])
                sb.AppendLine($"{Q(i.measure)},{Q(i.unit)},{F(i.low)},{F(i.central)},{F(i.high)},{i.year},{Q(i.source)},{Q(i.url)},{Q(i.note)}");
            if (c.treeCanopyM2 > 0f) sb.AppendLine($"\"tree canopy per tree\",\"m²\",,{F(c.treeCanopyM2)},,,{Q(c.treeCanopySource)},,");
            var pw = PowerUse.Load();
            sb.AppendLine($"# electricity: {pw.note} Source: {pw.source}. COP {F(pw.cop)}.");
            sb.AppendLine($"# water: {w.note} ET0: {w.et0Source}.");
            sb.AppendLine("measure,plant_factor_low,plant_factor_high,source,note");
            foreach (var i in w.items ?? new WaterUse.Item[0])
                sb.AppendLine($"{Q(i.measure)},{F(i.low)},{F(i.high)},{Q(i.source)},{Q(i.note)}");
            sb.AppendLine("# surface temperature = Landsat land surface temperature, not air temperature. Heat exposure = residents × °C above the typical block.");
            return sb.ToString();
        }

        // One row per block for the current plan.
        public static string BlocksCsv(InterventionModel m, DistrictData d)
        {
            var sb = new StringBuilder();
            sb.AppendLine("block,row,col,valid,residents,lst_today_c,lst_plan_c,lst_plan_weak_c,lst_plan_strong_c," +
                          "exposure_today,exposure_plan,share_cool_roof,share_trees,share_cool_pavement,share_pocket_park,share_shade_canopy,share_street_watering," +
                          "roof_coated_m2,tree_canopy_m2,pavement_coated_m2,park_greened_m2,shade_canopy_m2,street_watered_m2");
            for (int b = 0; b < d.BlockCount; b++)
            {
                bool valid = m.IsValid(b);
                float t0 = m.BaselineLst(b), t1 = m.Lst(b);
                var (dw, ds) = valid && m.HasRanges ? m.DeltaRange(b) : (t1 - t0, t1 - t0);
                sb.Append(b).Append(',').Append(b / d.cols).Append(',').Append(b % d.cols).Append(',').Append(valid ? 1 : 0).Append(',')
                  .Append(F(m.Residents(b), "0.#")).Append(',').Append(F(t0, "0.00")).Append(',').Append(F(t1, "0.00")).Append(',')
                  .Append(F(t0 + dw, "0.00")).Append(',').Append(F(t0 + ds, "0.00")).Append(',')
                  .Append(F(m.Exposure(b, false), "0.##")).Append(',').Append(F(m.Exposure(b), "0.##"));
                foreach (Intervention k in Enum.GetValues(typeof(Intervention))) sb.Append(',').Append(F(m.Share(k, b), "0.###"));
                foreach (Intervention k in Enum.GetValues(typeof(Intervention))) sb.Append(',').Append(F(m.TreatedAreaM2(k, b), "0.#"));
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }
}
