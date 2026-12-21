using System;
using System.Collections.Generic;
using System.Linq;

namespace CoolCairo
{
    // ShadeCanopy and StreetWatering are scenarios from published field tests elsewhere
    // (docs/shade_and_watering_sources.md); no published figure or standard plan uses them.
    public enum Intervention { CoolRoof, Trees, CoolPavement, PocketPark, ShadeCanopy, StreetWatering }

    // How the plan builder chooses blocks: most heat exposure, hottest surface or most residents
    // today (ties broken by surface temperature, as the report's targeted plan).
    // CoolingPotential: heat exposure the chosen measures can actually remove in the block, so a
    // plan skips hot blocks that have nothing to treat (no roofs, asphalt or sand mapped).
    // Weighted (app v1.5, "where to act first"): heat above typical, residents, the vulnerable
    // share and the room to act, each raised to its weight and multiplied. The default weights
    // (1, 1, 0, 0) give exactly the heat-exposure ranking.
    public enum RankBy { HeatRisk, Temperature, Residents, CoolingPotential, Weighted }

    // Where the block materials and the cooling effects come from:
    //   Sentinel2  the proof of concept: Sentinel-2 rules split by OSM footprints (dark / pale
    //              roofs, dark ground, sand), published roof and pavement albedos.
    //   Enmap      the hyperspectral upgrade: EnMAP fractions from the confirmed spectral library,
    //              the heat model fitted on them, and albedos measured from the library spectra.
    //              Footprints still say where roofs are; EnMAP says what they are made of.
    public enum MaterialSource { Sentinel2, Enmap }

    // Which white coating the cool-roof tool applies:
    //   Standard         albedo 0.70, the cool-roof value every published figure uses.
    //   HighPerformance  albedo 0.90, a sensitivity test for radiative-cooling paints. Only the
    //                    extra sunlight reflected is modelled (same dTs per unit albedo), not their
    //                    extra infrared emission; dust lowers any coating's albedo in Cairo, so it
    //                    is an "if it keeps 0.90" scenario, not a measured result.
    //   CoolingPaint     radiative-cooling paint as tested in the field (docs/cooling_paint_sources.md):
    //                    0.95 new, 0.80 once dusty, with the block cooling that satellites have
    //                    measured. A scenario; the published figures use Standard.
    public enum RoofCoating { Standard, HighPerformance, CoolingPaint }

    // Which end of each cooling effect's evidence to use (app v1.4 ranges):
    //   Central  the values every published figure uses
    //   Weak     cool roofs and pavements at -4 K per unit albedo (bottom of the published -4 to
    //            -8 K; Central is -8), trees and parks at the weak end of their spatial bootstrap
    //   Strong   the strong end (for roofs and pavements the same as Central)
    // A plan's range is its result with every effect Weak and with every effect Strong.
    public enum EffectEnd { Central, Weak, Strong }

    // C# port of analysis/src/coolcairo/interventions.py. Keep the two in sync.
    // Pure arithmetic on precomputed coefficients from district.json: no model solving at runtime.
    // All temperatures are land SURFACE temperature (Landsat LST), not air temperature.
    public class InterventionModel
    {
        readonly DistrictData _d;
        // Per intervention, per block: 0..1 of the intervention's full adoption in that block
        // (all roofs coated / cap of dark ground planted / remaining dark ground coated /
        // cap of bare sand greened).
        readonly float[][] _share;

        public event Action Changed;

        // Undo: a copy of every share taken before each brush stroke and before Reset all.
        const int MaxUndo = 50;
        readonly List<(float[][] shares, RoofCoating? coating)> _undo = new List<(float[][], RoofCoating?)>();

        // Counts changes, so a stroke that changed nothing can drop its undo step.
        public int Version { get; private set; }
        public bool CanUndo => _undo.Count > 0;

        public string CityName => _d.CityName;   // picks the city's summer evaporation for water use

        public InterventionModel(DistrictData district)
        {
            _d = district;
            _source = district.HasEnmap ? MaterialSource.Enmap : MaterialSource.Sentinel2;
            int kinds = Enum.GetValues(typeof(Intervention)).Length;
            _share = new float[kinds][];
            for (int k = 0; k < kinds; k++) _share[k] = new float[district.BlockCount];
        }

        MaterialSource _source;

        // EnMAP when the district has it (Cairo), else Sentinel-2. Switching keeps the plan and
        // re-evaluates it with the other materials.
        public MaterialSource Source
        {
            get => _source;
            set
            {
                if (value == MaterialSource.Enmap && !_d.HasEnmap) value = MaterialSource.Sentinel2;
                if (value == _source) return;
                _source = value;
                Version++;
                Changed?.Invoke();
            }
        }

        public bool UsesEnmap => _source == MaterialSource.Enmap;

        // Keep in sync with aoi.yaml cool_roof (dts_per_albedo, albedo_after,
        // albedo_high_performance) and interventions.high_performance_extra_delta.
        public const float DtsPerAlbedo = -8f;
        public const float StandardCoatingAlbedo = 0.70f;
        public const float HighPerformanceCoatingAlbedo = 0.90f;

        // Cooling paint. Keep in sync with analysis interventions.py (COOLING_PAINT_*).
        public const float CoolingPaintAlbedo = 0.80f;           // 0.95 new - up to 0.15 for dust and ageing
        public const float CoolingPaintDtsPerAlbedo = -18.7f;    // block average, Landsat, seven US cities
        public const float RoofTrialDtsPerAlbedo = -34.3f;       // the roof itself: 24 deg C / (0.95 - 0.25) in full sun

