using System;
using System.Collections.Generic;
using UnityEngine;

namespace CoolCairo
{
    public enum ViewMode { Materials, Heat, Risk, Growth, Confidence }

    // Colour schemes for the Surface heat view, chosen with the buttons in the colour key.
    //   Report:  blue -> light grey -> orange, centred on the typical urban block (heatReferenceC),
    //            the same colours as the methodology report's maps.
    //   Inferno: black -> purple -> orange -> yellow, the classic thermal-camera look.
    //   Warm:    pale yellow -> orange -> dark red.
    public enum HeatPalette { Report, Inferno, Warm }

    // How the heat-risk view colours blocks (app v1.5): a smooth ramp (default), five fixed
    // classes with plain words, or five equal-count groups.
    public enum RiskClassing { Smooth, Fixed, EqualCount }

    // Loads district.json, builds the buildings mesh and the block-level ground overlay,
    // and recolours both whenever the view mode or interventions change.
    public partial class DistrictView : MonoBehaviour
    {
        [SerializeField] TextAsset districtJson;
        [SerializeField] Material buildingMaterial;  // CoolCairo/VertexColorLit
        [SerializeField] Material groundMaterial;    // URP Unlit, base map replaced at runtime

        [Header("Material colours")]
        [SerializeField] Color brightSurface = new Color(0.86f, 0.83f, 0.76f);
        [SerializeField] Color darkSurface = new Color(0.22f, 0.22f, 0.24f);
        [SerializeField] Color vegetation = new Color(0.33f, 0.55f, 0.27f);
        [SerializeField] Color soil = new Color(0.84f, 0.70f, 0.49f);
        // EnMAP materials: dusty roofs are a greyer brown than sand so the two read apart, and
        // shade (no material seen, only shadow) is a dark blue-grey.
        public static readonly Color DustyRoof = new Color(0.58f, 0.51f, 0.44f);  // #94826F
        public static readonly Color Shade = new Color(0.16f, 0.19f, 0.27f);      // #293045
        // Treated surfaces get their own icy cyan / blue, used nowhere else on the map: plain
        // white and light grey were almost invisible next to Cairo's pale beige roofs.
        // Same colours as the treatment rings (TreatmentOverlay).
        [SerializeField] Color coolRoof = new Color(0.66f, 0.93f, 1f);       // #A8EEFF
        [SerializeField] Color coolPavement = new Color(0.25f, 0.62f, 0.85f); // #409ED9
        [SerializeField] Color wall = new Color(0.72f, 0.69f, 0.64f);
        [SerializeField] Color noData = new Color(0.5f, 0.5f, 0.5f);

        // Growth view (district.json blocks.growthClass). Orange and gold mark change, so they
        // stand out against quiet grey; open land is a darker khaki, distinct by lightness too.
        public static readonly Color GrowthNew = new Color(0.92f, 0.41f, 0.20f);     // #EB6834
        public static readonly Color GrowthDenser = new Color(0.95f, 0.76f, 0.31f);  // #F2C14E
        public static readonly Color GrowthStable = new Color(0.45f, 0.48f, 0.54f);  // #737A8A
        public static readonly Color GrowthOpen = new Color(0.63f, 0.56f, 0.42f);    // #A08F6C

        // Data-confidence view (analysis quality.py): blue / amber / red, so "high" is never read
        // as the green the app uses for cooling.
        public static readonly Color ConfidenceHigh = new Color(0.37f, 0.65f, 0.86f);   // #5EA6DB
        public static readonly Color ConfidenceMedium = new Color(0.95f, 0.72f, 0.29f); // #F2B84A
        public static readonly Color ConfidenceLow = new Color(0.90f, 0.33f, 0.29f);    // #E6544A

        // Built in code, not serialized: a serialized Gradient is initialised by Unity to plain
        // white, which silently turned the whole heat view white.
        Gradient riskRamp;
        Gradient[] heatRamps;

        public Material BuildingMaterial => buildingMaterial;   // also draws Plan Review's compound
        public DistrictData Data { get; private set; }
        public InterventionModel Model { get; private set; }
        public ViewMode Mode { get; private set; } = ViewMode.Heat;
        public HeatPalette Palette { get; private set; } = HeatPalette.Report;
        public float HeatMin { get; private set; }
        public float HeatMax { get; private set; }

