using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // An (i) button on the colour key: a card with the shown layer's source, dates, resolution and
    // known error, so nobody has to guess where a colour comes from. The PDF report carries the same
    // facts as one strip (ReportPage). Known errors are the ones the team measured (methodology
    // report, east Cairo); for other cities the card says they are not measured there yet.
    public class LayerInfo : MonoBehaviour
    {
        public const string ButtonName = "LayerInfoButton", CardName = "LayerInfoCard";
        const string TitleName = "LayerInfoTitle", BodyName = "LayerInfoBody";

        DistrictView _district;
        RectTransform _card, _legend;
        TextMeshProUGUI _title, _body, _label;
        ViewMode _shownMode;
        MaterialSource _shownSource;
        bool _shownTanager;

        public bool Open => _card.gameObject.activeSelf;

        public void Init(DistrictView district, Button template, RectTransform tooltip, RectTransform legend)
        {
            _district = district;
            _legend = legend;

            var b = Instantiate(template, legend);
            b.name = ButtonName;
            b.onClick.RemoveAllListeners();
            var le = b.GetComponent<LayoutElement>();   // explicit check: ?? misses Unity's fake null
            if (le == null) le = b.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            var rt = (RectTransform)b.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1, 1);
            rt.sizeDelta = new Vector2(44, 22);
            rt.anchoredPosition = new Vector2(-12 - 44 - 6, -10);   // left of the fold button
            _label = b.GetComponentInChildren<TextMeshProUGUI>();
            _label.text = "(i)";
            _label.fontStyle &= ~FontStyles.UpperCase;   // the button style shouts "(I)"
            b.onClick.AddListener(Toggle);
            var title = legend.Find(HudStyle.LegendTitle).GetComponent<TextMeshProUGUI>();
            title.margin = new Vector4(0, 0, 104, 0);   // room for (i) and [−]

            // The card: a copy of the block card, above the colour key.
            _card = Instantiate(tooltip, tooltip.parent);
            _card.name = CardName;
            _title = _card.Find(HudStyle.TooltipTitle).GetComponent<TextMeshProUGUI>();
            _body = _card.Find(HudStyle.TooltipBody).GetComponent<TextMeshProUGUI>();
            _title.name = TitleName;
            _body.name = BodyName;
            // Keep only the title and body: the block card's own extras (the hottest-days box plot)
            // came along with the copy and showed up as a stray orange square.
            foreach (Transform child in _card)
                if (child != _title.transform && child != _body.transform) Destroy(child.gameObject);
            _body.richText = true;
            _card.anchorMin = _card.anchorMax = _card.pivot = new Vector2(1, 0);
            _card.sizeDelta = new Vector2(400, 0);
            _card.gameObject.SetActive(false);
        }

        public void Toggle() => SetOpen(!Open);

        public void SetOpen(bool open)
        {
            _card.gameObject.SetActive(open);
            _label.text = open ? "<color=#FF8A3D>(i)</color>" : "(i)";
            if (open) Refresh();
        }

        void Update()
        {
            if (!Open) return;
            // The colour key hides while the plan panel is open (or when folded away by H): follow it.
            if (!_legend.gameObject.activeInHierarchy) { SetOpen(false); return; }
            if (Input.GetKeyDown(KeyCode.Escape)) { SetOpen(false); return; }
            if (_district.Mode != _shownMode || _district.Model.Source != _shownSource || TanagerOn != _shownTanager) Refresh();
            Place();
        }

        bool TanagerOn => _district.Mode == ViewMode.Materials && _district.MaterialLayer == MaterialLayer.Tanager;

        void Refresh()
        {
            _shownTanager = TanagerOn;
            _shownMode = _district.Mode;
            _shownSource = _district.Model.Source;
            bool enmap = _district.Model.UsesEnmap;
            _title.text = $"(i)  {(_shownTanager ? L.T("Materials (Tanager)") : LayerName(_shownMode, enmap)).ToUpperInvariant()}";
            var r = _shownTanager ? TanagerRows(_district.Data.tanagerMaterials) : Rows(_district.Data, _shownMode, enmap);
            _body.text = L.F($"<color=#E6F1FF>Source</color>  {r[0]}\n<color=#E6F1FF>Dates</color>  {r[1]}\n<color=#E6F1FF>Resolution</color>  {r[2]}\n<color=#E6F1FF>Known error</color>  {r[3]}");
            Place();
        }

        // Above the colour key, right edges aligned (the space below the plan button is free).
        void Place() => _card.anchoredPosition = new Vector2(_legend.anchoredPosition.x, _legend.anchoredPosition.y + _legend.rect.height + 12);

        public string BodyText => _body.text;

        // ---------- the facts, shared with the PDF ----------

        public static string LayerName(ViewMode mode, bool enmap) => mode switch
        {
            ViewMode.Materials => enmap ? L.T("Materials (EnMAP)") : L.T("Materials (Sentinel-2)"),
            ViewMode.Heat => L.T("Surface heat"),
            ViewMode.Risk => L.T("Heat risk"),
            ViewMode.Growth => L.T("Growth"),
            _ => L.T("Data confidence"),
        };

        static string[] TanagerRows(TanagerInfo t) => new[]
        {
            L.F($"Planet Tanager hyperspectral, 1 scene, our own atmospheric correction, unmixed into 6 materials with {t.libraryPixels} pixels of the EnMAP library. © 2025 Planet Labs PBC"),
            t.acquired,
            L.T("30 m pixels, averaged to 90 m blocks"),
            L.F($"main or second material right at {t.blindEither:P0} of {t.blindPoints} points checked by eye (EnMAP {t.blindEitherEnmap:P0}); seen from {t.tiltDeg:0}° to the side under a low winter sun"),
        };

        // Source, dates, resolution, known error.
        public static string[] Rows(DistrictData d, ViewMode mode, bool enmap)
        {
            bool cairo = CityCatalog.CairoSelected;
            string notHere = L.F($"not measured for {L.T(d.CityName)} yet");
            switch (mode)
            {
                case ViewMode.Materials when enmap:
                    var e = d.enmap;
                    return new[]
                    {
                        L.F($"EnMAP hyperspectral (DLR), 1 scene, unmixed into 6 materials with a {e.libraryPixels}-pixel spectral library {(e.LibraryCheckedHere ? L.T("checked by eye here") : L.T("borrowed from Cairo"))}"),
                        e.acquired,
                        L.T("30 m pixels, averaged to 90 m blocks"),
                        L.F($"shares not checked against ground surveys; the plan model built on them{(e.UsesSpectrum ? L.T(" and the full spectrum") : "")}: R² {e.r2Enmap:0.00}, mean error ±{e.maeEnmap:0.0} °C on held-out 1 km tiles"),
                    };
                case ViewMode.Materials:
                    var (s2n, s2a, s2b) = Scenes(d, "sentinel-2");
                    return new[]
                    {
                        L.F($"Sentinel-2 L2A (Copernicus), {s2n} summer scenes; classes from spectral indices and building footprints"),
                        $"{s2a} → {s2b}",
                        L.T("10–20 m pixels, averaged to 90 m blocks"),
                        L.F($"{(cairo ? L.T("spot check: 89 % agreement at 18 points (not blind)") : L.F($"spot check {notHere}"))}; plan model: R² {d.model.r2SpatialCv:0.00}, mean error ±{d.model.maeSpatialCv:0.0} °C on held-out tiles"),
                    };
                case ViewMode.Heat:
                    var (ln, la, lb) = Scenes(d, "landsat");
                    return new[]
                    {
                        L.F($"Landsat 8/9 Collection 2 surface temperature (USGS), median of {ln} summer scenes at ~10:30 local"),
                        $"{la} → {lb}",
                        L.T("100 m thermal band (delivered on a 30 m grid), averaged to 90 m blocks"),
                        L.F($"{(cairo ? L.T("a stable block moves 0.61 °C from one summer to the next; 95 % move under 1.2 °C") : L.F($"year-to-year noise {notHere} (east Cairo: 95 % of stable blocks within 1.2 °C)"))}; surface, not air, temperature"),
                    };
                case ViewMode.Risk:
                    var (rn, ra, rb) = Scenes(d, "landsat");
                    return new[]
                    {
                        L.F($"residents ({(d.ResidentsFromGhsl ? "GHS-POP 2025, EU JRC" : "WorldPop 2024")}) × °C above the typical block ({d.model.heatReferenceC:0.0} °C, median of the area's urban blocks), Landsat as in Surface heat"),
                        L.F($"residents {(d.ResidentsFromGhsl ? "2025" : "2024")}; heat {ra} → {rb}"),
                        L.T("100 m population grid, shared over 90 m blocks"),
                        L.T("residents are modelled estimates, not census counts; carries the surface-heat noise too"),
                    };
                case ViewMode.Growth:
                    var g = d.growth;
                    return d.HasGrowth
                        ? new[]
                        {
                            g.source,
                            $"{g.firstYear} → {g.lastYear}",
                            L.T("4 m building presence, summed to 90 m blocks"),
                            L.F($"yearly model predictions, so small changes are partly noise; only the {g.firstYear} → {g.lastYear} change is used"),
                        }
                        : new[] { L.T("no growth data for this district"), "–", "–", "–" };
                default:
                    return new[]
                    {
                        L.T("per block, from the inputs: footprints (OpenStreetMap, Google / Microsoft outlines), heights (OSM tags, Google Open Buildings 2.5D, GHSL) and residents"),
                        L.T("as the inputs"),
                        L.T("90 m blocks"),
                        L.T("a rating of the inputs, not a measured accuracy"),
                    };
            }
        }

        // Scene count and date range of a satellite family in the export ("landsat", "sentinel-2").
        static (int n, string first, string last) Scenes(DistrictData d, string collection)
        {
            var s = (d.sources ?? new SourceInfo[0]).Where(x => x.collection != null && x.collection.StartsWith(collection)).ToList();
            if (s.Count == 0) return (0, "–", "–");
            return (s.Sum(x => x.sceneIds?.Length ?? 0), s.Min(x => x.firstDate), s.Max(x => x.lastDate));
        }

        // One line per layer for the PDF report (its footer already names the sources).
        public static string Strip(DistrictData d, bool enmap)
        {
            var modes = new[] { ViewMode.Materials, ViewMode.Heat, ViewMode.Risk, ViewMode.Growth };
            return string.Join("\n", modes.Select(m =>
            {
                var r = Rows(d, m, enmap);
                return L.F($"<color=#E6F1FF>{LayerName(m, enmap)}:</color> {r[1]} · {r[2]} · <i>{r[3]}</i>");
            }));
        }
    }
}