        // ---------- scenarios: shade canopies and street watering ----------

        // Canopies over streets, parking and squares, at most this share of a block's dark ground
        // (an assumption, as the tree cap). The satellite sees the canopy's top, so the block
        // average changes by the top's lighter colour only; the shaded ground below is far cooler
        // (ShadedGround*), which the block average does not show.
        public const float ShadeMaxShare = 0.30f;
        public const float CanopyAlbedo = 0.60f;                // light fabric, some dust (assumption)
        public const float ShadedGroundLow = 16f, ShadedGroundHigh = 26f;   // deg C cooler, hottest hours, Phoenix
        // Watered asphalt while it stays wet: Paris field tests, up to 4 (shade), 7 and 13 deg C (sun).
        public const float WateringDelta = -7f, WateringDeltaWeak = -4f, WateringDeltaStrong = -13f;

        public float AsphaltAlbedo => UsesEnmap ? _d.enmap.albedoAsphalt : 0.12f;   // aoi.yaml cool_pavement.albedo_before
        public float ShadeDelta => Math.Min(0f, DtsPerAlbedo * DtsScale * (CanopyAlbedo - AsphaltAlbedo));
        public float StreetWateringDelta => PickS2(WateringDelta, WateringDeltaWeak, WateringDeltaStrong);

        public bool Uses(Intervention kind)
        {
            foreach (float v in _share[(int)kind]) if (v >= 0.01f) return true;
            return false;
        }

        // "paint + shade": the parts of the plan that are scenarios; empty for a standard plan.
        public string ScenarioName
        {
            get
            {
                bool shade = Uses(Intervention.ShadeCanopy), water = Uses(Intervention.StreetWatering);
                var parts = new List<string>();
                if (UsesCoolingPaint) parts.Add(shade || water ? "paint" : "cooling paint");
                if (shade) parts.Add("shade");
                if (water) parts.Add("watering");
                // Shown on screen only: one of seven fixed texts, all in the Arabic table.
                return L.T(string.Join(" + ", parts));
            }
        }

        public bool IsScenario => UsesCoolingPaint || Uses(Intervention.ShadeCanopy) || Uses(Intervention.StreetWatering);

        RoofCoating _coating = RoofCoating.Standard;

        // Switching keeps the plan and re-evaluates the cool roofs with the other coating.
        public RoofCoating Coating
        {
            get => _coating;
            set
            {
                if (value == _coating) return;
                _coating = value;
                Version++;
                Changed?.Invoke();
            }
        }

        // Tree age (app v1.5): young trees shade less. The crown grows from 1.2 m at planting to the
        // mature 6 m at 20 years (linear; an assumption, typical of street trees in hot cities), and
        // canopy area goes with the crown's square. 20 years = mature = the model as published.
        public static readonly int[] TreeAges = { 1, 10, 20 };
        public const int MatureTreeYears = 20;
        const float PlantingCrownM = 1.2f, MatureCrownM = 6f;
        int _treeYears = MatureTreeYears;

        public int TreeYears
        {
            get => _treeYears;
            set
            {
                value = Math.Clamp(value, 1, MatureTreeYears);
                if (value == _treeYears) return;
                _treeYears = value;
                Version++;
                Changed?.Invoke();
            }
        }

        public static float TreeGrowthAt(int years)
        {
            if (years >= MatureTreeYears) return 1f;
            float crown = PlantingCrownM + (MatureCrownM - PlantingCrownM) * Math.Max(0, years) / MatureTreeYears;
            return crown * crown / (MatureCrownM * MatureCrownM);
        }

        public float TreeGrowth => TreeGrowthAt(_treeYears);

        // The share of dark ground under canopy at full adoption, at the chosen tree age.
        float TreeCanopyShare => _treeYears >= MatureTreeYears ? TreeMaxShare : TreeMaxShare * TreeGrowth;

        public float CoatingAlbedo => _coating switch
        {
            RoofCoating.HighPerformance => HighPerformanceCoatingAlbedo,
            RoofCoating.CoolingPaint => CoolingPaintAlbedo,
            _ => StandardCoatingAlbedo,
        };

        public bool UsesCoolingPaint => _coating == RoofCoating.CoolingPaint;

        // Today's roof albedos, read back from the standard coating's central effects.
        static float AlbedoFrom(float standardDelta) => StandardCoatingAlbedo - standardDelta / DtsPerAlbedo;
        public float DarkRoofAlbedo => AlbedoFrom(UsesEnmap ? _d.enmap.coolRoofDustyDeltaC : _d.model.coolRoofDarkDeltaC);
        public float PaleRoofAlbedo => AlbedoFrom(UsesEnmap ? _d.enmap.coolRoofPaleDeltaC : _d.model.coolRoofPaleDeltaC);

        // Weak end: the white paint's sensitivity.
        float CoolingPaintDelta(float roofAlbedo) =>
            (_end == EffectEnd.Weak ? DtsPerAlbedo : CoolingPaintDtsPerAlbedo) * (CoolingPaintAlbedo - roofAlbedo);

        // Albedo gained x block-area share, if all the block's roofs are coated.
        float RoofAlbedoGain(int block) => DarkRoofArea(block) * (CoatingAlbedo - DarkRoofAlbedo)
                                         + PaleRoofArea(block) * (CoatingAlbedo - PaleRoofAlbedo);

        // Coated roof area (m2), and m2 x albedo gained: what the electricity estimate needs.
        public (float area, float gain) CoatedRoofs()
        {
            float area = 0f, gain = 0f;
            for (int b = 0; b < _d.BlockCount; b++)
            {
                if (!IsValid(b)) continue;
                float m2 = Share(Intervention.CoolRoof, b) * BlockAreaM2;
                area += m2 * (DarkRoofArea(b) + PaleRoofArea(b));
                gain += m2 * RoofAlbedoGain(b);
            }
            return (area, gain);
        }