        // Hottest days (app v1.5): the Surface heat view shows each block's 95th percentile of the
        // clear summer scenes instead of the median. Heat exposure and every plan number stay on
        // the median; painted measures still cool the shown value by the same amount.
        public bool HotDays { get; private set; }
        public float HeatReference => Night ? Data.nightHeat.typicalC : DayReference;
        public float DayReference => (Scene >= 0 ? _sceneReference : HotDays ? _hotReference : Data.model.heatReferenceC) + Model.ClimateShiftC;
        float _hotReference, _medMin, _medMax, _hotMin, _hotMax;

        public void SetHotDays(bool on)
        {
            on &= Data.HasHotDays;
            if (on != HotDays || Scene >= 0 || Night) StartFade();
            Night = false;
            Scene = -1;   // the median or hottest days replace a single scene (v1.12)
            HotDays = on;
            HeatMin = on ? _hotMin : _medMin;
            HeatMax = on ? _hotMax : _medMax;
            Refresh();
        }

        // Block filter (Tools, app v1.5): blocks not kept are drawn dark in every view. Null keeps all.
        bool[] _keep;
        public bool Filtered => _keep != null;
        public bool Kept(int block) => _keep == null || _keep[block];
        static readonly Color DimColor = new Color(0.10f, 0.11f, 0.14f);
        static Color Dim(Color c) => Color.Lerp(c, DimColor, 0.78f);

        public void SetFilter(bool[] keep)
        {
            _keep = keep;
            Refresh();
        }

        // The temperature the Surface heat view shows for a block, plan included.
        // A single scene (v1.12) is NaN where that scene was cloudy. The 2045 shift applies to all three.
        public float ShownLst(int block) => Night ? NightLst(block) : DayLst(block);

        public float DayLst(int block) =>
            Scene >= 0 ? Data.SceneLst(Scene, block) + Model.ClimateShiftC + Model.DeltaLst(block)
            : HotDays ? Data.blocks.lstP95C[block] + Model.ClimateShiftC + Model.DeltaLst(block) : Model.Lst(block);
        public float RiskMax { get; private set; }  // Person-degrees at the top of the risk scale.

        public event Action Loaded;

        BuildingMesh _buildings;
        Texture2D _groundTex;

        // Switching view or colour scheme cross-fades the old colours into the new ones;
        // painting updates instantly (it already changes gradually).
        public const float FadeSeconds = 0.4f;
        public bool Fading => _fade < 1f;
        float _fade = 1f;
        Color32[] _groundFrom, _groundTo, _groundShown, _buildFrom, _buildTo;

        void Awake()
        {
            heatRamps = new[] { ReportRamp(), InfernoRamp(), WarmRamp() };
            riskRamp = DefaultRiskRamp();
            // The city chosen on the globe, or Cairo (the scene's own data) when none was chosen.
            Data = DistrictData.FromJson(CityCatalog.SelectedJson ?? districtJson.text);
            Model = new InterventionModel(Data);
            Model.Changed += Refresh;
            ComputeHeatRange();
            ComputeRiskRange();
            BuildGround();
            BuildBuildings();
            gameObject.AddComponent<TreeLayer>().Init(this, buildingMaterial);
            gameObject.AddComponent<ResidentLayer>().Init(this, buildingMaterial);
            Refresh();
            Loaded?.Invoke();
        }

        public void SetMode(ViewMode mode)
        {
            if (mode != Mode) StartFade();
            Mode = mode;
            ApplySun();
            Refresh();
        }

        public void SetPalette(HeatPalette palette)
        {
            if (palette != Palette) StartFade();
            Palette = palette;
            Refresh();
        }

        // Fade from whatever is on screen now (even mid-fade) to the next Refresh's colours.
        void StartFade()
        {
            if (_groundShown == null) return;
            _groundFrom = (Color32[])_groundShown.Clone();
            _buildFrom = (Color32[])_buildings.Colors.Clone();
            _fade = 0f;
        }

        void Update()
        {
            if (!Fading) return;
            _fade = Mathf.Min(1f, _fade + Time.deltaTime / FadeSeconds);
            Show();
        }

