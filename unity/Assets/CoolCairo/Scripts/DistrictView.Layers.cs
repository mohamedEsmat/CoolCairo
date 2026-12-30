using System.Collections.Generic;
using UnityEngine;

namespace CoolCairo
{
    // What the Materials view shows (app v1.12): our materials, ESA WorldCover land cover, Meta /
    // WRI tree canopy, building shade at an hour of a summer day, or the materials as Planet's
    // Tanager satellite sees them (for comparison: plans never use them).
    public enum MaterialLayer { Materials, LandCover, Canopy, Shade, Tanager }

    // What the Data confidence view shows: how good the inputs are, or whether three satellites agree.
    public enum ConfidenceLayer { Inputs, Sensors }

    // App v1.12 layers on the existing views: scene playback and the 2045 summers (Surface heat),
    // land cover, tree canopy and shade by hour (Materials), sensor agreement (Data confidence).
    public partial class DistrictView
    {
        // ---------- night (Surface heat) ----------
        // Measured summer nights (ECOSTRESS). The plan's cooling and the 2045 shift are for the day, so
        // neither is added; heat exposure and every plan number stay on the day map.
        public bool Night { get; private set; }
        float _nightMin, _nightMax;

        float NightLst(int block) => Data.blocks.nightC[block] > -100f ? Data.blocks.nightC[block] : float.NaN;

        public void SetNight(bool on)
        {
            on &= Data.HasNight;
            if (on == Night) return;
            SetHotDays(false);   // back to the typical day, and starts the fade when leaving the night
            if (!on) return;
            StartFade();
            Night = true;
            if (_nightMax <= _nightMin)
            {
                var v = new List<float>();
                for (int i = 0; i < Data.BlockCount; i++)
                    if (Model.IsValid(i) && !float.IsNaN(NightLst(i))) v.Add(NightLst(i));
                v.Sort();
                _nightMin = v[(int)(0.02f * (v.Count - 1))];
                _nightMax = v[(int)(0.98f * (v.Count - 1))];
            }
            HeatMin = _nightMin;
            HeatMax = _nightMax;
            Refresh();
        }

        // ---------- scene playback (Surface heat) ----------
        // -1: the median (or hottest days). Otherwise one clear summer scene, as the satellite saw it.
        public int Scene { get; private set; } = -1;
        float _sceneMin, _sceneMax, _sceneReference;

        public void SetScene(int scene)
        {
            if (!Data.HasScenes) scene = -1;
            int n = Data.HasScenes ? Data.scenePlayback.dates.Length : 0;
            if (scene >= 0) scene = ((scene % n) + n) % n;
            bool modeChange = (scene >= 0) != (Scene >= 0);
            if (modeChange || Night) StartFade();
            Night = false;
            Scene = scene;
            if (scene >= 0)
            {
                HotDays = false;
                ComputeSceneRange();
                HeatMin = _sceneMin;
                HeatMax = _sceneMax;
            }
            else
            {
                HeatMin = HotDays ? _hotMin : _medMin;
                HeatMax = HotDays ? _hotMax : _medMax;
            }
            Refresh();
        }

        // ◀ ▶ and Play: step through the scenes and wrap round (SetScene(-1) means "no scene").
        public void StepScene(int delta)
        {
            if (!Data.HasScenes) return;
            int n = Data.scenePlayback.dates.Length;
            SetScene((((Mathf.Max(0, Scene) + delta) % n) + n) % n);
        }

        public string SceneDate => Scene >= 0 ? Data.scenePlayback.dates[Scene] : null;

        // One colour scale for all scenes, so cooler and hotter days look cooler and hotter.
        void ComputeSceneRange()
        {
            if (_sceneMax > _sceneMin) return;
            var values = new List<float>();
            int n = Data.scenePlayback.dates.Length;
            for (int k = 0; k < n; k++)
                for (int i = 0; i < Data.BlockCount; i++)
                {
                    float v = Data.SceneLst(k, i);
                    if (Model.IsValid(i) && !float.IsNaN(v)) values.Add(v);
                }
            values.Sort();
            _sceneMin = values[(int)(0.02f * (values.Count - 1))];
            _sceneMax = values[(int)(0.98f * (values.Count - 1))];
            _sceneReference = values[(values.Count - 1) / 2];
        }

