using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // App v1.12: option rows on the colour key for the new layers, built like the DAYS row.
    //   Surface heat: TIME (morning / night), SCENE (step or play the clear summer scenes) and SUMMERS (today / ~2045).
    //   Heat risk:    SUMMERS.
    //   Materials:    LAYER (materials / Tanager / land cover / tree canopy / shade) and HOUR (shade).
    //   Data confidence: CHECK (inputs / do the three satellites agree).
    // A short note under the keys gives each layer's source and its district numbers.
    public partial class DistrictUI
    {
        public const string SceneRow = "LegendScene", ClimateRow = "LegendClimate", LayerRow = "LegendLayer", LayerRow2 = "LegendLayer2",
                            HourRow = "LegendHour", CheckRow = "LegendCheck", LayerNote = "LegendLayerNote",
                            LayerKeys = "LayerKeys", ScenePrev = "Scene_Prev", ScenePlay = "Scene_Play",
                            SceneNext = "Scene_Next", HourPrev = "Hour_Prev", HourPlay = "Hour_Play", HourNext = "Hour_Next",
                            ClimateTodayButton = "Climate_Today", ClimateFutureButton = "Climate_2045",
                            TimeRow = "LegendTime", TimeDayButton = "Time_Day", TimeNightButton = "Time_Night",
                            LayerButtonPrefix = "Layer_", CheckButtonPrefix = "Check_";
        public const float SceneSeconds = 0.8f, HourSeconds = 1.0f;

        GameObject _sceneRow, _climateRow, _layerRow, _layerRow2, _hourRow, _checkRow, _layerKeys;
        TextMeshProUGUI _layerNote, _scenePlayLabel, _hourPlayLabel;
        Button _climateToday, _climateFuture;
        readonly Dictionary<MaterialLayer, Button> _layerButtons = new Dictionary<MaterialLayer, Button>();
        readonly Dictionary<ConfidenceLayer, Button> _checkButtons = new Dictionary<ConfidenceLayer, Button>();
        int _shownScene = -2, _shownHour = -2;
        MaterialLayer _shownLayer = (MaterialLayer)(-1);
        ConfidenceLayer _shownCheck = (ConfidenceLayer)(-1);
        bool _shownFuture, _shownNight;
        GameObject _timeRow;
        Button _timeDay, _timeNight;
        public bool PlayingScenes { get; private set; }
        public bool PlayingHours { get; private set; }
        float _playClock;

        // A row like the colour-scheme row: a label and one button per option (cloned as needed).
        GameObject OptionRow(string name, string label, int sibling, params (string id, string text, Action act)[] options)
        {
            var row = Instantiate(_legendPalettes, _legendPalettes.transform.parent);
            row.name = name;
            row.transform.SetSiblingIndex(sibling);
            row.GetComponentsInChildren<TextMeshProUGUI>(true).First(t => t.name == "PaletteLabel").text = label;
            var buttons = row.GetComponentsInChildren<Button>(true).ToList();
            while (buttons.Count < options.Length)
                buttons.Add(Instantiate(buttons[buttons.Count - 1], buttons[0].transform.parent));
            for (int k = 0; k < buttons.Count; k++)
            {
                if (k >= options.Length) { DestroyImmediate(buttons[k].gameObject); continue; }
                var (id, text, act) = options[k];
                var b = buttons[k];
                b.name = id;
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => act());
                var t = b.GetComponentInChildren<TextMeshProUGUI>();
                t.text = text;
                t.enableAutoSizing = true;
                t.fontSizeMin = 8;
                t.fontSizeMax = t.fontSize;
            }
            row.SetActive(false);
            return row;
        }

        static Button ButtonIn(GameObject row, string id) => row.GetComponentsInChildren<Button>(true).First(b => b.name == id);

        void BuildLayerRows()
        {
            var d = district.Data;
            int after = _daysRow != null ? _daysRow.transform.GetSiblingIndex() + 1 : _legendPalettes.transform.GetSiblingIndex() + 1;
            if (d.HasNight)
            {
                _timeRow = OptionRow(TimeRow, L.T("TIME"), _legendPalettes.transform.GetSiblingIndex() + 1,
                    (TimeDayButton, L.T("Morning 10:30"), () => district.SetNight(false)),
                    (TimeNightButton, L.T("Night"), () => district.SetNight(true)));
                _timeDay = ButtonIn(_timeRow, TimeDayButton);
                _timeNight = ButtonIn(_timeRow, TimeNightButton);
                after++;
            }
            if (d.HasScenes)
            {
                _sceneRow = OptionRow(SceneRow, L.T("SCENE"), after,
                    (ScenePrev, "◀", () => { PlayingScenes = false; district.StepScene(-1); }),
                    (ScenePlay, L.T("▶ Play"), () => { PlayingScenes = !PlayingScenes; _playClock = 0f; }),
                    (SceneNext, "▶", () => { PlayingScenes = false; district.StepScene(1); }));
                _scenePlayLabel = ButtonIn(_sceneRow, ScenePlay).GetComponentInChildren<TextMeshProUGUI>();
                after++;
            }
            if (d.HasClimate)
            {
                var c = d.climate2050;
                _climateRow = OptionRow(ClimateRow, L.T("SUMMERS"), after,
                    (ClimateTodayButton, L.T("Today"), () => district.Model.ClimateShiftC = 0f),
                    (ClimateFutureButton, L.F($"~2045 +{c.deltaC:0.0} °C"), () => district.Model.ClimateShiftC = c.deltaC));
                _climateToday = ButtonIn(_climateRow, ClimateTodayButton);
                _climateFuture = ButtonIn(_climateRow, ClimateFutureButton);
                after++;
            }
            var layers = new[] { (MaterialLayer.Materials, L.T("Materials")), (MaterialLayer.Tanager, "Tanager"), (MaterialLayer.LandCover, L.T("Land cover")),
                                 (MaterialLayer.Canopy, L.T("Tree canopy")), (MaterialLayer.Shade, L.T("Shade")) }
                .Where(l => district.HasMaterialLayer(l.Item1)).ToArray();
            if (layers.Length > 1)
            {
                GameObject Row(string name, string label, (MaterialLayer, string)[] shown)
                {
                    var row = OptionRow(name, label, after++,
                        shown.Select(l => (LayerButtonPrefix + l.Item1, l.Item2, (Action)(() => district.SetMaterialLayer(l.Item1)))).ToArray());
                    foreach (var (l, _) in shown) _layerButtons[l] = ButtonIn(row, LayerButtonPrefix + l);
                    return row;
                }
                // Five names do not fit one row: the two materials maps first, the other layers below.
                int first = layers.Length > 4 ? 2 : layers.Length;
                _layerRow = Row(LayerRow, L.T("LAYER"), layers.Take(first).ToArray());
                if (first < layers.Length) _layerRow2 = Row(LayerRow2, "", layers.Skip(first).ToArray());
            }
            if (d.HasShade)
            {
                _hourRow = OptionRow(HourRow, L.T("HOUR"), after,
                    (HourPrev, "◀", () => { PlayingHours = false; district.SetShadeHour(district.ShadeHourIndex - 1); }),
                    (HourPlay, L.T("▶ Play"), () => { PlayingHours = !PlayingHours; _playClock = 0f; }),
                    (HourNext, "▶", () => { PlayingHours = false; district.SetShadeHour(district.ShadeHourIndex + 1); }));
                _hourPlayLabel = ButtonIn(_hourRow, HourPlay).GetComponentInChildren<TextMeshProUGUI>();
                after++;
            }
            if (d.HasAgreement)
            {
                _checkRow = OptionRow(CheckRow, L.T("CHECK"), after,
                    (CheckButtonPrefix + ConfidenceLayer.Inputs, L.T("Inputs"), () => district.SetConfidenceLayer(ConfidenceLayer.Inputs)),
                    (CheckButtonPrefix + ConfidenceLayer.Sensors, L.T("3 satellites agree?"), () => district.SetConfidenceLayer(ConfidenceLayer.Sensors)));
                foreach (ConfidenceLayer l in Enum.GetValues(typeof(ConfidenceLayer)))
                    _checkButtons[l] = ButtonIn(_checkRow, CheckButtonPrefix + l);
            }
            var note = new GameObject(LayerNote, typeof(RectTransform), typeof(TextMeshProUGUI));
            note.transform.SetParent(_legendSwatches.transform.parent, false);
            _layerNote = note.GetComponent<TextMeshProUGUI>();
            _layerNote.font = _legendTitle.font;
            _layerNote.fontSize = 11;
            _layerNote.color = HudStyle.Muted;
            _layerNote.richText = true;
            _layerNote.enableWordWrapping = true;
            _layerNote.raycastTarget = false;
            note.SetActive(false);
        }

        // Polled from Update: state can change from buttons, keys, the self-test or present mode.
        void UpdateLayers()
        {
            if (PlayingScenes && district.Mode == ViewMode.Heat && district.Scene >= 0)
            {
                _playClock += Time.unscaledDeltaTime;
                if (_playClock >= SceneSeconds) { _playClock = 0f; district.StepScene(1); }
            }
            else PlayingScenes = false;
            if (PlayingHours && district.ShadeSunActive)
            {
                _playClock += Time.unscaledDeltaTime;
                if (_playClock >= HourSeconds) { _playClock = 0f; district.SetShadeHour(district.ShadeHourIndex + 1); }
            }
            else PlayingHours = false;
            if (_scenePlayLabel != null) _scenePlayLabel.text = PlayingScenes ? L.T("❚❚ Pause") : L.T("▶ Play");
            if (_hourPlayLabel != null) _hourPlayLabel.text = PlayingHours ? L.T("❚❚ Pause") : L.T("▶ Play");
            if (district.Scene != _shownScene || district.MaterialLayer != _shownLayer || district.ShadeHourIndex != _shownHour ||
                district.ConfidenceLayer != _shownCheck || district.Model.Future != _shownFuture ||
                district.Night != _shownNight)
            {
                if (district.Scene != _shownScene) ShowDays();
                ShowLegend(district.Mode);
            }
        }

        // Visibility, highlights, keys and the note for the shown view (called from ShowLegend).
        void ShowLayerRows(ViewMode mode)
        {
            if (_layerNote == null) return;
            _shownScene = district.Scene;
            _shownLayer = district.MaterialLayer;
            _shownHour = district.ShadeHourIndex;
            _shownCheck = district.ConfidenceLayer;
            _shownFuture = district.Model.Future;
            _shownNight = district.Night;
            if (_timeRow != null)
            {
                _timeRow.SetActive(mode == ViewMode.Heat);
                Highlight(_timeDay, !district.Night);
                Highlight(_timeNight, district.Night);
            }
            if (_sceneRow != null) _sceneRow.SetActive(mode == ViewMode.Heat && district.Scene >= 0);
            if (_climateRow != null)
            {
                _climateRow.SetActive(mode == ViewMode.Heat && !district.Night || mode == ViewMode.Risk);
                Highlight(_climateToday, !district.Model.Future);
                Highlight(_climateFuture, district.Model.Future);
            }
            if (_layerRow != null) _layerRow.SetActive(mode == ViewMode.Materials);
            if (_layerRow2 != null) _layerRow2.SetActive(mode == ViewMode.Materials);
            foreach (var kv in _layerButtons) Highlight(kv.Value, kv.Key == district.MaterialLayer);
            if (_hourRow != null) _hourRow.SetActive(mode == ViewMode.Materials && district.MaterialLayer == MaterialLayer.Shade);
            if (_checkRow != null) _checkRow.SetActive(mode == ViewMode.Confidence);
            foreach (var kv in _checkButtons) Highlight(kv.Value, kv.Key == district.ConfidenceLayer);

            if (_layerKeys != null) DestroyImmediate(_layerKeys);
            var keys = district.LayerLegend().ToArray();
            if (keys.Length > 0)
                _layerKeys = BuildKeys(LayerKeys, _legendScale.transform.GetSiblingIndex() + 1, keys);
            string note = LayerNoteText(mode);
            _layerNote.gameObject.SetActive(note.Length > 0);
            _layerNote.text = note;
            _layerNote.transform.SetSiblingIndex(_legendScale.transform.GetSiblingIndex() + (keys.Length > 0 ? 2 : 1));
        }

        public string LayerNoteText(ViewMode mode)
        {
            var d = district.Data;
            if (mode == ViewMode.Heat && district.Night)
            {
                var n = d.nightHeat;
                string y0 = n.dates[0].Substring(0, 4), y1 = n.dates[n.nights - 1].Substring(0, 4);
                return L.F($"<color=#E6F1FF>NASA ECOSTRESS, {n.nights} clear summer nights</color> ({y0}–{y1}, 70 m).") + " " +
                       L.F($"{L.Place(d.name)}'s middle block is {n.typicalC:0.0} °C at night and {n.typicalDayC:0.0} °C at 10:30.") + " " +
                       L.F($"{n.sharedHottest:P0} of the warmest third at night is also the hottest third by day; {n.nightOnlyBlocks} blocks ({n.nightOnlyResidents:N0} residents) stand out only at night.") + "\n" +
                       L.F($"<color=#FFB547>Blocks differ by only about {n.spreadC:0.0} °C: read areas, not single blocks.</color>") + " " +
                       L.T("Surface, not air.") + " " +
                       L.T("Plans and summers ~2045 are not shown here: their numbers are for the morning.");
            }
            if ((mode == ViewMode.Heat || mode == ViewMode.Risk) && district.Model.Future)
            {
                var c = d.climate2050;
                return L.F($"<color=#FFB547>Summers around 2045 ({c.futureYears[0]}–{c.futureYears[1]}):</color> {c.models.Length} CMIP6 models agree on +{c.deltaMinC:0.0} to +{c.deltaMaxC:0.0} °C in summer daily maximum air temperature (median +{c.deltaC:0.0} °C), and days as hot as today's hottest 10% rise from {c.hotDaysBase:0} to {c.hotDaysFuture:0} per summer.") + " " +
                       L.T("Every block is shifted by the median, assuming the surface warms like the air.") + " " +
                       L.F($"Heat exposure keeps today's typical temperature, so it grows from {TodayExposure():N0} to {district.Model.TotalExposure(false):N0} person·°C before any plan: most blocks now sit above today's typical block.") + " " +
                       "Open-Meteo, CC BY 4.0.";
            }
            if (mode == ViewMode.Heat && district.Scene >= 0)
            {
                var sp = d.scenePlayback;
                int cloudy = Enumerable.Range(0, d.BlockCount).Count(i => district.Model.IsValid(i) && float.IsNaN(d.SceneLst(district.Scene, i)));
                float median = sp.districtMedianC[district.Scene];
                return (cloudy > 0
                           ? L.F($"Landsat scene {district.Scene + 1} of {sp.dates.Length}, {sp.dates[district.Scene]} (~10:30): district median {median:0.0} °C; {cloudy} cloudy blocks grey.")
                           : L.F($"Landsat scene {district.Scene + 1} of {sp.dates.Length}, {sp.dates[district.Scene]} (~10:30): district median {median:0.0} °C.")) + " " +
                       L.T("Plans still cool each block by the same amount. Heat exposure stays on the median of all scenes.");
            }
            if (mode == ViewMode.Confidence && district.ConfidenceLayer == ConfidenceLayer.Sensors)
            {
                var a = d.sensorAgreement;
                float Corr(string n) { int k = Array.IndexOf(a.correlationNames, n); return k >= 0 ? a.correlations[k] : float.NaN; }
                IEnumerable<float> VegR() => a.correlationNames.Select((n, k) => (n, k)).Where(x => x.n.EndsWith("_veg")).Select(x => a.correlations[x.k]);
                float vegLo = VegR().Min(), vegHi = VegR().Max(), sandR = Corr("s2_enmap_sand");
                return L.F($"Vegetation and sand share per block from Sentinel-2, EnMAP and Landsat ({a.landsatScenes} scenes).") + " " +
                       L.F($"{a.agreeShare:P0} of blocks agree, {a.partlyShare:P0} partly, {a.disagreeShare:P0} disagree.") + " " +
                       L.F($"Vegetation agrees well (r {vegLo:0.00}–{vegHi:0.00}); sand does not (EnMAP vs Sentinel-2 r {sandR:0.00}), as the blind check also found.");
            }
            if (mode != ViewMode.Materials) return "";
            switch (district.MaterialLayer)
            {
                case MaterialLayer.LandCover:
                {
                    var w = d.landCover;
                    string s = L.F($"ESA WorldCover 2021 (10 m): district {w.builtShare:P0} built-up, {w.treeShare:P1} trees, {w.greenShare:P1} grass / shrubs, {w.bareShare:P1} bare.") + " CC BY 4.0.";
                    if (d.ghslContext != null && d.ghslContext.available == 1)
                    {
                        var g = d.ghslContext;
                        int n = g.epochs.Length - 1;
                        s += "\n" + L.F($"<color=#E6F1FF>GHSL:</color> {L.T(g.smodName)} (degree of urbanisation 2020).") + " " +
                             L.F($"Built-up area, east Cairo {g.eastCairoBuiltKm2[0]:0} km² ({g.epochs[0]}) → {g.eastCairoBuiltKm2[n]:0} km² ({g.epochs[n]}); this district {g.districtBuiltKm2[0]:0.00} → {g.districtBuiltKm2[n]:0.00} km².");
                    }
                    if (d.uhiCard != null && d.uhiCard.available == 1)
                    {
                        var u = d.uhiCard;
                        s += "\n" + L.F($"<color=#E6F1FF>Surface heat island (day, summer):</color> {u.suhiC:+0.0;−0.0} °C, built-up east Cairo {u.urbanC:0.0} °C vs open desert around {u.ruralC:0.0} °C (Yale Global SUHI method, our Landsat; not Yale's value).") + " " +
                             (u.suhiC < 0 ? L.T("By day the desert is hotter than the city, as in many desert cities.") : "");
                    }
                    return s;
                }
                case MaterialLayer.Canopy:
                {
                    var c = d.canopy;
                    return L.F($"Meta / WRI canopy height (1 m, 2024): {c.districtCover:P1} of the district under trees ≥ {c.minHeightM:0} m, {c.meanHeightM:0.0} m tall on average.") + " " +
                           L.T("Small patches are street trees, large ones parks.") + " CC BY 4.0.";
                }
                case MaterialLayer.Shade:
                {
                    var s = d.shadeByHour;
                    int k = district.ShadeHourIndex;
                    float mean = 0f; int n = 0;
                    for (int i = 0; i < d.BlockCount; i++) if (district.Model.IsValid(i)) { mean += d.ShadeShare(k, i); n++; }
                    float shaded = mean / Mathf.Max(1, n);
                    return L.F($"{s.hours[k]:00}:00 on {s.date} (summer time): sun {s.sunElevation[k]:0}° high, from {L.T(Compass(s.sunAzimuth[k]))}; {shaded:P0} of the district in building shade.") + " " +
                           L.T("The scene's sun turns to the same position; the ground colours show the shade.") + " " +
                           L.T("Open Buildings 2.5D heights; trees and awnings not included.");
                }
                case MaterialLayer.Tanager:
                {
                    var t = d.tanagerMaterials;
                    return L.F($"<color=#E6F1FF>Planet's Tanager satellite, {t.acquired}</color> ({t.bands} bands, 30 m), unmixed with the same spectral library as EnMAP.") + "\n" +
                           L.T("<color=#FFB547>For comparison only: plans and every number still use EnMAP or Sentinel-2.</color>") + " " +
                           L.F($"At {t.blindPoints} points checked by eye its main material is right at {t.blindMatch:P0}, EnMAP's at {t.blindMatchEnmap:P0}.") + " " +
                           L.F($"It finds {t.roofFound:P0} of known roofs, EnMAP {t.roofFoundEnmap:P0}; missed roofs mostly show as asphalt.") + " " +
                           L.F($"Greenery matches EnMAP well (r {t.vegetationR:0.00}).") + " " +
                           L.T("Why it misses roofs is not settled yet.") + "\n" +
                           L.T("Buildings take the whole block's mix here, so they look darker than in Materials.") + "\n© 2025 Planet Labs PBC";
                }
            }
            return "";
        }

        // MENU > SETTINGS > Language (v1.13): asks like EXIT, then saves the choice and restarts.
        // Plans are not saved on their own, so the body says what would be lost (as EXIT does).
        internal void AskLanguage() => _confirm.Ask(L.Arabic ? L.T("Restart in English?") : L.T("Restart in Arabic?"),
                                                    L.F($"CoolCairo starts again in the other language. {Unsaved()}"),
                                                    L.T("Restart"), L.T("Cancel"), () => L.SwitchTo(!L.Arabic));

        // The trust line in the model notes, after a spot check changed it.
        public void RefreshModelText() => Find<TextMeshProUGUI>(HudStyle.ModelText).text = ModelSummary();

        // Today's district heat exposure, whatever the SUMMERS row shows.
        float TodayExposure()
        {
            var m = district.Model;
            var d = district.Data;
            float sum = 0f;
            for (int i = 0; i < d.BlockCount; i++)
                if (m.IsValid(i)) sum += m.Residents(i) * Mathf.Max(0f, d.blocks.lstC[i] - d.model.heatReferenceC);
            return sum;
        }

        static string Compass(float az) => new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }[Mathf.RoundToInt(az / 45f) % 8];

        // Title of the colour key for the new layers, or null to keep the view's own.
        string LayerTitle(ViewMode mode)
        {
            if (mode == ViewMode.Confidence && district.ConfidenceLayer == ConfidenceLayer.Sensors)
                return L.T("Do three satellites agree? (vegetation and sand per block)");
            if (mode != ViewMode.Materials) return null;
            return district.MaterialLayer switch
            {
                MaterialLayer.LandCover => L.T("Land cover, ESA WorldCover 2021 (share per block)"),
                MaterialLayer.Canopy => L.T("Tree canopy ≥ 3 m (share of each block)"),
                MaterialLayer.Shade => L.F($"Building shade at {district.ShadeHour:00}:00, {district.Data.shadeByHour.date}"),
                MaterialLayer.Tanager => L.T("Materials seen by Tanager (share per block)"),
                _ => null,
            };
        }

        // One extra line in the hover card for the layer on screen.
        string LayerCardLine(int h)
        {
            var d = district.Data;
            var b = d.blocks;
            if (district.Mode == ViewMode.Heat && district.Night)
            {
                float v = district.ShownLst(h), diff = v - d.nightHeat.typicalC;
                float gap = Mathf.Abs(diff);
                return float.IsNaN(v) ? L.T("Night: <color=#8FA3BF>not measured here</color>")
                     : gap < 0.05f ? L.F($"Night surface <color=#E8EEF6>{v:0.0} °C</color>, like the middle block")
                     : diff > 0 ? L.F($"Night surface <color=#E8EEF6>{v:0.0} °C</color>, {gap:0.0} °C warmer than the middle block")
                     : L.F($"Night surface <color=#E8EEF6>{v:0.0} °C</color>, {gap:0.0} °C cooler than the middle block");
            }
            if (district.Mode == ViewMode.Heat && district.Scene >= 0)
            {
                float v = d.SceneLst(district.Scene, h);
                return float.IsNaN(v) ? L.F($"Scene {district.SceneDate}: <color=#8FA3BF>cloudy here</color>")
                                      : L.F($"Scene {district.SceneDate}: <color=#E8EEF6>{v:0.0} °C</color>");
            }
            if (district.Mode == ViewMode.Confidence && district.ConfidenceLayer == ConfidenceLayer.Sensors && b.agreeClass[h] >= 0)
                return L.F($"Green S2 / EnMAP / Landsat <color=#E8EEF6>{b.vegFrac[h]:P0} / {b.enmapVegetation[h]:P0} / {b.landsatVeg[h]:P0}</color> · sand <color=#E8EEF6>{b.soilFrac[h]:P0} / {b.enmapSand[h]:P0} / {b.landsatSand[h]:P0}</color>");
            if (district.Mode != ViewMode.Materials) return "";
            return district.MaterialLayer switch
            {
                MaterialLayer.LandCover => L.F($"WorldCover: built <color=#E8EEF6>{b.wcBuilt[h]:P0}</color>, trees {b.wcTree[h]:P0}, grass {b.wcGreen[h]:P0}, bare {b.wcBare[h]:P0}"),
                MaterialLayer.Canopy => b.canopyCover[h] > 0.001f
                    ? L.F($"Tree canopy <color=#E8EEF6>{b.canopyCover[h]:P0}</color> of the block, {b.canopyHeightM[h]:0.0} m tall")
                    : L.T("No tree canopy ≥ 3 m here"),
                MaterialLayer.Shade => L.F($"Building shade at {district.ShadeHour:00}:00 <color=#E8EEF6>{d.ShadeShare(district.ShadeHourIndex, h):P0}</color>"),
                MaterialLayer.Tanager => b.tanagerSand[h] < -100f
                    ? L.T("Tanager: <color=#8FA3BF>not seen here</color>")
                    : L.F($"Tanager / EnMAP: roofs <color=#E8EEF6>{b.tanagerPaleRoof[h] + b.tanagerDustyRoof[h]:P0} / {b.enmapPaleRoof[h] + b.enmapDustyRoof[h]:P0}</color>, asphalt {b.tanagerAsphalt[h]:P0} / {b.enmapAsphalt[h]:P0}, sand {b.tanagerSand[h]:P0} / {b.enmapSand[h]:P0}, green {b.tanagerVegetation[h]:P0} / {b.enmapVegetation[h]:P0}"),
                _ => "",
            };
        }
    }
}