        // Materials-view colours for the legend, in the order the legend shows them.
        public System.Collections.Generic.IEnumerable<(string label, Color color)> MaterialLegend()
        {
            if (Model.UsesEnmap)
            {
                yield return (L.T("Vegetation"), vegetation);
                yield return (L.T("Asphalt / paved"), darkSurface);
                yield return (L.T("Pale roof (concrete, light paint)"), brightSurface);
                yield return (L.T("Dusty roof"), DustyRoof);
                yield return (L.T("Sand / bare ground"), soil);
                yield return (L.T("Shade (shadow, material unseen)"), Shade);
                yield return (L.T("Cool roof, coated (your plan)"), coolRoof);
                yield return (L.T("Cool pavement, coated (your plan)"), coolPavement);
                yield break;
            }
            yield return (L.T("Vegetation"), vegetation);
            yield return (L.T("Dark surface: asphalt, dark roofs"), darkSurface);
            yield return (L.T("Pale surface: concrete, pale roofs"), brightSurface);
            yield return (L.T("Bare soil / sand"), soil);
            yield return (L.T("Cool roof, coated (your plan)"), coolRoof);
            yield return (L.T("Cool pavement, coated (your plan)"), coolPavement);
        }

        // Growth-view colours for the legend, in the order the legend shows them.
        public System.Collections.Generic.IEnumerable<(string label, Color color)> GrowthLegend()
        {
            var g = Data.growth;
            int first = g?.firstYear ?? 2016, last = g?.lastYear ?? 2023;
            yield return (L.F($"New built-up since {first}"), GrowthNew);
            yield return (L.F($"Denser since {first} (+{(g?.denserMin ?? 0.05f) * 100f:0} pts building cover)"), GrowthDenser);
            yield return (L.F($"Built up before {first}, little change"), GrowthStable);
            yield return (L.F($"Still open land in {last}"), GrowthOpen);
        }

        public System.Collections.Generic.IEnumerable<(string label, Color color)> ConfidenceLegend()
        {
            yield return (L.T("High: footprints, heights and residents measured"), ConfidenceHigh);
            yield return (L.T("Medium: some inputs estimated"), ConfidenceMedium);
            yield return (L.T("Low: footprints missing or heights guessed"), ConfidenceLow);
        }

        public Color BlockConfidenceColor(int block)
        {
            if (ConfidenceLayer == ConfidenceLayer.Sensors && Data.HasAgreement) return AgreementColor(block);
            if (!Data.HasQuality) return noData;
            return Data.blocks.confidence[block] switch
            {
                2 => ConfidenceHigh,
                1 => ConfidenceMedium,
                _ => ConfidenceLow,
            };
        }

        public Color BlockGrowthColor(int block)
        {
            if (!Data.HasGrowth) return noData;
            return Data.blocks.growthClass[block] switch
            {
                3 => GrowthNew,
                2 => GrowthDenser,
                1 => GrowthStable,
                0 => GrowthOpen,
                _ => noData,
            };
        }

        public Color HeatColor(float lst)
        {
            var ramp = heatRamps[(int)Palette];
            if (Palette != HeatPalette.Report)
                return ramp.Evaluate(Mathf.InverseLerp(HeatMin, HeatMax, lst));
            // Report: the light-grey middle sits exactly on the typical urban block, so blue means
            // "cooler than typical" and orange "hotter" (the blocks that carry heat risk). The
            // wider side of the range sets the scale, so both sides use the same degrees per colour step.
            float reference = HeatReference;
            float span = Mathf.Max(0.1f, Mathf.Max(reference - HeatMin, HeatMax - reference));
            return ramp.Evaluate(Mathf.Clamp01(0.5f + (lst - reference) / (2f * span)));
        }

        // Heat-risk view: zero-risk and unpopulated blocks get quiet, distinct greys so the
        // orange-to-purple hotspots stand out (a near-white zero washed the whole district out).
        public static readonly Color NoExcessHeat = new Color(0.42f, 0.48f, 0.58f);
        public static readonly Color NoResidents = new Color(0.27f, 0.29f, 0.34f);
        const float MinResidents = 1f;

        public Color RiskColor(float exposure) => riskRamp.Evaluate(Mathf.Clamp01(exposure / RiskMax));

