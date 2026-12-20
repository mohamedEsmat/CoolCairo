using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Export (app v1.5): a PNG of the map as it is on screen (the tools panel steps aside for it),
    // and a GeoJSON of the blocks with today's and the plan's numbers, for QGIS or ArcGIS. Block
    // squares are converted from the district's UTM grid to longitude / latitude (WGS 84).
    // Files go to the same folder as the plan panel's exports (Documents\CoolCairo\exports).
    public partial class PlanTools
    {
        public const string PresentButton = "ToolsPresent", ResidentsButton = "ToolsResidents", ResidentsText = "ToolsResidentsText";
        ResidentLayer _residents;
        TextMeshProUGUI _residentsLabel, _residentsText;
        int _residentsVersion = -1;
        bool _residentsHot;

        public bool ResidentDotsShown => _residents != null && _residents.Shown;

        public void SetResidentDots(bool on)
        {
            if (_residents == null) return;
            _residents.SetShown(on);
            _dash.Tab(_residentsButton, on);
            RefreshResidentsText();
        }

        Button _residentsButton;

        void RefreshResidentsText()
        {
            if (_residents == null || _residentsText == null) return;
            _residentsVersion = _district.Model.Version;
            _residentsHot = _district.HotDays;
            _residentsText.gameObject.SetActive(_residents.Shown);
            if (!_residents.Shown) return;
            var sums = _residents.ResidentsByBin();
            string Part(int k) => $"<color=#{ColorUtility.ToHtmlStringRGB(ResidentLayer.BinColors[k])}>●</color> {sums[k]:N0} {ResidentLayer.BinNames[k]}";
            _residentsText.text = $"1 dot = {ResidentLayer.PerDot} residents, on their block's roofs (WorldPop per block; spots symbolic)\n" +
                                  $"{Part(0)}   {Part(1)}\n{Part(2)}   {Part(3)}";
            var d = _district.Data;
            if (d.HasHelpPlaces)
                _residentsText.text += $"\n<color=#{ColorUtility.ToHtmlStringRGB(ResidentLayer.ClinicColor)}>◆</color> clinics  " +
                                       $"<color=#{ColorUtility.ToHtmlStringRGB(ResidentLayer.CoolColor)}>◆</color> cool public places (OSM): " +
                                       $"{d.helpPlaces.residentsNearClinic:P0} and {d.helpPlaces.residentsNearCool:P0} of residents within a {d.helpPlaces.nearM:0} m walk";
        }

        partial void UpdateExport()
        {
            if (_residents != null && _residents.Shown && (_district.Model.Version != _residentsVersion || _district.HotDays != _residentsHot))
                RefreshResidentsText();
        }
        public const string SnapshotButton = "ToolsSnapshot", GeoJsonButton = "ToolsGeoJson", ExportText = "ToolsExportText";

        public string LastSnapshot { get; private set; }
        public string LastGeoJson { get; private set; }
        public bool Capturing { get; private set; }
        TextMeshProUGUI _exportText;

        partial void BuildExport(RectTransform panel)
        {
            _dash.Divider(panel);
            _dash.Section(panel, "EXPORT · SHOW");
            var row = PlanDashboard.Row(panel, "ToolsExportRow", 26, 6);
            var png = _dash.MakeButton(row, SnapshotButton, "Map PNG", 10, out _);
            PlanDashboard.Flex(png.gameObject);
            png.onClick.AddListener(() => { if (!Capturing) StartCoroutine(Snapshot()); });
            var geo = _dash.MakeButton(row, GeoJsonButton, "Blocks GeoJSON", 10, out _);
            PlanDashboard.Flex(geo.gameObject);
            geo.onClick.AddListener(() => ExportGeoJson());
            BuildMediaRow(panel);
            _exportText = _dash.Label(panel, ExportText, "", 10, HudStyle.Muted, wrap: true);
            _exportText.gameObject.SetActive(false);

            var show = PlanDashboard.Row(panel, "ToolsShowRow", 26, 6);
            _residents = _district.GetComponent<ResidentLayer>();
            if (_residents != null)
            {
                _residentsButton = _dash.MakeButton(show, ResidentsButton, "Residents (R)", 10, out _residentsLabel);
                PlanDashboard.Flex(_residentsButton.gameObject);
                _residentsButton.onClick.AddListener(() => SetResidentDots(!ResidentDotsShown));
            }
            var present = _dash.MakeButton(show, PresentButton, "Present (F5)", 10, out _);
            PlanDashboard.Flex(present.gameObject);
            present.onClick.AddListener(() => GetComponent<PresentMode>()?.Begin());
            if (_residents != null)
            {
                _residentsText = _dash.Label(panel, ResidentsText, "", 10, HudStyle.Muted, wrap: true);
                _residentsText.richText = true;
                _residentsText.gameObject.SetActive(false);
            }
        }

        void ExportSay(string text)
        {
            _exportText.text = text;
            _exportText.gameObject.SetActive(true);
        }

        string ExportStamp => "CoolCairo_" + Safe(_district.Data.name) + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss");

        // The screen without the tools panel: close it, wait for the frame, capture, open it again.
        public IEnumerator Snapshot(string path = null)
        {
            Capturing = true;
            bool wasOpen = Open;
            if (wasOpen) SetOpen(false);
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D shot = null;
            try
            {
                shot = ScreenCapture.CaptureScreenshotAsTexture();
                Directory.CreateDirectory(PlanDashboard.ExportDir);
                path ??= Path.Combine(PlanDashboard.ExportDir, ExportStamp + "_map.png");
                File.WriteAllBytes(path, shot.EncodeToPNG());
                LastSnapshot = path;
                ExportSay($"<color=#4CD08A>Saved</color> {Path.GetFileName(path)} ({shot.width}×{shot.height})\nin {PlanDashboard.ExportDir}");
            }
            catch (Exception e)
            {
                ExportSay($"<color=#FF6B5B>Could not save the PNG:</color> {e.Message}");
            }
            finally
            {
                if (shot != null) Destroy(shot);
                if (wasOpen) SetOpen(true);
                Capturing = false;
            }
        }

        public string ExportGeoJson(string path = null)
        {
            var d = _district.Data;
            if (!TryUtmZone(d.crs, out _, out _))
            {
                ExportSay($"<color=#FF6B5B>No GeoJSON:</color> the grid is in {d.crs}, not a UTM zone.");
                return null;
            }
            try
            {
                Directory.CreateDirectory(PlanDashboard.ExportDir);
                path ??= Path.Combine(PlanDashboard.ExportDir, ExportStamp + "_blocks.geojson");
                File.WriteAllText(path, BlocksGeoJson(), new UTF8Encoding(false));
                LastGeoJson = path;
                ExportSay($"<color=#4CD08A>Saved</color> {Path.GetFileName(path)}: {d.BlockCount} blocks, WGS 84\nin {PlanDashboard.ExportDir}");
                return path;
            }
            catch (Exception e)
            {
                ExportSay($"<color=#FF6B5B>Could not save the GeoJSON:</color> {e.Message}");
                return null;
            }
        }

        // One polygon per valid block; properties use plain keys a GIS can show as columns.
        public string BlocksGeoJson()
        {
            var d = _district.Data;
            var model = _district.Model;
            var inv = CultureInfo.InvariantCulture;
            var selected = new System.Collections.Generic.HashSet<int>(_selection);
            var sb = new StringBuilder();
            sb.Append("{\"type\":\"FeatureCollection\",\"name\":\"").Append(Escape(d.name)).Append("\",");
            sb.Append("\"crs\":{\"type\":\"name\",\"properties\":{\"name\":\"urn:ogc:def:crs:OGC:1.3:CRS84\"}},");
            sb.Append("\"coolcairo\":{\"city\":\"").Append(Escape(d.CityName)).Append("\",\"grid_crs\":\"").Append(Escape(d.crs))
              .Append("\",\"block_m\":").Append(d.blockSize.ToString(inv))
              .Append(",\"materials\":\"").Append(model.Source).Append("\",\"roof_coat\":\"").Append(model.Coating)
              .Append("\",\"saved_utc\":\"").Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")).Append("\"},");
            sb.Append("\"features\":[");
            bool first = true;
            for (int b = 0; b < d.BlockCount; b++)
            {
                if (!model.IsValid(b)) continue;
                if (!first) sb.Append(',');
                first = false;
                int row = b / d.cols, col = b % d.cols;
                double e0 = d.originX + col * d.blockSize, n0 = d.originY + row * d.blockSize, s = d.blockSize;
                sb.Append("{\"type\":\"Feature\",\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[");
                var corners = new[] { (e0, n0), (e0 + s, n0), (e0 + s, n0 + s), (e0, n0 + s), (e0, n0) };
                for (int k = 0; k < corners.Length; k++)
                {
                    UtmToLonLat(d.crs, corners[k].Item1, corners[k].Item2, out double lon, out double lat);
                    if (k > 0) sb.Append(',');
                    sb.Append('[').Append(lon.ToString("0.0000000", inv)).Append(',').Append(lat.ToString("0.0000000", inv)).Append(']');
                }
                sb.Append("]]},\"properties\":{");
                sb.Append("\"block\":").Append(b).Append(",\"row\":").Append(row).Append(",\"col\":").Append(col);
                sb.Append(",\"residents\":").Append(Mathf.RoundToInt(model.Residents(b)));
                sb.Append(",\"lst_today_c\":").Append(model.BaselineLst(b).ToString("0.00", inv));
                sb.Append(",\"lst_plan_c\":").Append(model.Lst(b).ToString("0.00", inv));
                sb.Append(",\"exposure_today\":").Append(model.Exposure(b, false).ToString("0.0", inv));
                sb.Append(",\"exposure_plan\":").Append(model.Exposure(b).ToString("0.0", inv));
                if (d.HasHotDays) sb.Append(",\"lst_hot_days_c\":").Append(d.blocks.lstP95C[b].ToString("0.00", inv));
                sb.Append(",\"cool_roof\":").Append(model.Share(Intervention.CoolRoof, b).ToString("0.###", inv));
                sb.Append(",\"trees\":").Append(model.Share(Intervention.Trees, b).ToString("0.###", inv));
                sb.Append(",\"cool_pavement\":").Append(model.Share(Intervention.CoolPavement, b).ToString("0.###", inv));
                sb.Append(",\"pocket_park\":").Append(model.Share(Intervention.PocketPark, b).ToString("0.###", inv));
                sb.Append(",\"shade_canopy\":").Append(model.Share(Intervention.ShadeCanopy, b).ToString("0.###", inv));
                sb.Append(",\"street_watering\":").Append(model.Share(Intervention.StreetWatering, b).ToString("0.###", inv));
                if (d.HasTreeSpots) sb.Append(",\"street_tree_spots\":").Append(d.TreeSpots(b));
                if (d.HasHelpPlaces)
                    sb.Append(",\"clinic_walk_m\":").Append(d.blocks.clinicWalkM[b].ToString("0", inv))
                      .Append(",\"cool_place_walk_m\":").Append(d.blocks.coolWalkM[b].ToString("0", inv));
                if (d.HasOpenSpace) sb.Append(",\"open_space_m2\":").Append(d.blocks.openSpaceM2[b].ToString("0.#", inv));
                sb.Append(",\"selected\":").Append(selected.Contains(b) ? "true" : "false");
                sb.Append(",\"kept_by_filter\":").Append(_district.Kept(b) ? "true" : "false");
                sb.Append("}}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        // EPSG:326zz (north) or 327zz (south): UTM zone zz on WGS 84.
        public static bool TryUtmZone(string crs, out int zone, out bool south)
        {
            zone = 0;
            south = false;
            if (string.IsNullOrEmpty(crs) || !crs.StartsWith("EPSG:")) return false;
            if (!int.TryParse(crs.Substring(5), out int code)) return false;
            if (code > 32600 && code <= 32660) { zone = code - 32600; return true; }
            if (code > 32700 && code <= 32760) { zone = code - 32700; south = true; return true; }
            return false;
        }

        // UTM easting / northing to longitude / latitude, WGS 84 (Snyder 1987, sub-millimetre in the zone).
        public static void UtmToLonLat(string crs, double easting, double northing, out double lon, out double lat)
        {
            TryUtmZone(crs, out int zone, out bool south);
            const double a = 6378137.0, f = 1 / 298.257223563, k0 = 0.9996;
            double e2 = f * (2 - f), ep2 = e2 / (1 - e2);
            double x = easting - 500000.0, y = south ? northing - 10000000.0 : northing;
            double m = y / k0;
            double mu = m / (a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
            double e1 = (1 - Math.Sqrt(1 - e2)) / (1 + Math.Sqrt(1 - e2));
            double phi1 = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu)
                             + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
                             + (151 * Math.Pow(e1, 3) / 96) * Math.Sin(6 * mu)
                             + (1097 * Math.Pow(e1, 4) / 512) * Math.Sin(8 * mu);
            double sin = Math.Sin(phi1), cos = Math.Cos(phi1), tan = Math.Tan(phi1);
            double c1 = ep2 * cos * cos, t1 = tan * tan;
            double n1 = a / Math.Sqrt(1 - e2 * sin * sin);
            double r1 = a * (1 - e2) / Math.Pow(1 - e2 * sin * sin, 1.5);
            double dd = x / (n1 * k0);
            double latRad = phi1 - (n1 * tan / r1) * (dd * dd / 2
                            - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * ep2) * Math.Pow(dd, 4) / 24
                            + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * ep2 - 3 * c1 * c1) * Math.Pow(dd, 6) / 720);
            double lonRad = (dd - (1 + 2 * t1 + c1) * Math.Pow(dd, 3) / 6
                            + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * ep2 + 24 * t1 * t1) * Math.Pow(dd, 5) / 120) / cos;
            lat = latRad * 180.0 / Math.PI;
            lon = zone * 6 - 183 + lonRad * 180.0 / Math.PI;
        }
    }
}
