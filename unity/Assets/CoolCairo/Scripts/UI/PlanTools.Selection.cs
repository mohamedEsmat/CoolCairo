using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // Lasso selection (app v1.5): LASSO (or L), then draw round blocks on the map with the left
    // mouse. The blocks whose centres fall inside are selected and outlined, the three result
    // cards count only them until the selection is cleared (CLEAR or Esc), and the current measure
    // can be painted on all of them at once (one undo step).
    public partial class PlanTools
    {
        public const string LassoButton = "ToolsLasso", ClearButton = "ToolsClear", PaintButton = "ToolsPaintSelection";
        public const string SelectionText = "ToolsSelectionText";
        static readonly Color SelectionColor = new Color(0.31f, 0.84f, 1f);

        public bool LassoArmed { get; private set; }
        public IReadOnlyList<int> Selection => _selection;
        readonly List<int> _selection = new List<int>();
        readonly List<Vector3> _lasso = new List<Vector3>();
        LineRenderer _line;
        bool _drawing;
        Button _lassoButton, _paintButton;
        TextMeshProUGUI _selectionText, _paintLabel;
        readonly Plane _ground = new Plane(Vector3.up, Vector3.zero);

        partial void BuildSelection(RectTransform panel)
        {
            _dash.Section(panel, L.T("SELECT BLOCKS"));
            var row = PlanDashboard.Row(panel, "ToolsSelectRow", 26, 6);
            _lassoButton = _dash.MakeButton(row, LassoButton, L.T("Lasso (L)"), 10, out _);
            PlanDashboard.Flex(_lassoButton.gameObject);
            _lassoButton.onClick.AddListener(() => ArmLasso(!LassoArmed));
            var clear = _dash.MakeButton(row, ClearButton, L.T("Clear"), 10, out _);
            PlanDashboard.Fixed(clear.gameObject, 80, 26);
            clear.onClick.AddListener(ClearSelection);
            _selectionText = _dash.Label(panel, SelectionText, "", 10, HudStyle.Muted, wrap: true);
            _paintButton = _dash.MakeButton(panel, PaintButton, "", 10, out _paintLabel);
            PlanDashboard.Fixed(_paintButton.gameObject, -1, 26);
            _paintButton.onClick.AddListener(PaintSelection);

            _line = new GameObject("LassoLine", typeof(LineRenderer)).GetComponent<LineRenderer>();
            _line.transform.SetParent(_district.transform, false);
            var ground = _district.transform.Find("Ground")?.GetComponent<MeshRenderer>()?.sharedMaterial;
            _line.material = new Material(ground != null ? ground.shader : Shader.Find("Universal Render Pipeline/Unlit"));
            _line.material.color = SelectionColor;
            if (_line.material.HasProperty("_BaseColor")) _line.material.SetColor("_BaseColor", SelectionColor);
            _line.material.mainTexture = Texture2D.whiteTexture;
            if (_line.material.HasProperty("_BaseMap")) _line.material.SetTexture("_BaseMap", Texture2D.whiteTexture);
            _line.widthMultiplier = 6f;
            _line.useWorldSpace = true;
            _line.positionCount = 0;
            _line.loop = true;
            ShowSelection();
        }

        public void ArmLasso(bool on)
        {
            LassoArmed = on;
            InterventionBrush.Suspended = on;   // the left mouse draws, it does not paint
            _drawing = false;
            // A new lasso starts clean; the drawn outline stays with its selection until cleared.
            if (on || _selection.Count == 0) { _lasso.Clear(); _line.positionCount = 0; }
            ShowSelection();
        }

        Intervention _shownTool;

        partial void UpdateSelection()
        {
            if (_line == null) return;
            if (_brush.Tool != _shownTool) { _shownTool = _brush.Tool; ShowSelection(); }
            if (!DistrictUI.Typing && Input.GetKeyDown(KeyCode.L)) ArmLasso(!LassoArmed);
            if (Input.GetKeyDown(KeyCode.Escape) && !DistrictUI.Typing && _ui.PinnedBlock < 0 &&
                (_drill == null || _drill.Shown == KpiDrill.Card.None))
            {
                if (LassoArmed) ArmLasso(false);
                else if (_selection.Count > 0) ClearSelection();
            }
            if (!LassoArmed) return;
            var cam = Camera.main;
            if (cam == null) return;
            if (!_drawing && Input.GetMouseButtonDown(0) && !DistrictUI.PointerOverUI && !Input.GetKey(KeyCode.LeftAlt))
            {
                _drawing = true;
                _lasso.Clear();
            }
            if (!_drawing) return;
            if (Input.GetMouseButton(0))
            {
                var ray = cam.ScreenPointToRay(Input.mousePosition);
                if (_ground.Raycast(ray, out float dist))
                {
                    var p = ray.GetPoint(dist);
                    if (_lasso.Count == 0 || (p - _lasso[_lasso.Count - 1]).sqrMagnitude > 64f) AddLassoPoint(p);
                }
                return;
            }
            _drawing = false;   // released: close the loop and select
            SelectInside(_lasso);
            ArmLasso(false);
        }

        void AddLassoPoint(Vector3 p)
        {
            _lasso.Add(p);
            _line.positionCount = _lasso.Count;
            _line.SetPosition(_lasso.Count - 1, p + Vector3.up * 3f);
        }

        // Blocks (with a temperature) whose centre lies inside the polygon, in world XZ.
        public void SelectInside(IList<Vector3> polygon)
        {
            if (polygon != null && !ReferenceEquals(polygon, _lasso))
            {
                _lasso.Clear();
                foreach (var p in polygon) AddLassoPoint(p);
            }
            var d = _district.Data;
            var inside = new List<int>();
            if (polygon != null && polygon.Count >= 3)
                for (int b = 0; b < d.BlockCount; b++)
                    if (_district.Model.IsValid(b) && Contains(polygon, d.BlockCentre(b))) inside.Add(b);
            SetSelection(inside);
        }

        static bool Contains(IList<Vector3> poly, Vector3 p)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].z > p.z) != (poly[j].z > p.z) &&
                    p.x < (poly[j].x - poly[i].x) * (p.z - poly[i].z) / (poly[j].z - poly[i].z) + poly[i].x)
                    c = !c;
            return c;
        }

        public void SetSelection(IEnumerable<int> blocks)
        {
            _selection.Clear();
            if (blocks != null) _selection.AddRange(blocks.Distinct().OrderBy(b => b));
            _highlight?.Mark(_selection, SelectionColor);
            _ui.SetScope(_selection.Count > 0 ? _selection : null);
            if (_selection.Count == 0) _line.positionCount = 0;
            ShowSelection();
        }

        public void ClearSelection() => SetSelection(null);

        // The current measure on every selected block, at full share; one undo step.
        public void PaintSelection()
        {
            if (_selection.Count == 0) return;
            var model = _district.Model;
            model.SaveUndo();
            model.Batch(() => { foreach (int b in _selection) model.Apply(_brush.Tool, b, 1f); });
        }

        partial void ModelChangedSelection() => ShowSelection();

        void ShowSelection()
        {
            if (_selectionText == null) return;
            _dash.Tab(_lassoButton, LassoArmed);
            _paintButton.gameObject.SetActive(_selection.Count > 0);
            if (LassoArmed)
            {
                _selectionText.text = L.T("<color=#E6F1FF>Draw round blocks with the left mouse.</color> Esc cancels; painting is off meanwhile.");
                return;
            }
            if (_selection.Count == 0)
            {
                _selectionText.text = L.T("Lasso blocks on the map: the result cards then count only them.");
                return;
            }
            var model = _district.Model;
            float res = _selection.Sum(model.Residents);
            float e0 = _selection.Sum(b => model.Exposure(b, false)), e1 = _selection.Sum(b => model.Exposure(b));
            float t0 = _selection.Average(model.BaselineLst), t1 = _selection.Average(model.Lst);
            string pct = e0 > 0f && e1 < e0 - 0.5f ? $" (−{100f * (e0 - e1) / e0:0}%)" : "";
            _selectionText.text = L.F($"<color=#E6F1FF>{_selection.Count} blocks selected</color> · {res:N0} residents") + "\n" +
                                  L.F($"heat exposure {e0:N0} → {e1:N0} person·°C{pct}") + "\n" +
                                  L.F($"mean surface {t0:0.0} → {t1:0.0} °C · the result cards count only these (Esc clears)");
            _paintLabel.text = L.F($"▶  Paint all {_selection.Count}: {L.T(PlanSummary.MeasureNames[(int)_brush.Tool]).ToLowerInvariant()}");
        }
    }
}