        // The painted roofs' own surface in full sun (not the block average): the plan's mean, negative deg C.
        // From the field trial, so for cooling paint only; 0 otherwise and without coated roofs.
        public float PaintedRoofDelta()
        {
            if (!UsesCoolingPaint) return 0f;
            var (area, gain) = CoatedRoofs();
            return area > 0f ? RoofTrialDtsPerAlbedo * gain / area : 0f;
        }

        public float PaintedRoofDelta(int block)
        {
            if (!UsesCoolingPaint || !IsValid(block) || Share(Intervention.CoolRoof, block) <= 0f) return 0f;
            float area = DarkRoofArea(block) + PaleRoofArea(block);
            return area > 0f ? RoofTrialDtsPerAlbedo * RoofAlbedoGain(block) / area : 0f;
        }

        // Extra surface cooling per unit roof area coated, on top of the standard 0.70 coating:
        // -8 K per unit albedo x (0.90 - 0.70) = -1.6 deg C. Zero for the standard coating.
        public float CoatingExtraDelta => DtsPerAlbedo * DtsScale * (CoatingAlbedo - StandardCoatingAlbedo);

        // ---------- ranges ----------

        // Bottom of the published range, used for the Sentinel-2 effects' weak end.
        public const float DtsPerAlbedoWeak = -4f;

        EffectEnd _end = EffectEnd.Central;
        public EffectEnd End => _end;

        bool EnmapRanges => UsesEnmap && _d.enmap.HasRanges;

        // Ranges exist for EnMAP districts exported by v1.4 and for every Sentinel-2 district.
        public bool HasRanges => !UsesEnmap || EnmapRanges;

        float Pick(float central, float weak, float strong) =>
            _end == EffectEnd.Central || !EnmapRanges ? central : _end == EffectEnd.Weak ? weak : strong;

        // Sentinel-2 heat model v3 (app v1.11): tree and park effects with their bootstrap range.
        bool S2V3 => !UsesEnmap && _d.model.IsV3;
        float PickS2(float central, float weak, float strong) =>
            _end == EffectEnd.Central ? central : _end == EffectEnd.Weak ? weak : strong;

        // Cool-roof and cool-pavement scale for the Sentinel-2 effects and the coating extra.
        float DtsScale => _end switch
        {
            EffectEnd.Weak => (EnmapRanges ? _d.enmap.dtsPerAlbedoWeak : DtsPerAlbedoWeak) / DtsPerAlbedo,
            EffectEnd.Strong when EnmapRanges => _d.enmap.dtsPerAlbedoStrong / DtsPerAlbedo,
            _ => 1f,
        };

        // Any figure computed with every effect at one end, then back to Central.
        public T AtEnd<T>(EffectEnd end, Func<T> figure)
        {
            var keep = _end;
            _end = end;
            try { return figure(); }
            finally { _end = keep; }
        }

        // The plan's heat exposure with every effect weak, and with every effect strong.
        public (float weak, float strong) ExposureRange() =>
            (AtEnd(EffectEnd.Weak, () => TotalExposure()), AtEnd(EffectEnd.Strong, () => TotalExposure()));

        // One block's temperature change with every effect weak / strong.
        public (float weak, float strong) DeltaRange(int block) =>
            (AtEnd(EffectEnd.Weak, () => DeltaLst(block)), AtEnd(EffectEnd.Strong, () => DeltaLst(block)));

        // ---------- treatable areas (block-area shares) for the current source ----------
        // Keep in sync with analysis enmap_materials.treatable_areas (EnMAP) and
        // interventions.py (Sentinel-2).

        // EnMAP's pale share of the roof materials (half and half where it sees neither).
        float PaleShare(int block)
        {
            var b = _d.blocks;
            float both = b.enmapPaleRoof[block] + b.enmapDustyRoof[block];
            return both > 0f ? b.enmapPaleRoof[block] / both : 0.5f;
        }

        float Ground(int block) => Math.Max(0f, 1f - _d.blocks.roofFrac[block]);

        // Darker roofs: dark roofs (Sentinel-2) or dusty roofs (EnMAP), on footprints.
        public float DarkRoofArea(int block) => UsesEnmap
            ? _d.blocks.roofFrac[block] * (1f - PaleShare(block)) : _d.blocks.darkRoofFrac[block];

        public float PaleRoofArea(int block) => UsesEnmap
            ? _d.blocks.roofFrac[block] * PaleShare(block) : _d.blocks.paleRoofFrac[block];

        // Dark ground: dark ground (Sentinel-2) or asphalt on the ground (EnMAP).
        public float DarkGroundArea(int block) => UsesEnmap
            ? Math.Min(_d.blocks.enmapAsphalt[block], Ground(block)) : _d.blocks.darkGroundFrac[block];

        public float SandArea(int block) => UsesEnmap
            ? Math.Min(_d.blocks.enmapSand[block], Ground(block)) : _d.blocks.soilFrac[block];