        // ---------- layers of the Materials and Data confidence views ----------
        public MaterialLayer MaterialLayer { get; private set; } = MaterialLayer.Materials;
        public ConfidenceLayer ConfidenceLayer { get; private set; } = ConfidenceLayer.Inputs;
        public int ShadeHourIndex { get; private set; } = -1;

        public bool HasMaterialLayer(MaterialLayer l) => l switch
        {
            MaterialLayer.LandCover => Data.HasLandCover,
            MaterialLayer.Canopy => Data.HasCanopy,
            MaterialLayer.Shade => Data.HasShade,
            MaterialLayer.Tanager => Data.HasTanager,
            _ => true,
        };

        public void SetMaterialLayer(MaterialLayer layer)
        {
            if (!HasMaterialLayer(layer)) layer = MaterialLayer.Materials;
            if (layer != MaterialLayer) StartFade();
            MaterialLayer = layer;
            if (layer == MaterialLayer.Shade && ShadeHourIndex < 0) ShadeHourIndex = DefaultShadeHour();
            ApplySun();
            Refresh();
        }

        public void SetShadeHour(int index)
        {
            if (!Data.HasShade) return;
            int n = Data.shadeByHour.hours.Length;
            ShadeHourIndex = ((index % n) + n) % n;
            ApplySun();
            Refresh();
        }

        public int ShadeHour => ShadeHourIndex >= 0 ? Data.shadeByHour.hours[ShadeHourIndex] : -1;

        int DefaultShadeHour()
        {
            int k = System.Array.IndexOf(Data.shadeByHour.hours, 15);
            return k >= 0 ? k : 0;
        }

        public void SetConfidenceLayer(ConfidenceLayer layer)
        {
            if (layer == ConfidenceLayer.Sensors && !Data.HasAgreement) layer = ConfidenceLayer.Inputs;
            if (layer != ConfidenceLayer) StartFade();
            ConfidenceLayer = layer;
            Refresh();
        }

        // While the shade layer is shown, the scene's sun stands where the real sun is at that hour,
        // so lit and shaded walls match the map (the project has no real-time shadows).
        // Otherwise SunCycle swings it as before.
        public bool ShadeSunActive => Mode == ViewMode.Materials && MaterialLayer == MaterialLayer.Shade && ShadeHourIndex >= 0;

        void ApplySun()
        {
            var sun = FindAnyObjectByType<SunCycle>();
            if (sun == null) return;
            if (ShadeSunActive)
            {
                var s = Data.shadeByHour;
                sun.Hold(s.sunElevation[ShadeHourIndex], s.sunAzimuth[ShadeHourIndex]);
            }
            else sun.Release();
        }

        // The spot check hides the 3D buildings, so the photo under them shows.
        public void SetBuildingsShown(bool on)
        {
            var go = transform.Find("Buildings");
            if (go != null) go.GetComponent<MeshRenderer>().enabled = on;
        }

        public bool BuildingsShown
        {
            get
            {
                var go = transform.Find("Buildings");
                return go == null || go.GetComponent<MeshRenderer>().enabled;
            }
        }

        // ---------- colours ----------
        public static readonly Color WcTree = new Color(0.13f, 0.45f, 0.20f);    // #22732F
        public static readonly Color WcGreen = new Color(0.62f, 0.78f, 0.36f);   // #9EC75C
        public static readonly Color WcBuilt = new Color(0.78f, 0.31f, 0.27f);   // #C74F45
        public static readonly Color WcBare = new Color(0.86f, 0.76f, 0.58f);    // #DBC294
        public static readonly Color WcWater = new Color(0.20f, 0.45f, 0.80f);   // #3373CC
        public static readonly Color AgreeColor = new Color(0.37f, 0.65f, 0.86f);    // as "high" confidence
        public static readonly Color PartlyColor = new Color(0.95f, 0.72f, 0.29f);
        public static readonly Color DisagreeColor = new Color(0.90f, 0.33f, 0.29f);
        static readonly Color NoCanopy = new Color(0.30f, 0.31f, 0.34f);
        static readonly Color FullCanopy = new Color(0.20f, 0.78f, 0.35f);
        static readonly Color Sunlit = new Color(0.98f, 0.83f, 0.45f);
        static readonly Color Shaded = new Color(0.16f, 0.22f, 0.42f);
        public const float CanopyScaleMax = 0.4f;   // 40 % canopy cover = full green

