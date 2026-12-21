using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CoolCairo
{
    // Everything known about one block, in a big readable window (app v1.6). The hover card keeps
    // five or six lines; I (or DETAILS on a pinned card) opens this. Sections: heat, people,
    // surfaces (bars drawn here, no image), streets and help nearby, data. × or Esc closes it.
    public class BlockDetails : MonoBehaviour
    {
        public const string PanelName = "BlockDetails", CloseName = "BlockDetailsClose", TitleName = "BlockDetailsTitle";
        public const string HeatText = "BlockDetailsHeat", PeopleText = "BlockDetailsPeople", StreetsText = "BlockDetailsStreets",
                            DataText = "BlockDetailsData", BarPrefix = "BlockDetailsBar_";

        DistrictView _district;
        DistrictUI _ui;
        PlanDashboard _dash;
        RectTransform _backdrop, _panel, _heatColumn, _bars;
        TextMeshProUGUI _title, _heat, _people, _streets, _data;
        readonly List<(RectTransform fill, TextMeshProUGUI label, TextMeshProUGUI value)> _barRows =
            new List<(RectTransform, TextMeshProUGUI, TextMeshProUGUI)>();

        public bool Open => _backdrop != null && _backdrop.gameObject.activeSelf;
        public int Block { get; private set; } = -1;
        public string AllText => string.Join("\n", new[] { _heat, _people, _streets, _data }.Select(t => t.text));

        public void Init(DistrictView district, DistrictUI ui, PlanDashboard dash)
        {
            _district = district;
            _ui = ui;
            _dash = dash;
            Build();
            district.Model.Changed += () => { if (Open) Refresh(); };
            _backdrop.gameObject.SetActive(false);
        }

        // A full-screen dimmed layer drawn above the HUD (its own sorting order), for windows.
        public static RectTransform Modal(PlanDashboard dash, Transform root, string name, int order, System.Action onBackdropClick)
        {
            var img = dash.Img(root, name, new Color(0.01f, 0.02f, 0.04f, 0.72f));
            img.raycastTarget = true;
            var rt = img.rectTransform;
            PlanDashboard.Overlay(rt);
            var canvas = img.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = order;
            img.gameObject.AddComponent<GraphicRaycaster>();
            var b = img.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => onBackdropClick());
            return rt;
        }

        void Build()
        {
            var root = (RectTransform)transform;
            // A dark full-screen backdrop above every other panel: the window reads on its own and
            // nothing behind it can be clicked; a click on the backdrop closes it.
            _backdrop = Modal(_dash, root, PanelName + "Backdrop", 100, Close);
            _panel = _dash.Glass(_backdrop, PanelName);
            _panel.GetComponent<Image>().color = new Color(0.035f, 0.06f, 0.09f, 0.98f);
            _panel.gameObject.AddComponent<ClickSink>();   // clicks inside do not reach the backdrop
            _panel.anchorMin = _panel.anchorMax = _panel.pivot = new Vector2(0.5f, 0.5f);
            _panel.anchoredPosition = new Vector2(0, -20);
            _panel.sizeDelta = new Vector2(900, 0);
            PlanDashboard.Column(_panel.gameObject, new RectOffset(24, 24, 16, 18), 10, fit: true);

            var head = PlanDashboard.Row(_panel, "BlockDetailsHead", 26, 8);
            _title = _dash.Label(head, TitleName, "", 14, HudStyle.ChromeBright, mono: true, bold: true);
            _title.characterSpacing = 2;
            PlanDashboard.Flex(_title.gameObject);
            var close = _dash.MakeButton(head, CloseName, "×", 14, out _);
            PlanDashboard.Fixed(close.gameObject, 32, 26);
            close.onClick.AddListener(Close);

            var cols = new GameObject("BlockDetailsColumns", typeof(RectTransform)).GetComponent<RectTransform>();
            cols.SetParent(_panel, false);
            var h = cols.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 28;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = false;

            _heatColumn = ColumnIn(cols, "BlockDetailsLeft");
            _dash.Section(_heatColumn, L.T("HEAT"));
            _heat = Body(_heatColumn, HeatText);
            _dash.Section(_heatColumn, L.T("PEOPLE"));
            _people = Body(_heatColumn, PeopleText);

            var right = ColumnIn(cols, "BlockDetailsRight");
            _dash.Section(right, L.T("WHAT THE BLOCK IS MADE OF"));
            _bars = new GameObject("BlockDetailsBars", typeof(RectTransform)).GetComponent<RectTransform>();
            _bars.SetParent(right, false);
            PlanDashboard.Column(_bars.gameObject, new RectOffset(0, 0, 0, 0), 4, fit: false);
            _dash.Section(right, L.T("STREETS AND HELP NEARBY"));
            _streets = Body(right, StreetsText);
            _dash.Section(right, L.T("DATA"));
            _data = Body(right, DataText);

            var keys = _dash.Label(_panel, "BlockDetailsKeys", L.T("ESC OR × TO CLOSE"), 10, HudStyle.Muted, mono: true,
                                   align: TextAlignmentOptions.MidlineRight);
            PlanDashboard.Fixed(keys.gameObject, -1, 14);
        }

        RectTransform ColumnIn(Transform parent, string name)
        {
            var c = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            c.SetParent(parent, false);
            PlanDashboard.Column(c.gameObject, new RectOffset(0, 0, 0, 0), 6, fit: false);
            PlanDashboard.Layout(c.gameObject).flexibleWidth = 1;
            PlanDashboard.Layout(c.gameObject).preferredWidth = 400;
            return c;
        }

        TextMeshProUGUI Body(Transform parent, string name)
        {
            var t = _dash.Label(parent, name, "", 13, HudStyle.Text, wrap: true, align: TextAlignmentOptions.TopLeft);
            t.lineSpacing = 6;
            t.overflowMode = TextOverflowModes.Overflow;
            return t;
        }

        public void Show(int block)
        {
            if (block < 0 || !_district.Model.IsValid(block)) return;
            Block = block;
            _backdrop.gameObject.SetActive(true);
            Refresh();
        }

        public void Close()
        {
            _backdrop.gameObject.SetActive(false);
            Block = -1;
        }

        void Update()
        {
            if (!Open) return;
            if (Input.GetKeyDown(KeyCode.Escape)) Close();
        }

        void Refresh()
        {
            int h = Block;
            var d = _district.Data;
            var model = _district.Model;
            var b = d.blocks;
            _title.text = L.F($"⌜ BLOCK {h:0000} ⌝   ROW {h / d.cols:00} · COLUMN {h % d.cols:00}");

            float t0 = model.BaselineLst(h), t1 = model.Lst(h);
            string temp = L.F($"<b>{t0:0.0} °C</b>");
            if (t1 < t0 - 0.01f)
            {
                temp += L.F($" → <color=#4CD08A><b>{t1:0.0} °C</b></color> with the plan");
                if (model.HasRanges)
                {
                    var (dw, ds) = model.DeltaRange(h);
                    if (Mathf.Abs(dw - ds) >= 0.05f) temp += L.F($" <color=#8FA3BF>(range {t0 + dw:0.0}–{t0 + ds:0.0})</color>");
                }
            }
            var heat = new List<string>
            {
                L.F($"Surface temperature {temp}"),
                _ui.CompareText(h),
                _ui.HeatIslandText(h),
            };
            string spread = _ui.SpreadText(h);
            if (spread.Length > 0) heat.Add(spread);
            float roof = model.PaintedRoofDelta(h);
            if (roof < 0f)
                heat.Add(L.F($"The painted roofs themselves: about <color=#4CD08A><b>{-roof:0} °C cooler</b></color> in full sun <color=#8FA3BF>(field trials)</color>"));
            if (model.Share(Intervention.ShadeCanopy, h) >= 0.01f && model.ShadedFrac(h) > 0f)
                heat.Add(L.F($"Ground under the canopies: <color=#4CD08A><b>{InterventionModel.ShadedGroundLow:0}–{InterventionModel.ShadedGroundHigh:0} °C cooler</b></color> at the hottest hours <color=#8FA3BF>(tests in Phoenix)</color>"));
            heat.Add(L.T("<size=90%><color=#8FA3BF>Surface, not air, temperature: the summer median of clear Landsat scenes. Typical block = median of the area's urban blocks; % = of the blocks in this district.</color></size>"));
            _heat.text = string.Join("\n", heat);
            _ui.PlaceSpreadIn(_heatColumn, _heat.transform.GetSiblingIndex() + 1);

            float e0 = model.Exposure(h, false), e1 = model.Exposure(h);
            string expo = e1 < e0 - 0.5f ? $"{e0:N0} → <color=#4CD08A>{e1:N0}</color>" : $"{e0:N0}";
            var people = new List<string>
            {
                L.F($"Residents <b>{model.Residents(h):N0}</b>"),
                L.F($"Heat exposure <b>{expo}</b> person·°C <color=#8FA3BF>(residents × °C above the typical block)</color>"),
            };
            string vul = DistrictUI.VulnerabilityText(d, h);
            if (vul.Length > 0) people.Add(vul);
            _people.text = string.Join("\n", people);

            ShowBars(DistrictUI.Materials(d, model, h));

            var streets = new List<string>();
            string room = DistrictUI.RoomText(d, h);
            if (room.Length > 0) streets.Add(room);
            if (d.HasGrowth && b.builtFirst[h] >= 0f && b.builtLast[h] >= 0f)
                streets.Add(L.F($"Building cover {d.growth.firstYear} → {d.growth.lastYear}: {b.builtFirst[h]:P0} → {b.builtLast[h]:P0}"));
            if (streets.Count == 0) streets.Add(L.T("<color=#8FA3BF>No street or growth data for this city.</color>"));
            _streets.text = string.Join("\n", streets);

            var data = new List<string>();
            string trust = DistrictUI.ConfidenceText(d, h);
            if (trust.Length > 0) data.Add(trust);
            string note = DistrictUI.TreatNote(model, d, h);
            if (note.Length > 0) data.Add(note);
            data.Add(L.F($"<color=#8FA3BF>Materials from {(model.UsesEnmap ? L.T("EnMAP hyperspectral (30 m), averaged over the 90 m block") : L.T("Sentinel-2 (10 m)"))}.</color>"));
            _data.text = string.Join("\n", data);
        }

        void ShowBars(IReadOnlyList<(string name, float share)> parts)
        {
            while (_barRows.Count < parts.Count) _barRows.Add(BarRow(_barRows.Count));
            for (int i = 0; i < _barRows.Count; i++)
            {
                var (fill, label, value) = _barRows[i];
                bool on = i < parts.Count;
                fill.parent.parent.gameObject.SetActive(on);
                if (!on) continue;
                label.text = L.T(parts[i].name);   // a material class name (DistrictUI.Materials)
                value.text = $"{parts[i].share:P0}";
                fill.anchorMax = new Vector2(Mathf.Clamp01(parts[i].share), 1);
            }
        }

        (RectTransform, TextMeshProUGUI, TextMeshProUGUI) BarRow(int i)
        {
            var row = PlanDashboard.Row(_bars, BarPrefix + i, 18, 8);
            var label = _dash.Label(row, "Name", "", 12, HudStyle.Text);
            PlanDashboard.Fixed(label.gameObject, 130, 18);
            var track = _dash.Img(row, "Track", new Color(1f, 1f, 1f, 0.06f));
            PlanDashboard.Flex(track.gameObject);
            var fill = _dash.Img(track.transform, "Fill", HudStyle.ChromeBright).rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0, 1);
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            var value = _dash.Label(row, "Value", "", 12, HudStyle.Text, mono: true, align: TextAlignmentOptions.MidlineRight);
            PlanDashboard.Fixed(value.gameObject, 48, 18);
            return (fill, label, value);
        }
    }
}