        public Color BlockRiskColor(int block)
        {
            if (!Model.IsValid(block)) return noData;
            if (Model.Residents(block) < MinResidents) return NoResidents;
            float e = Model.Exposure(block);
            if (e <= 0f) return NoExcessHeat;
            return Classing == RiskClassing.Smooth ? RiskColor(e) : ClassColor(RiskClass(e));
        }

        // ---------- heat-risk classes (app v1.5) ----------
        // Smooth (default): a continuous ramp. Fixed: five steps with plain words, the same breaks
        // in every city so a "high" block means the same in Cairo and Riyadh. Equal count: five
        // groups with the same number of blocks each (quintiles of today's exposure), so every
        // colour is used. Breaks are fixed to today, so painting moves blocks down the classes.
        public RiskClassing Classing { get; private set; } = RiskClassing.Smooth;
        public static readonly float[] FixedRiskBreaks = { 10f, 50f, 100f, 200f };
        public static readonly string[] RiskClassNames = { "Low", "Moderate", "High", "Very high", "Extreme" };
        float[] _equalBreaks;

        public void SetRiskClassing(RiskClassing c)
        {
            if (c != Classing) StartFade();
            Classing = c;
            Refresh();
        }

        public float[] RiskBreaks => Classing == RiskClassing.EqualCount ? EqualCountBreaks() : FixedRiskBreaks;

        float[] EqualCountBreaks()
        {
            if (_equalBreaks != null) return _equalBreaks;
            var values = new List<float>();
            for (int i = 0; i < Data.BlockCount; i++)
            {
                float e = Model.IsValid(i) && Model.Residents(i) >= MinResidents ? Model.Exposure(i, false) : 0f;
                if (e > 0f) values.Add(e);
            }
            values.Sort();
            _equalBreaks = new float[4];
            for (int k = 0; k < 4; k++)
                _equalBreaks[k] = values.Count == 0 ? (k + 1) * 10f : values[Mathf.Clamp((int)((k + 1) / 5f * values.Count), 0, values.Count - 1)];
            return _equalBreaks;
        }

        // 0..4 for an exposure above zero.
        public int RiskClass(float exposure)
        {
            var br = RiskBreaks;
            int k = 0;
            while (k < br.Length && exposure >= br[k]) k++;
            return k;
        }

        // Five steps along the same peach-to-purple ramp as the smooth view.
        public Color ClassColor(int k) => riskRamp.Evaluate(new[] { 0.02f, 0.3f, 0.55f, 0.78f, 1f }[Mathf.Clamp(k, 0, 4)]);

        public IEnumerable<(string label, Color color)> RiskClassLegend()
        {
            var br = RiskBreaks;
            for (int k = 0; k < 5; k++)
            {
                string range = k == 0 ? L.F($"under {br[0]:N0}") : k == 4 ? L.F($"{br[3]:N0} or more") : $"{br[k - 1]:N0}–{br[k]:N0}";
                yield return (L.F($"{L.T(RiskClassNames[k])}: {range} person·°C"), ClassColor(k));
            }
        }

        void ComputeRiskRange()
        {
            var values = new System.Collections.Generic.List<float>();
            for (int i = 0; i < Data.BlockCount; i++)
            {
                float e = Model.Exposure(i, withInterventions: false);
                if (e > 0f) values.Add(e);
            }
            values.Sort();
            // Fixed to the baseline, so the colours visibly drop as interventions are painted.
            RiskMax = values.Count == 0 ? 1f : Mathf.Max(1f, values[(int)(0.98f * (values.Count - 1))]);
        }

        void ComputeHeatRange()
        {
            var values = new System.Collections.Generic.List<float>();
            for (int i = 0; i < Data.BlockCount; i++)
                if (Model.IsValid(i)) values.Add(Data.blocks.lstC[i]);
            values.Sort();
            if (values.Count == 0) { HeatMin = 30f; HeatMax = 50f; return; }
            // 2nd-98th percentile so a few outliers don't wash out the map.
            HeatMin = _medMin = values[(int)(0.02f * (values.Count - 1))];
            HeatMax = _medMax = values[(int)(0.98f * (values.Count - 1))];
            if (!Data.HasHotDays) return;
            var hot = new System.Collections.Generic.List<float>();
            for (int i = 0; i < Data.BlockCount; i++)
                if (Model.IsValid(i) && Data.blocks.lstP95C[i] > -100f) hot.Add(Data.blocks.lstP95C[i]);
            hot.Sort();
            if (hot.Count == 0) return;
            _hotMin = hot[(int)(0.02f * (hot.Count - 1))];
            _hotMax = hot[(int)(0.98f * (hot.Count - 1))];
            _hotReference = hot[(hot.Count - 1) / 2];   // the typical block on hottest days
        }