        public Color CanopyColor(float cover) => Color.Lerp(NoCanopy, FullCanopy, Mathf.Clamp01(cover / CanopyScaleMax));
        public Color ShadeColor(float share) => Color.Lerp(Sunlit, Shaded, Mathf.Clamp01(share));

        Color LayerGround(int i)
        {
            var b = Data.blocks;
            switch (MaterialLayer)
            {
                case MaterialLayer.LandCover:
                {
                    float sum = b.wcTree[i] + b.wcGreen[i] + b.wcBuilt[i] + b.wcBare[i] + b.wcWater[i];
                    if (sum <= 0f) return noData;
                    var c = (WcTree * b.wcTree[i] + WcGreen * b.wcGreen[i] + WcBuilt * b.wcBuilt[i] +
                             WcBare * b.wcBare[i] + WcWater * b.wcWater[i]) / sum;
                    c.a = 1f;
                    return c;
                }
                case MaterialLayer.Canopy:
                    return b.canopyCover[i] < -100f ? noData : CanopyColor(b.canopyCover[i]);
                case MaterialLayer.Shade:
                    return ShadeColor(Data.ShadeShare(ShadeHourIndex, i));
                case MaterialLayer.Tanager:
                {
                    // The colours of the EnMAP materials, so the two maps can be compared by eye.
                    if (b.tanagerSand[i] < -100f) return noData;
                    float sum = b.tanagerSand[i] + b.tanagerPaleRoof[i] + b.tanagerDustyRoof[i] + b.tanagerAsphalt[i] +
                                b.tanagerVegetation[i] + b.tanagerShade[i];
                    var c = (soil * b.tanagerSand[i] + brightSurface * b.tanagerPaleRoof[i] + DustyRoof * b.tanagerDustyRoof[i] +
                             darkSurface * b.tanagerAsphalt[i] + vegetation * b.tanagerVegetation[i] + Shade * b.tanagerShade[i]) /
                            Mathf.Max(1e-4f, sum);
                    c.a = 1f;
                    return c;
                }
            }
            return noData;
        }

        Color AgreementColor(int block)
        {
            int c = Data.blocks.agreeClass[block];
            return c switch { 2 => AgreeColor, 1 => PartlyColor, 0 => DisagreeColor, _ => noData };
        }

        public IEnumerable<(string label, Color color)> LayerLegend()
        {
            if (Mode == ViewMode.Confidence && ConfidenceLayer == ConfidenceLayer.Sensors)
            {
                var a = Data.sensorAgreement;
                yield return (L.F($"Agree: shares within {a.agreeMax:P0} of each other"), AgreeColor);
                yield return (L.F($"Partly: within {a.partlyMax:P0}"), PartlyColor);
                yield return (L.T("Disagree: further apart"), DisagreeColor);
                yield break;
            }
            if (Mode != ViewMode.Materials) yield break;
            switch (MaterialLayer)
            {
                case MaterialLayer.LandCover:
                    yield return (L.T("Trees"), WcTree);
                    yield return (L.T("Grass, shrubs, crops"), WcGreen);
                    yield return (L.T("Built-up"), WcBuilt);
                    yield return (L.T("Bare / sand"), WcBare);
                    yield return (L.T("Water"), WcWater);
                    break;
                case MaterialLayer.Canopy:
                    foreach (float f in new[] { 0f, 0.1f, 0.2f, 0.3f, CanopyScaleMax })
                        yield return (f >= CanopyScaleMax ? L.F($"{f:P0}+ of the block under tree canopy") : $"{f:P0}", CanopyColor(f));
                    break;
                case MaterialLayer.Shade:
                    foreach (float f in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
                        yield return (f >= 1f ? L.T("100% of the block in building shade") : $"{f:P0}", ShadeColor(f));
                    break;
                case MaterialLayer.Tanager:
                    yield return (L.T("Pale roof (concrete, light paint)"), brightSurface);
                    yield return (L.T("Dusty roof"), DustyRoof);
                    yield return (L.T("Asphalt / paved"), darkSurface);
                    yield return (L.T("Sand / bare ground"), soil);
                    yield return (L.T("Vegetation"), vegetation);
                    yield return (L.T("Shade (shadow, material unseen)"), Shade);
                    break;
            }
        }
    }
}