        // Effects per unit block area treated, for the current source.
        // At the Weak / Strong end (ranges) they move within their evidence; Sentinel-2 trees and
        // parks have no range (the proof-of-concept model).
        public float CoolRoofDarkDelta => UsesCoolingPaint ? CoolingPaintDelta(DarkRoofAlbedo) : (UsesEnmap
            ? Pick(_d.enmap.coolRoofDustyDeltaC, _d.enmap.coolRoofDustyDeltaCWeak, _d.enmap.coolRoofDustyDeltaCStrong)
            : _d.model.coolRoofDarkDeltaC * DtsScale) + CoatingExtraDelta;
        public float CoolRoofPaleDelta => UsesCoolingPaint ? CoolingPaintDelta(PaleRoofAlbedo) : (UsesEnmap
            ? Pick(_d.enmap.coolRoofPaleDeltaC, _d.enmap.coolRoofPaleDeltaCWeak, _d.enmap.coolRoofPaleDeltaCStrong)
            : _d.model.coolRoofPaleDeltaC * DtsScale) + CoatingExtraDelta;
        public float TreesDelta => UsesEnmap
            ? Pick(_d.enmap.treesDeltaC, _d.enmap.treesDeltaCWeak, _d.enmap.treesDeltaCStrong)
            : S2V3 ? PickS2(_d.model.treesDeltaC, _d.model.treesDeltaCWeak, _d.model.treesDeltaCStrong)
            : _d.model.vegFrac - _d.model.darkGroundFrac;
        public float CoolPavementDelta => UsesEnmap
            ? Pick(_d.enmap.coolPavementDeltaC, _d.enmap.coolPavementDeltaCWeak, _d.enmap.coolPavementDeltaCStrong)
            : _d.model.coolPavementDeltaC * DtsScale;
        public float PocketParkDelta => UsesEnmap
            ? Pick(_d.enmap.pocketParkDeltaC, _d.enmap.pocketParkDeltaCWeak, _d.enmap.pocketParkDeltaCStrong)
            : S2V3 ? PickS2(_d.model.pocketParkDeltaC, _d.model.pocketParkDeltaCWeak, _d.model.pocketParkDeltaCStrong)
            : _d.model.pocketParkDeltaC;

        // Adoption caps exported from config (fallbacks for older district.json files).
        public float TreeMaxShare => _d.model.treeMaxShare > 0f ? _d.model.treeMaxShare : 0.25f;
        public float ParkMaxShare => _d.model.parkMaxShare > 0f ? _d.model.parkMaxShare : 0.5f;

        public bool IsValid(int block) => _d.blocks.valid[block] == 1;

        public float BaselineLst(int block) => _d.blocks.lstC[block] + _climateShift;

        // Summers around 2045 (app v1.12): every block's surface temperature rises by the CMIP6
        // models' median change in summer daily maximum air temperature (make_climate_2050.py),
        // assuming the surface warms like the air. Exposure keeps today's reference temperature,
        // so it grows; plans are scored against the warmer baseline. 0 = today.
        float _climateShift;
        public float ClimateShiftC
        {
            get => _climateShift;
            set
            {
                if (value == _climateShift) return;
                _climateShift = value;
                Version++;
                Changed?.Invoke();
            }
        }
        public bool Future => _climateShift != 0f;

        // Block-area shares changed by each intervention (used for the maths and for colouring).
        public float TreePlantedFrac(int block) =>
            Share(Intervention.Trees, block) * TreeCanopyShare * DarkGroundArea(block);

        public float ShadedFrac(int block) =>
            Share(Intervention.ShadeCanopy, block) * ShadeMaxShare * DarkGroundArea(block);

        // Pavements coat the dark ground that trees and canopies have not taken.
        public float PavementCoatedFrac(int block) =>
            Share(Intervention.CoolPavement, block) * (DarkGroundArea(block) - TreePlantedFrac(block) - ShadedFrac(block));

        // Watering wets the dark ground that nothing else has taken.
        public float WateredFrac(int block) =>
            Share(Intervention.StreetWatering, block) *
            (DarkGroundArea(block) - TreePlantedFrac(block) - ShadedFrac(block) - PavementCoatedFrac(block));

        public float ParkGreenedFrac(int block) =>
            Share(Intervention.PocketPark, block) * ParkMaxShare * SandArea(block);

        // Delta LST (deg C, negative = cooler) for one block with its current interventions.
        public float DeltaLst(int block)
        {
            if (!IsValid(block)) return 0f;
            return MeasureDelta(Intervention.CoolRoof, block) + MeasureDelta(Intervention.Trees, block)
                 + MeasureDelta(Intervention.CoolPavement, block) + MeasureDelta(Intervention.PocketPark, block)
                 + MeasureDelta(Intervention.ShadeCanopy, block) + MeasureDelta(Intervention.StreetWatering, block);
        }

        // One measure's part of a block's Delta LST in the current plan (the parts add up).
        public float MeasureDelta(Intervention kind, int block) =>
            MeasureDeltaWith(kind, block, Share(Intervention.CoolRoof, block), Share(Intervention.Trees, block),
                             Share(Intervention.CoolPavement, block), Share(Intervention.PocketPark, block),
                             Share(Intervention.ShadeCanopy, block), Share(Intervention.StreetWatering, block));

        // The same arithmetic for any shares (0..1 of each measure's full adoption in the block),
        // so the plan builder can preview a plan without applying it.
        float MeasureDeltaWith(Intervention kind, int block, float roof, float trees, float pavement, float park, float shade, float water)
        {
            if (!IsValid(block)) return 0f;
            float planted = trees * TreeCanopyShare * DarkGroundArea(block);
            float shaded = shade * ShadeMaxShare * DarkGroundArea(block);
            return kind switch
            {
                Intervention.CoolRoof => roof * (CoolRoofDarkDelta * DarkRoofArea(block) + CoolRoofPaleDelta * PaleRoofArea(block)),
                Intervention.Trees => TreesDelta * planted,
                Intervention.CoolPavement => CoolPavementDelta * pavement * (DarkGroundArea(block) - planted - shaded),
                Intervention.ShadeCanopy => ShadeDelta * shaded,
                Intervention.StreetWatering => StreetWateringDelta * water * (1f - pavement) * (DarkGroundArea(block) - planted - shaded),
                _ => PocketParkDelta * park * ParkMaxShare * SandArea(block),
            };
        }