        void BuildGround()
        {
            _groundTex = new Texture2D(Data.cols, Data.rows, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point, // Hard block edges: one pixel = one block, no fake detail.
                wrapMode = TextureWrapMode.Clamp,
            };
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "Ground";
            ground.transform.SetParent(transform, false);
            float w = Data.cols * Data.blockSize, d = Data.rows * Data.blockSize;
            ground.transform.localPosition = new Vector3(w / 2f, 0f, d / 2f);
            ground.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ground.transform.localScale = new Vector3(w, d, 1f);
            var mat = new Material(groundMaterial);
            mat.mainTexture = _groundTex;
            ground.GetComponent<MeshRenderer>().sharedMaterial = mat;
            _groundMat = mat;
            SetPhotoTexture(_photo);
            SetPhotoGround(PhotoGround);
            // Keep the MeshCollider: the brush raycasts against the ground.
        }

        void BuildBuildings()
        {
            _buildings = BuildingMeshBuilder.Build(Data.buildings);
            var go = new GameObject("Buildings", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = _buildings.Mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = buildingMaterial;
        }

        // ---------- before/after swipe (SwipeView) ----------
        // While the swipe is on, every Refresh also colours the district as the left side sees it
        // (today, or a saved plan): a second ground texture and a second building colour in uv3.
        // The shaders show those left of the divider (Swipe.hlsl).

        public bool SwipeOn { get; private set; }
        public InterventionModel.Snapshot SwipeLeft { get; private set; }   // null = today
        Material _groundMat;

        // ---------- satellite photo under the blocks (v1.6) ----------
        public bool PhotoGround { get; private set; }
        public bool HasPhoto => _photo != null;
        Texture2D _photo;

        public void SetPhotoTexture(Texture2D photo)
        {
            _photo = photo;
            if (_groundMat != null) _groundMat.SetTexture("_PhotoMap", photo != null ? photo : Texture2D.whiteTexture);
            if (photo == null) SetPhotoGround(false);
        }

        public void SetPhotoGround(bool on)
        {
            PhotoGround = on && _photo != null;
            if (_groundMat != null) _groundMat.SetFloat("_PhotoMix", PhotoGround ? 1f : 0f);
        }
        Texture2D _leftTex;
        Color32[] _groundLeft, _buildLeft;
        readonly List<Vector4> _leftUv = new List<Vector4>();

        public void SetSwipe(bool on, InterventionModel.Snapshot left)
        {
            SwipeOn = on;
            SwipeLeft = left;
            Refresh();
        }

        // The colours of the left side: the same view, as if the left plan were applied.
        void RefreshLeft()
        {
            _groundLeft ??= new Color32[Data.BlockCount];
            _buildLeft ??= new Color32[_buildings.Colors.Length];
            Model.With(SwipeLeft ?? Model.Empty(), () =>
            {
                for (int i = 0; i < Data.BlockCount; i++) _groundLeft[i] = GroundColor(i);
                ColourBuildings(_buildLeft);
                return 0;
            });
            if (_leftTex == null)
            {
                _leftTex = new Texture2D(Data.cols, Data.rows, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                };
                _groundMat.SetTexture("_LeftMap", _leftTex);
            }
            _leftTex.SetPixels32(_groundLeft);
            _leftTex.Apply(false);
            _leftUv.Clear();
            foreach (var c in _buildLeft) _leftUv.Add(new Vector4(c.r / 255f, c.g / 255f, c.b / 255f, 1f));
            _buildings.Mesh.SetUVs(3, _leftUv);
        }

        // Left side colour of a block's ground (self-test).
        public Color32 LeftGroundColor(int block) => _groundLeft != null ? _groundLeft[block] : default;
        public Color32 GroundShown(int block) => _groundTo[block];

        void Refresh()
        {
            _groundTo ??= new Color32[Data.BlockCount];
            for (int i = 0; i < Data.BlockCount; i++) _groundTo[i] = Kept(i) ? GroundColor(i) : Dim(GroundColor(i));
            ColourBuildings(_buildTo ??= new Color32[_buildings.Colors.Length]);
            if (SwipeOn) RefreshLeft();
            Show();
        }

        void ColourBuildings(Color32[] colors)
        {
            var b = Data.buildings;
            for (int i = 0; i < b.count; i++)
            {
                int block = b.blockIndex[i];
                Color roof, walls;
                if (Mode == ViewMode.Heat)
                {
                    float shown = Model.IsValid(block) ? ShownLst(block) : float.NaN;
                    roof = float.IsNaN(shown) ? noData : HeatColor(shown);
                    walls = roof * 0.85f;
                }
                else if (Mode == ViewMode.Risk)
                {
                    roof = BlockRiskColor(block);
                    walls = roof * 0.85f;
                }
                else if (Mode == ViewMode.Growth)
                {
                    roof = BlockGrowthColor(block);
                    walls = roof * 0.85f;
                }
                else if (Mode == ViewMode.Confidence)
                {
                    roof = BlockConfidenceColor(block);
                    walls = roof * 0.85f;
                }
                else if (MaterialLayer != MaterialLayer.Materials)
                {
                    // Land cover, canopy, shade (v1.12): roofs take their block's colour, so the
                    // map reads as one layer; shade by hour keeps neutral roofs, lit by the hour's sun.
                    roof = Model.IsValid(block) && MaterialLayer != MaterialLayer.Shade ? LayerGround(block) : wall;
                    walls = roof * 0.85f;
                }
                else
                {
                    // Block-level statement: roofs in this block are X% dark (Sentinel-2) or dusty
                    // (EnMAP). Not per-roof truth.
                    roof = Color.Lerp(brightSurface, Model.UsesEnmap ? DustyRoof : darkSurface,
                                      Model.DarkRoofShareOfRoofs(block));
                    roof = Color.Lerp(roof, coolRoof, Model.Share(Intervention.CoolRoof, block));
                    walls = wall;
                }
                if (_keep != null && !_keep[block]) { roof = Dim(roof); walls = Dim(walls); }
                Fill(colors, _buildings.RoofStart[i], _buildings.RoofCount[i], roof);
                Fill(colors, _buildings.WallStart[i], _buildings.WallCount[i], walls);
            }
        }

        // Upload the target colours, blended with the previous view's while a fade runs.
        void Show()
        {
            _groundShown ??= new Color32[Data.BlockCount];
            if (Fading)
            {
                float t = Mathf.SmoothStep(0f, 1f, _fade);
                for (int i = 0; i < _groundTo.Length; i++) _groundShown[i] = Color32.Lerp(_groundFrom[i], _groundTo[i], t);
                var shown = _buildings.Colors;
                for (int i = 0; i < _buildTo.Length; i++) shown[i] = Color32.Lerp(_buildFrom[i], _buildTo[i], t);
            }
            else
            {
                Array.Copy(_groundTo, _groundShown, _groundTo.Length);
                Array.Copy(_buildTo, _buildings.Colors, _buildTo.Length);
            }
            _groundTex.SetPixels32(_groundShown);
            _groundTex.Apply(false);
            _buildings.Mesh.SetColors(_buildings.Colors);
        }

        Color GroundColor(int i)
        {
            // Growth comes from building data, not temperature, so it ignores the LST mask.
            if (Mode == ViewMode.Growth) return BlockGrowthColor(i);
            // Confidence is about the inputs, so it also covers blocks without a temperature.
            if (Mode == ViewMode.Confidence) return BlockConfidenceColor(i);
            if (!Model.IsValid(i)) return noData;
            if (Mode == ViewMode.Heat)
            {
                float shown = ShownLst(i);
                return float.IsNaN(shown) ? noData : HeatColor(shown);
            }
            if (Mode == ViewMode.Risk) return BlockRiskColor(i);
            if (MaterialLayer != MaterialLayer.Materials) return LayerGround(i);

            if (Model.UsesEnmap) return EnmapGroundColor(i);
            var bl = Data.blocks;
            float ground = Mathf.Max(1e-4f, 1f - bl.roofFrac[i]);
            float planted = Model.TreePlantedFrac(i), coated = Model.PavementCoatedFrac(i);
            float greened = Model.ParkGreenedFrac(i);
            float veg = Mathf.Clamp01((bl.vegFrac[i] + planted + greened) / ground);
            float dark = Mathf.Clamp01((bl.darkGroundFrac[i] - planted - coated) / ground);
            float paved = Mathf.Clamp01(coated / ground);
            float sand = Mathf.Clamp01((bl.soilFrac[i] - greened) / ground);
            // Mix the ground shares; bright paved ground fills whatever share is left.
            float bright = Mathf.Max(0f, 1f - veg - dark - paved - sand);
            var c = brightSurface * bright + darkSurface * dark + coolPavement * paved + soil * sand + vegetation * veg;
            c.a = 1f;
            return c;
        }

        // EnMAP: the block's whole mix as the satellite sees it (roofs included, as the fractions
        // are not split by footprints), with the plan's trees, parks and coatings applied.
        Color EnmapGroundColor(int i)
        {
            var bl = Data.blocks;
            float planted = Model.TreePlantedFrac(i), coated = Model.PavementCoatedFrac(i);
            float greened = Model.ParkGreenedFrac(i);
            float veg = bl.enmapVegetation[i] + planted + greened;
            float asphalt = Mathf.Max(0f, bl.enmapAsphalt[i] - planted - coated);
            float sand = Mathf.Max(0f, bl.enmapSand[i] - greened);
            float pale = bl.enmapPaleRoof[i], dusty = bl.enmapDustyRoof[i], shade = bl.enmapShade[i];
            float sum = Mathf.Max(1e-4f, veg + asphalt + coated + sand + pale + dusty + shade);
            var c = (vegetation * veg + darkSurface * asphalt + coolPavement * coated + soil * sand
                     + brightSurface * pale + DustyRoof * dusty + Shade * shade) / sum;
            c.a = 1f;
            return c;
        }

        static void Fill(Color32[] colors, int start, int count, Color c)
        {
            Color32 c32 = c;
            for (int k = start; k < start + count; k++) colors[k] = c32;
        }

        static Gradient DefaultRiskRamp()
        {
            // Light peach (a little excess heat) -> orange -> deep purple (most person-degrees).
            // Zero risk is not on this ramp (see BlockRiskColor). Distinct from the temperature
            // ramp so the two views are never confused.
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.99f, 0.85f, 0.62f), 0f),
                    new GradientColorKey(new Color(0.98f, 0.60f, 0.26f), 0.35f),
                    new GradientColorKey(new Color(0.80f, 0.20f, 0.30f), 0.7f),
                    new GradientColorKey(new Color(0.33f, 0.07f, 0.40f), 1f),
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }

        static Gradient Ramp(params (Color color, float at)[] keys)
        {
            var g = new Gradient();
            var colorKeys = new GradientColorKey[keys.Length];
            for (int k = 0; k < keys.Length; k++) colorKeys[k] = new GradientColorKey(keys[k].color, keys[k].at);
            g.SetKeys(colorKeys, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }

        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        // Same colours as the methodology report: diverging, neutral light grey in the middle.
        static Gradient ReportRamp() => Ramp((Hex(0x174A8B), 0f), (Hex(0x2A78D6), 0.25f), (Hex(0xF0EFEC), 0.5f),
                                             (Hex(0xEB6834), 0.75f), (Hex(0x9C3A14), 1f));

        // Matplotlib's "inferno", as in the Landsat maps of the analysis notebooks.
        static Gradient InfernoRamp() => Ramp((Hex(0x000004), 0f), (Hex(0x420A68), 0.2f), (Hex(0x932667), 0.45f),
                                              (Hex(0xDD513A), 0.7f), (Hex(0xFCA50A), 0.88f), (Hex(0xFCFFA4), 1f));

        // ColorBrewer "YlOrRd": warm only, pale yellow to dark red.
        static Gradient WarmRamp() => Ramp((Hex(0xFFFFB2), 0f), (Hex(0xFECC5C), 0.25f), (Hex(0xFD8D3C), 0.5f),
                                           (Hex(0xF03B20), 0.75f), (Hex(0xBD0026), 1f));
    }
}
