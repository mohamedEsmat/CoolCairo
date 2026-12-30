using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for app v1.12: scene playback, summers ~2045, land cover / canopy / shade
    // layers, sensor agreement, GeoTIFF and flythrough export, spot check. Each leaves the app as
    // it found it.
    public partial class SelfTest
    {
        IEnumerator V112(DistrictView d, DistrictUI ui)
        {
            var data = d.Data;
            Check("v1.12 data: Cairo has scenes, shade by hour, land cover, canopy, sensor agreement and 2045 summers",
                  data.HasScenes && data.scenePlayback.dates.Length >= 20 && data.HasShade && data.shadeByHour.hours.Length >= 10 &&
                  data.HasLandCover && data.HasCanopy && data.HasAgreement && data.HasClimate && data.climate2050.deltaC > 0.5f,
                  $"scenes {data.HasScenes} shade {data.HasShade} wc {data.HasLandCover} canopy {data.HasCanopy} agree {data.HasAgreement} climate {data.HasClimate}");
            yield return ScenePlayback(d, ui);
            yield return NightView(d);
            yield return Climate2045(d);
            yield return MaterialLayers(d);
            yield return SensorAgreement(d);
            yield return GeoTiffAndVideo(d);
            yield return SpotCheckMode(d, ui);
        }

        IEnumerator ScenePlayback(DistrictView d, DistrictUI ui)
        {
            var data = d.Data;
            d.SetMode(ViewMode.Heat);
            yield return null;
            Button(DistrictUI.DaysButtonPrefix + "Scene").onClick.Invoke();
            yield return null;
            int b = Enumerable.Range(0, data.BlockCount).First(i => d.Model.IsValid(i) && !float.IsNaN(data.SceneLst(0, i)));
            Check("v1.12 scenes: 'Each scene' shows the first scene's own block temperatures and its row",
                  d.Scene == 0 && Mathf.Abs(d.ShownLst(b) - data.SceneLst(0, b)) < 1e-3f && Find(DistrictUI.SceneRow).activeInHierarchy &&
                  Text(HudStyle.LegendTitle).Contains(data.scenePlayback.dates[0]),
                  $"scene {d.Scene}, {d.ShownLst(b)} vs {data.SceneLst(0, b)}");
            Button(DistrictUI.SceneNext).onClick.Invoke();
            Button(DistrictUI.ScenePrev).onClick.Invoke();
            Button(DistrictUI.ScenePrev).onClick.Invoke();
            Check("v1.12 scenes: ◀ ▶ step and wrap round", d.Scene == data.scenePlayback.dates.Length - 1, $"scene {d.Scene}");
            Button(DistrictUI.ScenePlay).onClick.Invoke();
            int start = d.Scene;
            // Wait first, then count: the frame before the click can be long on a busy PC and is not playing time.
            float t = 0f, before = Time.unscaledDeltaTime, longest = 0f;
            int frames = 0;
            while (d.Scene == start && t < DistrictUI.SceneSeconds * 3f)
            {
                yield return null;
                t += Time.unscaledDeltaTime;
                longest = Mathf.Max(longest, Time.unscaledDeltaTime);
                frames++;
            }
            string timing = $"scene {d.Scene} after {t:0.00} s in {frames} frames, longest {longest:0.00} s, frame before {before:0.00} s, playing {ui.PlayingScenes}";
            Debug.Log("[SelfTest] scene play: " + timing);
            Check("v1.12 scenes: ▶ Play moves on by itself", ui.PlayingScenes && d.Scene == 0, timing);
            Button(DistrictUI.ScenePlay).onClick.Invoke();
            // Scenes need >= 80 % clear coverage; any cloudy district block must show grey, not a number.
            int cloudy = Enumerable.Range(0, data.scenePlayback.dates.Length)
                .FirstOrDefault(k => Enumerable.Range(0, data.BlockCount).Any(i => d.Model.IsValid(i) && float.IsNaN(data.SceneLst(k, i))));
            int c = Enumerable.Range(0, data.BlockCount).FirstOrDefault(i => d.Model.IsValid(i) && float.IsNaN(data.SceneLst(cloudy, i)));
            d.SetScene(cloudy);
            bool hasCloud = float.IsNaN(data.SceneLst(cloudy, c)) && d.Model.IsValid(c);
            int medianDiff = Enumerable.Range(0, data.BlockCount).Count(i => d.Model.IsValid(i) && !float.IsNaN(data.SceneLst(cloudy, i)) &&
                                                                         Mathf.Abs(d.ShownLst(i) - data.SceneLst(cloudy, i)) > 1e-3f);
            Check("v1.12 scenes: every block shows that scene's value, cloudy blocks none",
                  (!hasCloud || float.IsNaN(d.ShownLst(c))) && medianDiff == 0 && !ui.PlayingScenes,
                  $"scene {cloudy}, cloudy block {(hasCloud ? c : -1)}, {medianDiff} blocks off");
            Button(DistrictUI.DaysButtonPrefix + "Typical").onClick.Invoke();
            yield return null;
            Check("v1.12 scenes: 'Typical' returns to the median and hides the scene row",
                  d.Scene == -1 && !d.HotDays && !Find(DistrictUI.SceneRow).activeInHierarchy, $"scene {d.Scene}");
        }

        IEnumerator Climate2045(DistrictView d)
        {
            var m = d.Model;
            m.ResetAll();
            float today = m.TotalExposure(false);
            int b = HottestBlock(d);
            float lst = m.BaselineLst(b);
            Button(DistrictUI.ClimateFutureButton).onClick.Invoke();
            yield return null;
            float future = m.TotalExposure(false);
            Check("v1.12 2045: summers ~2045 warm every block by the models' median and raise heat exposure",
                  Mathf.Abs(m.BaselineLst(b) - lst - d.Data.climate2050.deltaC) < 1e-3f && future > today * 1.1f &&
                  Text(DistrictUI.LayerNote).Contains("2045") && Text(HudStyle.LegendTitle).Contains("2045"),
                  $"{today:N0} → {future:N0}");
            m.Apply(Intervention.CoolRoof, b, 1f);
            Check("v1.12 2045: a plan still cools the block by the same amount", m.Lst(b) < m.BaselineLst(b) - 0.01f, $"{m.Lst(b)}");
            m.ResetAll();
            Button(DistrictUI.ClimateTodayButton).onClick.Invoke();
            yield return null;
            Check("v1.12 2045: 'Today' puts every number back", !m.Future && Mathf.Abs(m.TotalExposure(false) - today) < 0.5f,
                  $"{m.TotalExposure(false):N0}");
        }

        // Tanager materials (v1.15): own colours, key and scores, and no plan number moves.
        IEnumerator TanagerLayer(DistrictView d)
        {
            var b = d.Data.blocks;
            var t = d.Data.tanagerMaterials;
            Check("v1.15 Tanager: Cairo has its shares, and they add up to 1 in every block", d.Data.HasTanager &&
                  Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).All(i => b.tanagerSand[i] < -100f || Mathf.Abs(
                      b.tanagerSand[i] + b.tanagerPaleRoof[i] + b.tanagerDustyRoof[i] + b.tanagerAsphalt[i] + b.tanagerVegetation[i] + b.tanagerShade[i] - 1f) < 0.02f), "");
            if (!d.Data.HasTanager) yield break;
            float exposure = d.Model.TotalExposure();
            var source = d.Model.Source;
            Button(DistrictUI.LayerButtonPrefix + MaterialLayer.Tanager).onClick.Invoke();
            yield return null;
            int green = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderByDescending(i => b.tanagerVegetation[i]).First();
            int road = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderByDescending(i => b.tanagerAsphalt[i]).First();
            Color cg = MaterialsColor(d, green), cr = MaterialsColor(d, road);
            string note = Text(DistrictUI.LayerNote);
            Check("v1.15 Tanager: the map takes Tanager's shares, with its own key and its lower scores beside EnMAP's",
                  d.MaterialLayer == MaterialLayer.Tanager && cg.g > cg.r && cg.g > cr.g && cr.maxColorComponent < 0.6f &&
                  Find(DistrictUI.LayerKeys) != null && Find(DistrictUI.LayerKeys).activeInHierarchy && !Find(HudStyle.LegendSwatches).activeInHierarchy &&
                  note.Contains(t.acquired) && note.Contains($"{t.blindMatch:P0}") && note.Contains($"{t.roofFoundEnmap:P0}") && note.Contains("Planet Labs"),
                  $"green {cg} road {cr}: {note}");
            var info = Object.FindFirstObjectByType<LayerInfo>(FindObjectsInactive.Include);
            info.SetOpen(true);
            Check("v1.15 Tanager: (i) names Tanager as the source, not EnMAP", info.BodyText.Contains("Planet Tanager"), info.BodyText);
            info.SetOpen(false);
            var dock = Object.FindFirstObjectByType<GameDock>();
            bool wasOpen = dock.OptionsOpen;
            dock.SetOptions(false);
            Check("v1.15 Tanager: the LAYER row stays in sight when MORE OPTIONS is folded",
                  Find(DistrictUI.LayerRow).activeInHierarchy && !Find(DistrictUI.LayerRow).transform.IsChildOf(Find(GameDock.OptionsBox).transform), "");
            yield return null;
            var cut = System.Enum.GetValues(typeof(MaterialLayer)).Cast<MaterialLayer>()
                .Where(l => Button(DistrictUI.LayerButtonPrefix + l).GetComponentInChildren<TMPro.TextMeshProUGUI>().isTextTruncated).ToList();
            Check("v1.15 Tanager: all five layer names fit their buttons", cut.Count == 0, string.Join(", ", cut));
            dock.SetOptions(wasOpen);
            Check("v1.15 Tanager: for viewing only, so heat exposure and the data choice stay the same",
                  d.Model.Source == source && Mathf.Abs(d.Model.TotalExposure() - exposure) < 0.01f, $"{exposure:N0} → {d.Model.TotalExposure():N0}");
        }

        IEnumerator MaterialLayers(DistrictView d)
        {
            var b = d.Data.blocks;
            d.SetMode(ViewMode.Materials);
            yield return null;
            Check("v1.12 layers: the LAYER row shows in the Materials view only", Find(DistrictUI.LayerRow).activeInHierarchy, "");
            Button(DistrictUI.LayerButtonPrefix + MaterialLayer.LandCover).onClick.Invoke();
            yield return null;
            int built = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderByDescending(i => b.wcBuilt[i]).First();
            var cBuilt = MaterialsColor(d, built);
            Check("v1.12 layers: land cover colours a built-up block red-brown, with its own key and note",
                  d.MaterialLayer == MaterialLayer.LandCover && Vector4.Distance(cBuilt, DistrictView.WcBuilt) < 0.1f &&
                  Find(DistrictUI.LayerKeys) != null && Find(DistrictUI.LayerKeys).activeInHierarchy &&
                  !Find(HudStyle.LegendSwatches).activeInHierarchy && Text(DistrictUI.LayerNote).Contains("WorldCover") &&
                  Text(DistrictUI.LayerNote).Contains("GHSL"), $"{cBuilt}");
            yield return TanagerLayer(d);
            Button(DistrictUI.LayerButtonPrefix + MaterialLayer.Canopy).onClick.Invoke();
            yield return null;
            int tree = Enumerable.Range(0, d.Data.BlockCount).Where(d.Model.IsValid).OrderByDescending(i => b.canopyCover[i]).First();
            Check("v1.12 layers: tree canopy colours the leafiest block full green",
                  Vector4.Distance(MaterialsColor(d, tree), d.CanopyColor(1f)) < 0.05f && b.canopyCover[tree] > DistrictView.CanopyScaleMax * 0.9f,
                  $"cover {b.canopyCover[tree]:P0}");
            Button(DistrictUI.LayerButtonPrefix + MaterialLayer.Shade).onClick.Invoke();
            yield return null;
            var sun = Object.FindFirstObjectByType<SunCycle>();
            var s = d.Data.shadeByHour;
            int k = d.ShadeHourIndex;
            Vector3 toSun = -sun.transform.forward;
            float az = Mathf.Repeat(Mathf.Atan2(toSun.x, toSun.z) * Mathf.Rad2Deg, 360f);
            float el = Mathf.Asin(toSun.y) * Mathf.Rad2Deg;
            Check("v1.12 shade: shade by hour holds the scene's sun where the real sun stands at that hour",
                  sun.Held && Mathf.Abs(Mathf.DeltaAngle(az, s.sunAzimuth[k])) < 0.5f && Mathf.Abs(el - s.sunElevation[k]) < 0.5f &&
                  Find(DistrictUI.HourRow).activeInHierarchy, $"az {az:0.0} vs {s.sunAzimuth[k]:0.0}, el {el:0.0} vs {s.sunElevation[k]:0.0}");
            Button(DistrictUI.HourNext).onClick.Invoke();
            int blk = Enumerable.Range(0, d.Data.BlockCount).First(i => d.Model.IsValid(i) && d.Data.ShadeShare(k + 1, i) > 0.3f);
            Check("v1.12 shade: ▶ steps to the next hour and the map follows",
                  d.ShadeHourIndex == k + 1 && Vector4.Distance(MaterialsColor(d, blk), d.ShadeColor(d.Data.ShadeShare(k + 1, blk))) < 0.02f,
                  $"hour {d.ShadeHour}");
            Button(DistrictUI.LayerButtonPrefix + MaterialLayer.Materials).onClick.Invoke();
            yield return null;
            Check("v1.12 layers: back to materials releases the sun and the original key",
                  !sun.Held && Find(HudStyle.LegendSwatches).activeInHierarchy && !Find(DistrictUI.HourRow).activeInHierarchy, "");
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
        }

        IEnumerator SensorAgreement(DistrictView d)
        {
            d.SetMode(ViewMode.Confidence);
            yield return null;
            Button(DistrictUI.CheckButtonPrefix + ConfidenceLayer.Sensors).onClick.Invoke();
            yield return null;
            var cls = d.Data.blocks.agreeClass;
            int agree = System.Array.IndexOf(cls, 2), off = System.Array.IndexOf(cls, 0);
            Check("v1.12 sensors: '3 satellites agree?' colours agreeing and disagreeing blocks apart",
                  d.BlockConfidenceColor(agree) == DistrictView.AgreeColor && d.BlockConfidenceColor(off) == DistrictView.DisagreeColor &&
                  Text(DistrictUI.LayerNote).Contains("Landsat"), $"{agree}, {off}");
            Button(DistrictUI.CheckButtonPrefix + ConfidenceLayer.Inputs).onClick.Invoke();
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
        }

        IEnumerator GeoTiffAndVideo(DistrictView d)
        {
            var tools = Object.FindFirstObjectByType<PlanTools>();
            string keepDir = PlanDashboard.ExportDir;
            string dir = Path.Combine(Application.temporaryCachePath, "selftest_v112_exports");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            PlanDashboard.ExportDir = dir;
            var data = d.Data;
            tools.SetOpen(true);
            Button(PlanTools.GeoTiffButton).onClick.Invoke();
            byte[] tif = tools.LastGeoTiff != null && File.Exists(tools.LastGeoTiff) ? File.ReadAllBytes(tools.LastGeoTiff) : new byte[0];
            int plane = data.cols * data.rows * 4;
            // The south-west block is the last TIFF row's first pixel; band 0 = today's temperature.
            int b = Enumerable.Range(0, data.BlockCount).First(d.Model.IsValid);
            int row = b / data.cols, col = b % data.cols;
            int at = 8 + ((data.rows - 1 - row) * data.cols + col) * 4;
            float v = tif.Length > at + 4 ? System.BitConverter.ToSingle(tif, at) : float.NaN;
            int ifd = tif.Length > 8 ? System.BitConverter.ToInt32(tif, 4) : 0;
            int entries = ifd > 0 && tif.Length > ifd + 2 ? System.BitConverter.ToUInt16(tif, ifd) : 0;
            bool geoKeys = Enumerable.Range(0, entries).Any(e => System.BitConverter.ToUInt16(tif, ifd + 2 + e * 12) == 34735);
            Check("v1.12 export: the GeoTIFF has 5 float bands in the district's UTM grid, values where the blocks are",
                  tif.Length > 8 + 5 * plane && tif[0] == 'I' && tif[1] == 'I' && tif[2] == 42 && ifd == 8 + 5 * plane &&
                  geoKeys && Mathf.Abs(v - d.Model.BaselineLst(b)) < 1e-3f,
                  $"{tif.Length} bytes, {entries} tags, {v} vs {d.Model.BaselineLst(b)}");

            var cam = Object.FindFirstObjectByType<OrbitCamera>();
            float yaw = cam.Yaw;
            tools.StartCoroutine(tools.Flythrough(6));
            yield return null;
            float t = 0f;
            while (tools.Capturing && t < 20f) { t += Time.unscaledDeltaTime; yield return null; }
            byte[] avi = tools.LastVideo != null && File.Exists(tools.LastVideo) ? File.ReadAllBytes(tools.LastVideo) : new byte[0];
            string Four(int i) => avi.Length > i + 4 ? System.Text.Encoding.ASCII.GetString(avi, i, 4) : "";
            bool idx = avi.Length > 0 && System.Text.Encoding.ASCII.GetString(avi).Contains("idx1");
            Check("v1.12 export: the flythrough is a 6-frame Motion-JPEG AVI, and the panels and camera come back",
                  Four(0) == "RIFF" && Four(8) == "AVI " && Four(112) == "MJPG" && idx && tools.LastVideoFrames == 6 &&
                  System.BitConverter.ToInt32(avi, 4) == avi.Length - 8 && tools.Open && Mathf.Abs(cam.Yaw - yaw) < 0.01f &&
                  Time.captureFramerate == 0,
                  $"{avi.Length} bytes, {tools.LastVideoFrames} frames, {Four(0)}/{Four(8)}/{Four(112)}");
            tools.SetOpen(false);
            PlanDashboard.ExportDir = keepDir;
            yield return null;
        }

        IEnumerator SpotCheckMode(DistrictView d, DistrictUI ui)
        {
            var spot = ui.GetComponent<SpotCheck>();
            string keepDir = SpotCheck.Dir;
            SpotCheck.Dir = Path.Combine(Application.temporaryCachePath, "selftest_v112_spot");
            if (Directory.Exists(SpotCheck.Dir)) Directory.Delete(SpotCheck.Dir, true);
            spot.Reload();
            d.SetMode(ViewMode.Materials);
            yield return null;
            spot.Begin(seed: 1);
            yield return null;
            int b = spot.Current;
            Check("v1.12 spot check: a block from straight above on the photo, buildings hidden, no material colours",
                  spot.Running && b >= 0 && d.Model.IsValid(b) && !d.BuildingsShown && d.PhotoGround == d.HasPhoto &&
                  d.Mode == ViewMode.Heat && Find(SpotCheck.PanelName).activeInHierarchy, $"block {b}");
            var right = spot.ModelCover(b);
            Button(SpotCheck.AnswerPrefix + right).onClick.Invoke();
            int b2 = spot.Current;
            var wrong = (SpotCheck.Cover)(((int)spot.ModelCover(b2) + 1) % 4);
            Button(SpotCheck.AnswerPrefix + wrong).onClick.Invoke();
            Button(SpotCheck.SkipName).onClick.Invoke();
            Button(SpotCheck.StopName).onClick.Invoke();
            yield return null;
            var saved = File.Exists(spot.FilePath) ? JsonUtility.FromJson<SpotCheck.Record>(File.ReadAllText(spot.FilePath)) : null;
            Check("v1.12 spot check: answers are saved, the tally goes to the trust line, and the map comes back",
                  saved != null && saved.answers.Count == 2 && saved.answers[0].user == saved.answers[0].model &&
                  d.Data.TrustLine.Contains("1 of 2") && !spot.Running && d.BuildingsShown && d.Mode == ViewMode.Materials &&
                  !Find(SpotCheck.PanelName).activeInHierarchy, saved == null ? "no file" : $"{saved.answers.Count} answers; {d.Data.TrustLine}");
            SpotCheck.Dir = keepDir;
            spot.Reload();
            d.SetMode(ViewMode.Heat);
            yield return Settle(d);
        }
    }
}