        float DeltaWith(int block, float roof, float trees, float pavement, float park, float shade, float water)
        {
            float sum = 0f;
            foreach (Intervention k in Enum.GetValues(typeof(Intervention)))
                sum += MeasureDeltaWith(k, block, roof, trees, pavement, park, shade, water);
            return sum;
        }

        // ---------- plan builder ----------

        // Share of a block the four measures can change at all: roofs (cool roofs), dark ground
        // (street trees, then cool pavements on the rest) and the park cap of bare sand.
        public float TreatableShare(int block)
        {
            if (!IsValid(block)) return 0f;
            return _d.blocks.roofFrac[block] + DarkGroundArea(block) + ParkMaxShare * SandArea(block);
        }

        // Heat exposure these measures (at this adoption) would remove from one block, from today.
        public float RemovableExposure(int block, bool[] measures, float adoption)
        {
            if (!IsValid(block)) return 0f;
            float S(Intervention k) => measures != null && On(measures, (int)k) ? adoption : 0f;
            float delta = DeltaWith(block, S(Intervention.CoolRoof), S(Intervention.Trees), S(Intervention.CoolPavement), S(Intervention.PocketPark),
                                    S(Intervention.ShadeCanopy), S(Intervention.StreetWatering));
            float after = Residents(block) * Math.Max(0f, BaselineLst(block) + delta - _d.model.heatReferenceC);
            return Exposure(block, false) - after;
        }

        // Valid blocks in the builder's order (stable, as the report's targeted plan).
        public List<int> RankBlocks(RankBy by, bool[] measures = null, float adoption = 1f)
        {
            var valid = Enumerable.Range(0, _d.BlockCount).Where(IsValid);
            var ordered = by switch
            {
                RankBy.Temperature => valid.OrderByDescending(BaselineLst),
                RankBy.Weighted => valid.OrderByDescending(PriorityScore).ThenByDescending(BaselineLst),
                RankBy.Residents => valid.OrderByDescending(Residents).ThenByDescending(BaselineLst),
                RankBy.CoolingPotential => valid.OrderByDescending(b => RemovableExposure(b, measures, adoption))
                                                .ThenByDescending(b => Exposure(b, false)).ThenByDescending(BaselineLst),
                _ => valid.OrderByDescending(b => Exposure(b, false)).ThenByDescending(BaselineLst),
            };
            return ordered.ToList();
        }

        // ---------- where to act first (app v1.5) ----------

        // Weights for heat, residents, vulnerable share and room to act; 0 leaves a factor out.
        public static readonly float[] DefaultWeights = { 1f, 1f, 0f, 0f };
        public readonly float[] Weights = (float[])DefaultWeights.Clone();
        public static readonly string[] WeightNames = { "Heat", "Residents", "Vulnerable", "Room to act" };

        public bool HasVulnerability => _d.VulnerabilityScored;

        // Vulnerable share relative to the district's (1 = typical); 1 without the data.
        public float VulnerabilityFactor(int block)
        {
            if (!HasVulnerability || _d.vulnerability.districtShare <= 0f) return 1f;
            float s = _d.blocks.vulnerableShare[block];
            return s > 0f ? s / _d.vulnerability.districtShare : 1f;
        }

        // heat^w0 × residents^w1 × vulnerability^w2 × room^w3, with heat = °C above the typical
        // block (0 at or below it) and room = the block share the measures can change. With the
        // default weights this is exactly Exposure(block, false).
        public float PriorityScore(int block)
        {
            if (!IsValid(block)) return 0f;
            float heat = Math.Max(0f, BaselineLst(block) - _d.model.heatReferenceC);
            float score = Pow(heat, Weights[0]) * Pow(Residents(block), Weights[1]);
            if (Weights[2] != 0f) score *= Pow(VulnerabilityFactor(block), Weights[2]);
            if (Weights[3] != 0f) score *= Pow(Math.Max(0.01f, TreatableShare(block)), Weights[3]);
            return score;
        }

        static float Pow(float x, float w) => w == 1f ? x : w == 0f ? 1f : (float)Math.Pow(x, w);

        public bool DefaultWeightsSet => Weights.SequenceEqual(DefaultWeights);
        public void ResetWeights() => Array.Copy(DefaultWeights, Weights, Weights.Length);

        // The blocks a plan covers: the first `share` of the ranking (1/3 of 576 = 192, as the report).
        public List<int> PlanBlocks(RankBy by, float share, bool[] measures = null, float adoption = 1f)
        {
            var ranked = RankBlocks(by, measures, adoption);
            int n = Math.Clamp((int)Math.Floor(ranked.Count * share + 1e-4f), 0, ranked.Count);
            return ranked.GetRange(0, n);
        }

        public struct PlanPreview { public float exposure, residentsCooled, residentsAboveTypical, meanLst; public int blocks; }

        // What a plan would do from today's district (nothing applied): the builder's preview.
        // A short list leaves the later measures (the scenarios) off.
        static bool On(bool[] measures, int kind) => kind < measures.Length && measures[kind];

