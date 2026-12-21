using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoolCairo
{
    // ROOF PAINT: white or cooling paint, in the PAINT panel and the plan results. Both show the model's choice.
    public partial class PlanDashboard
    {
        public const string RoofPaintPrefix = "RoofPaint_";
        readonly List<(Button white, Button cooling)> _roofPaint = new List<(Button, Button)>();
        InterventionModel _roofPaintModel;

        public void AddRoofPaint(Transform parent)
        {
            var row = Row(parent, "RoofPaintRow", 26, 6);
            Fixed(Label(row, "RoofPaintLabel", L.T("ROOF PAINT"), 10, HudStyle.Muted, mono: true, bold: true).gameObject, 76, 26);
            var white = MakeButton(row, RoofPaintPrefix + RoofCoating.Standard, L.T("White"), 10, out _);
            var cooling = MakeButton(row, RoofPaintPrefix + RoofCoating.CoolingPaint, L.T("Cooling paint"), 10, out _);
            Flex(white.gameObject);
            Flex(cooling.gameObject);
            white.onClick.AddListener(() => _district.Model.Coating = RoofCoating.Standard);
            cooling.onClick.AddListener(() => _district.Model.Coating = RoofCoating.CoolingPaint);
            _roofPaint.Add((white, cooling));
            if (_roofPaintModel == null)
            {
                _roofPaintModel = _district.Model;
                _roofPaintModel.Changed += ShowRoofPaint;
            }
            ShowRoofPaint();
        }

        void ShowRoofPaint()
        {
            foreach (var (white, cooling) in _roofPaint)
            {
                if (white == null || cooling == null) continue;
                Tab(white, !_roofPaintModel.UsesCoolingPaint);
                Tab(cooling, _roofPaintModel.UsesCoolingPaint);
            }
        }
    }
}
