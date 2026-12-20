using System.Collections;
using System.Collections.Generic;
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
            yield return ShortCardAndDetails(d, ui);
            yield return Menu(d);
            yield return Charts(d, ui);
            yield return CameraPresets(d);
        }

        // Analysis charts are drawn in the app from charts.json; maps stay pictures.
        IEnumerator Charts(DistrictView d, DistrictUI ui)
        {
            Check("v1.6 charts: Cairo's chart data loads (fit, EnMAP fit, measures, hyperspectral, growth)",
                  ui.Charts != null && ui.Charts.fit.Has && ui.Charts.fitEnmap.Has && ui.Charts.interventions.Has &&
                  ui.Charts.hyperspectral.Has && ui.Charts.growth.Has &&
                  Mathf.Abs(ui.Charts.fitEnmap.r2 - d.Data.enmap.r2Enmap) < 0.005f && // The Sentinel-2 fit chart is the straight-line model; v1.11 keeps its score as linearR2SpatialCv.
                  Mathf.Abs(ui.Charts.fit.r2 - (d.Data.model.IsV3 ? d.Data.model.linearR2SpatialCv : d.Data.model.r2SpatialCv)) < 0.005f,
                  ui.Charts == null ? "missing" : $"fit {ui.Charts.fit.r2}, enmap {ui.Charts.fitEnmap.r2}");
            var seen = new Dictionary<ChartView.Kind, (int bars, int cells)>();
            int pictures = 0, pictureShownAsChart = 0;
            var image = Find(HudStyle.FigureImage).GetComponent<RawImage>();
            foreach (var mode in new[] { ViewMode.Materials, ViewMode.Heat, ViewMode.Risk, ViewMode.Growth })
            {
                d.SetMode(mode);
                yield return null;
                Button(HudStyle.FiguresButton).onClick.Invoke();
                yield return null;
                for (int page = 0; page < 8; page++)
                {
                    yield return null;
                    var kind = ui.Chart.Shown;
                    if (kind == ChartView.Kind.None) { pictures++; if (!image.enabled) pictureShownAsChart++; }
                    else seen[kind] = (ui.Chart.Bars, ui.Chart.Cells);
                    var next = Button(HudStyle.FigureNext);
                    if (!next.gameObject.activeSelf || !next.interactable) break;
                    next.onClick.Invoke();
                }
                Button(HudStyle.FigureClose).onClick.Invoke();
                yield return null;
            }
            d.SetMode(ViewMode.Heat);
            string Got() => string.Join(", ", seen.Select(kv => $"{kv.Key} {kv.Value.bars}/{kv.Value.cells}"));
            bool fit = seen.TryGetValue(d.Model.UsesEnmap ? ChartView.Kind.FitEnmap : ChartView.Kind.Fit, out var f) && f.cells > 50;
            bool hyper = seen.TryGetValue(ChartView.Kind.Hyperspectral, out var h) && h.bars == ui.Charts.hyperspectral.rows.Length * ui.Charts.hyperspectral.tilesM.Length;
            bool measures = (seen.TryGetValue(ChartView.Kind.InterventionsEnmap, out var m) || seen.TryGetValue(ChartView.Kind.Interventions, out m)) && m.bars == 5;
            bool growth = seen.TryGetValue(ChartView.Kind.Growth, out var g) && g.bars == ui.Charts.growth.years.Length + ui.Charts.growth.classes.Length;
            Check("v1.6 charts: model fit, hyperspectral, measures and growth are drawn in the app", fit && hyper && measures && growth, Got());
            bool surfaceAir = ui.Charts.surfaceAir != null && ui.Charts.surfaceAir.Has &&
                              seen.TryGetValue(ChartView.Kind.SurfaceAir, out var sa) && sa.bars == 49;
            Check("v1.11 surface vs air: the summer-day chart (air, ground, surface at the pass) is drawn in the Heat view",
                  surfaceAir, ui.Charts.surfaceAir == null ? "no data" : Got());
            Check("v1.6 charts: the analysis window draws above the slim dock",
                  Find(HudStyle.FigurePopup).transform.GetSiblingIndex() > Find(GameDock.DockName).transform.GetSiblingIndex());
            Button(HudStyle.FiguresButton).onClick.Invoke();
            yield return null;
            var chart = ui.Chart;
            bool swipe = chart.Shown == ChartView.Kind.Swipe && Find(ChartView.SwipeHandle) != null;
            chart.SetSwipe(0.25f);
            var mask = (RectTransform)Find("CompareMask").transform;
            bool moved = Mathf.Approximately(mask.anchorMin.x, 0.25f) && Mathf.Approximately(chart.SwipeAt, 0.25f);
            var layer = (Texture2D)Find("CompareMask").GetComponentInChildren<RawImage>().texture;
            int probe = Enumerable.Range(0, d.Data.BlockCount).First(d.Model.IsValid);
            Color32 want = d.GroundShown(probe), got = layer.GetPixel(probe % d.Data.cols, probe / d.Data.cols);
            bool colours = layer.width == d.Data.cols && layer.height == d.Data.rows && Mathf.Abs(want.r - got.r) <= 1 && Mathf.Abs(want.g - got.g) <= 1;
            Button(HudStyle.FigureClose).onClick.Invoke();
            yield return null;
            Check("v1.6 compare: Analysis maps opens on the satellite photo vs the view's layer; the line moves; the layer is the map's colours",
                  ui.DistrictPhoto != null && swipe && moved && colours, $"photo {ui.DistrictPhoto != null}, swipe {swipe}, moved {moved}, colours {colours}");
            // 4C: the photo as the ground.
            var photoButton = Find(DistrictUI.PhotoButtonName);
            var groundMat = d.transform.Find("Ground").GetComponent<MeshRenderer>().sharedMaterial;
            bool offAtStart = !d.PhotoGround && groundMat.GetFloat("_PhotoMix") < 0.01f;
            photoButton.GetComponent<Button>().onClick.Invoke();
            yield return null;
            bool on = d.PhotoGround && groundMat.GetFloat("_PhotoMix") > 0.99f && groundMat.GetTexture("_PhotoMap") == ui.DistrictPhoto &&
                      photoButton.GetComponentInChildren<TMPro.TextMeshProUGUI>().text.EndsWith("ON");
            photoButton.GetComponent<Button>().onClick.Invoke();
            yield return null;
            Check("v1.6 photo ground: the button puts the satellite photo under the blocks and takes it away",
                  photoButton.activeSelf && offAtStart && on && !d.PhotoGround && groundMat.GetFloat("_PhotoMix") < 0.01f,
                  $"active {photoButton.activeSelf}, off {offAtStart}, on {on}, after {d.PhotoGround}");
            Check("v1.6 charts: the maps stay pictures", pictures >= 3 && pictureShownAsChart == 0, $"{pictures} pictures, {pictureShownAsChart} hidden");
        }

        // MENU: confidence, notes, controls and settings in one window; the sidebar keeps the views.
        // Camera presets: TOP looks straight down, north up, with the whole district on screen; 3D returns to the start view.
        IEnumerator CameraPresets(DistrictView d)
        {
            var orbit = Object.FindAnyObjectByType<OrbitCamera>();
            var cam = orbit.GetComponent<Camera>();
            float pitch0 = orbit.StartPitch, dist0 = orbit.StartDistance;
            Find(GameDock.CameraPrefix + OrbitCamera.Preset.Top).GetComponent<Button>().onClick.Invoke();
            yield return new WaitForSeconds(1.2f);
            float w = d.Data.cols * d.Data.blockSize, h = d.Data.rows * d.Data.blockSize;
            bool whole = new[] { Vector3.zero, new Vector3(w, 0, 0), new Vector3(0, 0, h), new Vector3(w, 0, h) }.All(c =>
            {
                var v = cam.WorldToViewportPoint(d.transform.TransformPoint(c));
                return v.z > 0 && v.x > 0 && v.x < 1 && v.y > 0 && v.y < 1;
            });
            bool top = orbit.Pitch > 88f && Mathf.Abs(Mathf.DeltaAngle(orbit.Yaw, 0f)) < 0.5f && orbit.Current == OrbitCamera.Preset.Top;
            Check("v1.6 camera: TOP looks straight down, north up, the whole district on screen",
                  top && whole, $"pitch {orbit.Pitch:0.0}, yaw {orbit.Yaw:0.0}, whole {whole}, current {orbit.Current}");
            yield return new WaitForSeconds(7f);
            Check("v1.6 camera: the top view does not drift", Mathf.Abs(Mathf.DeltaAngle(orbit.Yaw, 0f)) < 0.5f, $"yaw {orbit.Yaw:0.0}");
            Find(GameDock.CameraPrefix + OrbitCamera.Preset.Low).GetComponent<Button>().onClick.Invoke();
            yield return new WaitForSeconds(1.2f);
            bool low = orbit.Pitch < 30f && orbit.Distance < dist0;
            Find(GameDock.CameraPrefix + OrbitCamera.Preset.Overview).GetComponent<Button>().onClick.Invoke();
            yield return new WaitForSeconds(1.2f);
            Check("v1.6 camera: LOW tilts down, 3D glides back to the start view",
                  low && Mathf.Abs(orbit.Pitch - pitch0) < 0.5f && Mathf.Abs(orbit.Distance - dist0) < 1f,
                  $"low {low}, pitch {orbit.Pitch:0.0} vs {pitch0:0.0}, distance {orbit.Distance:0} vs {dist0:0}");
        }

        IEnumerator Menu(DistrictView d)
        {
            var menu = FindFirstObjectByType<GameMenu>();
            Check("v1.6 menu: the sidebar no longer holds model notes, controls or the confidence button",
                  !Find(HudStyle.ModelText).transform.IsChildOf(Find(HudStyle.Sidebar).transform) &&
                  !Find(HudStyle.Controls).transform.IsChildOf(Find(HudStyle.Sidebar).transform) &&
                  !Find(HudStyle.ViewButtonPrefix + ViewMode.Confidence).activeInHierarchy &&
                  Find(HudStyle.ViewButtonPrefix + ViewMode.Heat).activeSelf);
            Button(GameMenu.ButtonName).onClick.Invoke();
            yield return null;
            bool opened = menu.Open;
            var seen = new List<string>();
            foreach (GameMenu.Tab t in System.Enum.GetValues(typeof(GameMenu.Tab)))
            {
                if (!Find(GameMenu.TabPrefix + t).activeSelf) continue;
                Button(GameMenu.TabPrefix + t).onClick.Invoke();
                yield return null;
                if (Find(GameMenu.PagePrefix + t).activeSelf && menu.Shown == t) seen.Add(t.ToString());
            }
            Button(GameMenu.TabPrefix + GameMenu.Tab.Controls).onClick.Invoke();
            yield return null;
            Check("v1.6 menu: MENU opens it; each tab shows its page; notes and keys are inside",
                  opened && seen.Count >= 3 && Find(HudStyle.Controls).activeInHierarchy &&
                  Find(HudStyle.ModelText).transform.IsChildOf(Find(GameMenu.PanelName).transform) &&
                  Text(HudStyle.Controls).Contains("RIGHT-DRAG"), string.Join(",", seen));
            if (d.Data.HasQuality)
            {
                Button(GameMenu.TabPrefix + GameMenu.Tab.Confidence).onClick.Invoke();
                Button(GameMenu.ShowConfidenceName).onClick.Invoke();
                yield return null;
                Check("v1.6 menu: SHOW CONFIDENCE ON THE MAP switches the view and closes the menu",
                      d.Mode == ViewMode.Confidence && !menu.Open);
                d.SetMode(ViewMode.Heat);
            }
            Button(GameMenu.ButtonName).onClick.Invoke();
            Button(GameMenu.CloseName).onClick.Invoke();
            yield return null;
            Check("v1.6 menu: × closes it", !menu.Open);
        }

        // The hover card is short; DETAILS (or I) opens everything in a big window.
        IEnumerator ShortCardAndDetails(DistrictView d, DistrictUI ui)
        {
            var model = d.Model;
            int block = Enumerable.Range(0, d.Data.BlockCount).Where(model.IsValid).OrderByDescending(model.Residents).First();
            ui.PinBlock(block);
            yield return null;
            yield return null;
            string body = Text(HudStyle.TooltipBody);
            int lines = body.Split('\n').Length;
            var details = Find("BlockCardDetails");
            Check("v1.6 block card: at most 7 short lines, with a DETAILS button when pinned",
                  lines <= 7 && details.activeSelf && body.Contains("Surface temperature") && body.Contains("Mostly"),
                  $"{lines} lines: {body}");
            details.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            yield return null;
            var win = ui.Details;
            var bars = Enumerable.Range(0, 6).Select(i => Find(BlockDetails.BarPrefix + i)).Where(g => g != null && g.activeSelf).ToList();
            float sum = DistrictUI.Materials(d.Data, model, block).Sum(m => m.share);
            Check("v1.6 details: opens on the pinned block with heat, people, surfaces as bars, streets and data",
                  win.Open && win.Block == block && Text(BlockDetails.TitleName).Contains($"BLOCK {block:0000}") &&
                  win.AllText.Contains("Surface temperature") && win.AllText.Contains("Residents") &&
                  bars.Count == DistrictUI.Materials(d.Data, model, block).Count && Mathf.Abs(sum - 1f) < 0.05f,
                  $"open {win.Open}, bars {bars.Count}, shares sum {sum:0.00}");
            Check("v1.6 details: the hottest-days box plot sits in the window, not on the card",
                  !d.Data.HasHotDays || Find(DistrictUI.SpreadPlot).transform.IsChildOf(Find(BlockDetails.PanelName).transform));
            Button(BlockDetails.CloseName).onClick.Invoke();
            ui.Unpin();
            yield return null;
            Check("v1.6 details: × closes it", !win.Open);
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
            for (int k = 0; k < 6 && Button("FigureNext").interactable; k++) Button("FigureNext").onClick.Invoke();
            bool last = Alpha("FigurePrev") > 0.99f && Alpha("FigureNext") < 0.5f;
            Check("v1.6 maps: Previous is faded on the first map, Next on the last", first && last,
                  $"first {first}, last {last}");
            Button("FigureClose").onClick.Invoke();
            d.SetMode(mode);
            yield return null;
        }

        // Folding the result cards moves TOOLS up with ASK and PLAN RESULTS.
        // The slim dock opens one panel at a time beside it; a panel opened another way closes the rest.
        IEnumerator ToolsMovesWithFold()
        {
            var dock = FindFirstObjectByType<GameDock>();
            var dash = FindFirstObjectByType<PlanDashboard>();
            dock.Show(null);
            yield return null;
            bool clean = !Find(HudStyle.Sidebar).activeSelf && !Find(HudStyle.Dock).activeSelf && !dash.Open &&
                         Find(HudStyle.Legend).activeSelf && Find(HudStyle.Kpis).activeSelf && !Find(PlanDashboard.ToggleName).activeSelf;
            Button(GameDock.ButtonPrefix + GameDock.Panel.View).onClick.Invoke();
            yield return null;
            bool view = Find(HudStyle.Sidebar).activeSelf && dock.Shown == GameDock.Panel.View;
            Button(GameDock.ButtonPrefix + GameDock.Panel.Paint).onClick.Invoke();
            yield return null;
            bool paint = Find(HudStyle.Dock).activeSelf && !Find(HudStyle.Sidebar).activeSelf;
            dash.SetOpen(true);   // as the P key does
            yield return null;
            yield return null;
            bool plan = dash.Open && !Find(HudStyle.Dock).activeSelf && dock.Shown == GameDock.Panel.Plan;
            var panel = (RectTransform)Find(PlanDashboard.PanelName).transform;
            bool left = Mathf.Approximately(panel.anchorMin.x, 0f) && Mathf.Approximately(panel.anchoredPosition.x, GameDock.PanelX);
            Button(GameDock.ButtonPrefix + GameDock.Panel.Plan).onClick.Invoke();
            yield return null;
            var dockUi = FindFirstObjectByType<GameDock>();
            dockUi.SetOptions(false);
            bool foldedOpts = !Find(DistrictUI.DaysRow).activeInHierarchy && Find(GameDock.OptionsToggle).activeInHierarchy &&
                              Find(DistrictUI.TimeRow).activeInHierarchy;   // morning / night stays in sight
            dockUi.SetOptions(true);
            Check("v1.6 dock: the colour key's option rows fold under MORE OPTIONS", foldedOpts);
            Check("v1.6 dock: the map starts clean; VIEW, PAINT and PLAN open one panel at a time on the left, the same button closes it",
                  clean && view && paint && plan && left && !dash.Open && dock.Shown == null,
                  $"clean {clean}, view {view}, paint {paint}, plan {plan}, left {left}, shown {dock.Shown}");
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