        public PlanPreview Preview(bool[] measures, RankBy by, float share, float adoption)
        {
            var chosen = new HashSet<int>(PlanBlocks(by, share, measures, adoption));
            float S(Intervention k) => On(measures, (int)k) ? adoption : 0f;
            var p = new PlanPreview { blocks = chosen.Count };
            float lstSum = 0f;
            int n = 0;
            for (int i = 0; i < _d.BlockCount; i++)
            {
                if (!IsValid(i)) continue;
                float delta = chosen.Contains(i)
                    ? DeltaWith(i, S(Intervention.CoolRoof), S(Intervention.Trees), S(Intervention.CoolPavement), S(Intervention.PocketPark),
                                    S(Intervention.ShadeCanopy), S(Intervention.StreetWatering))
                    : 0f;
                float lst = BaselineLst(i) + delta;
                p.exposure += Residents(i) * Math.Max(0f, lst - _d.model.heatReferenceC);
                if (lst > _d.model.heatReferenceC) p.residentsAboveTypical += Residents(i);
                if (delta < -0.01f) p.residentsCooled += Residents(i);
                lstSum += lst;
                n++;
            }
            p.meanLst = n == 0 ? 0f : lstSum / n;
            return p;
        }

        // Replace the current plan with the builder's plan; one undo step.
        public void ApplyPlan(bool[] measures, RankBy by, float share, float adoption)
        {
            SaveUndo();
            var chosen = PlanBlocks(by, share, measures, adoption);
            Batch(() =>
            {
                foreach (var arr in _share) Array.Clear(arr, 0, arr.Length);
                Version++;
                foreach (int b in chosen)
                    for (int k = 0; k < _share.Length; k++)
                        if (On(measures, k)) Apply((Intervention)k, b, Math.Clamp(adoption, 0f, 1f));
            });
        }

        // Delta LST of one measure at full adoption in a block, on its own (no other measures):
        // coolcairo.interventions.full_adoption_deltas. Pavements then coat all the dark ground.
        public float FullAdoptionDelta(Intervention kind, int block)
        {
            if (!IsValid(block)) return 0f;
            return kind switch
            {
                Intervention.CoolRoof => CoolRoofDarkDelta * DarkRoofArea(block) + CoolRoofPaleDelta * PaleRoofArea(block),
                Intervention.Trees => TreesDelta * TreeCanopyShare * DarkGroundArea(block),
                Intervention.CoolPavement => CoolPavementDelta * DarkGroundArea(block),
                Intervention.ShadeCanopy => ShadeDelta * ShadeMaxShare * DarkGroundArea(block),
                Intervention.StreetWatering => StreetWateringDelta * DarkGroundArea(block),
                _ => PocketParkDelta * ParkMaxShare * SandArea(block),
            };
        }

        public float Lst(int block) => BaselineLst(block) + DeltaLst(block);

        // Dark (or dusty) share of the uncoated roof area, for colouring roofs.
        public float DarkRoofShareOfRoofs(int block)
        {
            float dark = DarkRoofArea(block), all = dark + PaleRoofArea(block);
            return all <= 0f ? 0f : dark / all;
        }

        public void Apply(Intervention kind, int block, float amount)
        {
            if (block < 0 || !IsValid(block)) return;
            var arr = _share[(int)kind];
            float next = Math.Clamp(arr[block] + amount, 0f, 1f);
            if (next == arr[block]) return;
            arr[block] = next;
            Version++;
            if (_batch == 0) Changed?.Invoke();
        }

        // Many changes as one: listeners hear about them once, at the end.
        int _batch;
        public void Batch(Action changes)
        {
            int before = Version;
            _batch++;
            try { changes(); }
            finally { _batch--; }
            if (_batch == 0 && Version != before) Changed?.Invoke();
        }

        // The report's targeted plan: the riskiest third of valid blocks by today's heat exposure,
        // ties broken by surface temperature, hottest first (coolcairo.interventions.targeted_plan_delta).
        public List<int> TargetedPlanBlocks()
        {
            // Stable ordering, as AutoTest and DemoRecorder rank, so all three cool the same blocks.
            var ranked = Enumerable.Range(0, _d.BlockCount).Where(IsValid)
                .OrderByDescending(b => Exposure(b, false)).ThenByDescending(BaselineLst).ToList();
            return ranked.GetRange(0, ranked.Count / 3);
        }

        // The targeted plan's measures for the current source. Sentinel-2: the report's cool roofs +
        // pocket parks. EnMAP: cool roofs + street trees + cool pavements: the roofs, and both street
        // measures on the asphalt EnMAP sees as the large hot surface (a third of the district);
        // cool pavements cover the asphalt the trees leave (enmap_materials.plan_figures). Where the
        // analysis adds pocket parks (enmap.targetedParks, Riyadh's open sand), they join the plan.
        bool TargetedParks => UsesEnmap && _d.enmap != null && _d.enmap.targetedParks == 1;

        public Intervention[] TargetedMeasures => UsesEnmap
            ? (TargetedParks
                ? new[] { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement, Intervention.PocketPark }
                : new[] { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement })
            : new[] { Intervention.CoolRoof, Intervention.PocketPark };

        public string TargetedPlanName => UsesEnmap
            ? (TargetedParks ? L.T("roofs + trees + pavements + parks") : L.T("roofs + trees + pavements"))
            : L.T("roofs + parks");

        // TargetedMeasures on TargetedPlanBlocks, added to the current plan; one undo step.
        public void ApplyTargetedPlan() => ApplyOn(TargetedPlanBlocks());

        // The lean targeted plan: the same measures on the same riskiest third, but only on the
        // blocks that carry heat exposure today (residents, and a surface above the typical block).
        // Exposure counts only heat above the reference and a block's cooling stays in that block,
        // so the lean plan removes the same exposure as the targeted plan for less money.
        public List<int> LeanPlanBlocks() => TargetedPlanBlocks().Where(b => Exposure(b, false) > 0f).ToList();

        public void ApplyLeanPlan() => ApplyOn(LeanPlanBlocks());

        // Maximum cooling (scenario): every lasting measure on the targeted plan's blocks, with
        // cooling paint. Street watering is left out: it works only while the street is wet.
        public static readonly Intervention[] MaximumMeasures =
            { Intervention.CoolRoof, Intervention.Trees, Intervention.CoolPavement, Intervention.PocketPark, Intervention.ShadeCanopy };

        public void ApplyMaximumPlan() => ApplyOn(TargetedPlanBlocks(), MaximumMeasures, RoofCoating.CoolingPaint);

        void ApplyOn(List<int> blocks, Intervention[] kinds = null, RoofCoating? paint = null)
        {
            SaveUndo();
            if (paint.HasValue) _undo[_undo.Count - 1] = (_undo[_undo.Count - 1].shares, _coating);   // undo brings the paint back too
            int before = Version;
            kinds ??= TargetedMeasures;
            Batch(() =>
            {
                if (paint.HasValue && paint.Value != _coating) { _coating = paint.Value; Version++; }
                foreach (int b in blocks)
                    foreach (var kind in kinds) Apply(kind, b, 1f);
            });
            if (Version == before) DropUndo();
        }

        // District heat exposure if one measure were applied in every block at full adoption,
        // on its own (coolcairo.interventions.exposure_reduction_summary).
        public float ExposureIfEverywhere(Intervention kind)
        {
            float sum = 0f;
            for (int i = 0; i < _d.BlockCount; i++)
            {
                if (!IsValid(i)) continue;
                sum += Residents(i) * Math.Max(0f, BaselineLst(i) + FullAdoptionDelta(kind, i) - _d.model.heatReferenceC);
            }
            return sum;
        }

        // Heat exposure the current plan removes, split by measure. In each block the removal is
        // shared out in proportion to each measure's part of the block's cooling, so the four
        // parts add up to the total removed.
        public float[] ExposureRemovedByMeasure()
        {
            var removed = new float[_share.Length];
            for (int i = 0; i < _d.BlockCount; i++)
            {
                float delta = DeltaLst(i);
                if (delta >= -1e-6f) continue;
                float gone = Exposure(i, false) - Exposure(i);
                if (gone <= 0f) continue;
                for (int k = 0; k < removed.Length; k++) removed[k] += gone * MeasureDelta((Intervention)k, i) / delta;
            }
            return removed;
        }

        // Blocks with any measure on them.
        public int TreatedBlocks()
        {
            int n = 0;
            for (int i = 0; i < _d.BlockCount; i++)
                foreach (var arr in _share)
                    if (arr[i] >= 0.01f) { n++; break; }
            return n;
        }

        // The blocks with the most heat exposure right now (with the plan), most first; only
        // blocks that still have some. Ties by surface temperature, as the targeted plan.
        public List<int> RiskiestBlocks(int count) =>
            Enumerable.Range(0, _d.BlockCount).Where(b => Exposure(b) > 0f)
                .OrderByDescending(b => Exposure(b)).ThenByDescending(Lst).Take(count).ToList();

        public void ResetAll()
        {
            if (HasPlan) SaveUndo();
            foreach (var arr in _share) Array.Clear(arr, 0, arr.Length);
            Version++;
            Changed?.Invoke();
        }

        // True when any block has any measure on it.
        public bool HasPlan
        {
            get
            {
                foreach (var arr in _share)
                    foreach (float v in arr)
                        if (v > 0f) return true;
                return false;
            }
        }

        public void SaveUndo()
        {
            var copy = new float[_share.Length][];
            for (int k = 0; k < _share.Length; k++) copy[k] = (float[])_share[k].Clone();
            _undo.Add((copy, null));
            if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        }

        // Forget the last undo step (a stroke that changed nothing).
        public void DropUndo()
        {
            if (_undo.Count > 0) _undo.RemoveAt(_undo.Count - 1);
        }

        // Back to the plan before the last stroke or Reset all.
        public bool Undo()
        {
            if (_undo.Count == 0) return false;
            var last = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            for (int k = 0; k < _share.Length; k++) Array.Copy(last.shares[k], _share[k], _share[k].Length);
            if (last.coating.HasValue) _coating = last.coating.Value;
            Version++;
            Changed?.Invoke();
            return true;
        }

        public float Share(Intervention kind, int block) => _share[(int)kind][block];

        // ---------- treated areas and saved plans (app v1.4 planner tools) ----------

        public float BlockAreaM2 => _d.blockSize * _d.blockSize;

        // Roof area coated in a block (block-area share): all roofs at full adoption.
        public float RoofCoatedFrac(int block) =>
            IsValid(block) ? Share(Intervention.CoolRoof, block) * _d.blocks.roofFrac[block] : 0f;

        // Square metres each measure changes in one block: roofs coated, tree canopy planted,
        // pavement coated, park greened, ground shaded, street watered.
        public float TreatedAreaM2(Intervention kind, int block)
        {
            if (!IsValid(block)) return 0f;
            float frac = kind switch
            {
                Intervention.CoolRoof => RoofCoatedFrac(block),
                Intervention.Trees => TreePlantedFrac(block),
                Intervention.CoolPavement => PavementCoatedFrac(block),
                Intervention.ShadeCanopy => ShadedFrac(block),
                Intervention.StreetWatering => WateredFrac(block),
                _ => ParkGreenedFrac(block),
            };
            return frac * BlockAreaM2;
        }

        public float[] TreatedAreaM2()
        {
            var area = new float[_share.Length];
            for (int i = 0; i < _d.BlockCount; i++)
                for (int k = 0; k < area.Length; k++) area[k] += TreatedAreaM2((Intervention)k, i);
            return area;
        }

        // A plan to come back to: every share plus the materials and coating it was made with.
        public class Snapshot
        {
            internal float[][] shares;
            public MaterialSource Source { get; internal set; }
            public RoofCoating Coating { get; internal set; }
        }

        public Snapshot Capture()
        {
            var copy = new float[_share.Length][];
            for (int k = 0; k < _share.Length; k++) copy[k] = (float[])_share[k].Clone();
            return new Snapshot { shares = copy, Source = _source, Coating = _coating };
        }

        // Today: no measures, with the current materials and coating (the swipe's default left side).
        public Snapshot Empty()
        {
            var zero = new float[_share.Length][];
            for (int k = 0; k < _share.Length; k++) zero[k] = new float[_d.BlockCount];
            return new Snapshot { shares = zero, Source = _source, Coating = _coating };
        }

        // A plan's share of one measure in one block (trees and rings of the swipe's left side).
        public static float Share(Snapshot s, Intervention kind, int block) => s.shares[(int)kind][block];

        // Back to a saved plan (Undo takes it back).
        public void Restore(Snapshot s)
        {
            if (s == null) return;
            SaveUndo();
            for (int k = 0; k < _share.Length; k++) Array.Copy(s.shares[k], _share[k], _share[k].Length);
            _source = s.Source == MaterialSource.Enmap && !_d.HasEnmap ? MaterialSource.Sentinel2 : s.Source;
            _coating = s.Coating;
            Version++;
            Changed?.Invoke();
        }

        // Run a figure as if a saved plan were applied, then put the current plan back.
        public T With<T>(Snapshot s, Func<T> figure)
        {
            var keep = Capture();
            for (int k = 0; k < _share.Length; k++) Array.Copy(s.shares[k], _share[k], _share[k].Length);
            _source = s.Source == MaterialSource.Enmap && !_d.HasEnmap ? MaterialSource.Sentinel2 : s.Source;
            _coating = s.Coating;
            try { return figure(); }
            finally
            {
                for (int k = 0; k < _share.Length; k++) Array.Copy(keep.shares[k], _share[k], _share[k].Length);
                _source = keep.Source;
                _coating = keep.Coating;
            }
        }

        // District mean surface temperature over valid blocks, before or after interventions.
        public float MeanLst(bool withInterventions = true)
        {
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < _d.BlockCount; i++)
            {
                if (!IsValid(i)) continue;
                sum += withInterventions ? Lst(i) : BaselineLst(i);
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }

        // District mean delta LST over valid blocks.
        public float MeanDelta()
        {
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < _d.BlockCount; i++)
            {
                if (!IsValid(i)) continue;
                sum += DeltaLst(i);
                n++;
            }
            return n == 0 ? 0f : sum / n;
        }

        // Heat exposure (heat risk): residents x degrees above the reference surface temperature.
        // Mirrors coolcairo.population.heat_exposure.
        public float Residents(int block) => IsValid(block) ? Math.Max(0f, _d.blocks.population[block]) : 0f;

        public float Exposure(int block, bool withInterventions = true)
        {
            if (!IsValid(block)) return 0f;
            float lst = withInterventions ? Lst(block) : BaselineLst(block);
            return Residents(block) * Math.Max(0f, lst - _d.model.heatReferenceC);
        }

        public float TotalExposure(bool withInterventions = true)
        {
            float sum = 0f;
            for (int i = 0; i < _d.BlockCount; i++) sum += Exposure(i, withInterventions);
            return sum;
        }

        public float TotalResidents()
        {
            float sum = 0f;
            for (int i = 0; i < _d.BlockCount; i++) sum += Residents(i);
            return sum;
        }

        // Residents living in blocks hotter than the typical block (the heat-exposure reference).
        public float ResidentsAboveTypical(bool withInterventions = true)
        {
            float sum = 0f;
            for (int i = 0; i < _d.BlockCount; i++)
            {
                if (!IsValid(i)) continue;
                float lst = withInterventions ? Lst(i) : BaselineLst(i);
                if (lst > _d.model.heatReferenceC) sum += Residents(i);
            }
            return sum;
        }

        // The blocks the plan treats (any measure on them, as TreatedBlocks): how many, their mean
        // surface temperature before and after, and the largest cooling of one block. A treated
        // block with nothing to change (no roofs, no sand) counts, at zero cooling.
        public (int blocks, float before, float after, float maxCooling) TreatedCooling()
        {
            int n = 0;
            float before = 0f, after = 0f, max = 0f;
            for (int i = 0; i < _d.BlockCount; i++)
            {
                if (!IsValid(i) || !_share.Any(arr => arr[i] >= 0.01f)) continue;
                float delta = DeltaLst(i);
                n++;
                before += BaselineLst(i);
                after += BaselineLst(i) + delta;
                max = Math.Min(max, delta);
            }
            return n == 0 ? (0, 0f, 0f, 0f) : (n, before / n, after / n, max);
        }

        // Residents living in blocks whose surface temperature the interventions lowered.
        public float ResidentsInCooledBlocks()
        {
            float sum = 0f;
            for (int i = 0; i < _d.BlockCount; i++)
                if (DeltaLst(i) < -0.01f) sum += Residents(i);
            return sum;
        }
    }
}
