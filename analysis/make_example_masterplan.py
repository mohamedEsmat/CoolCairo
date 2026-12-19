"""The example masterplan drawing that ships with the app (Plan Review).

A made-up compound of 540 x 450 m, drawn the way an architect's CAD file is: one layer per thing,
buildings as outlines or repeated symbols, heights as "G+n" in the layer name or as thickness,
hatched gardens, tree symbols, a frame and notes that are not part of the plan. No map coordinates,
so the app puts it on empty land. Not a real project.

Writes unity/Assets/StreamingAssets/Drawings/Example_compound.dxf. Needs ezdxf, used only here:
    uv run --with ezdxf python make_example_masterplan.py
"""

from __future__ import annotations

from pathlib import Path

import ezdxf

OUT = Path(__file__).parents[1] / "unity/Assets/StreamingAssets/Drawings/Example_compound.dxf"
W, H = 540, 450
ROAD = 10


def main() -> int:
    doc = ezdxf.new("R2010", units=6)  # metres
    doc.header["$TDCREATE"] = doc.header["$TDUPDATE"] = 2461029.5  # same file every time
    msp = doc.modelspace()

    def box(layer: str, x: float, y: float, w: float, h: float, **kw: float) -> None:
        pts = [(x, y), (x + w, y), (x + w, y + h), (x, y + h)]
        msp.add_lwpolyline(pts, close=True, dxfattribs={"layer": layer, **kw})

    def lawn(layer: str, x: float, y: float, w: float, h: float) -> None:
        hatch = msp.add_hatch(color=3, dxfattribs={"layer": layer})
        hatch.paths.add_polyline_path([(x, y), (x + w, y), (x + w, y + h), (x, y + h)])

    villa = doc.blocks.new("VILLA-A")  # L-shaped, 190 m2, drawn as single lines
    pts = [(0, 0), (16, 0), (16, 9), (9, 9), (9, 15), (0, 15)]
    for a, b in zip(pts, pts[1:] + pts[:1], strict=True):
        villa.add_line(a, b, dxfattribs={"layer": "0"})
    doc.blocks.new("TREE-ROUND").add_circle((0, 0), 2.5)

    def tree(x: float, y: float) -> None:
        msp.add_blockref("TREE-ROUND", (x, y), dxfattribs={"layer": "L-TREES"})

    box("SITE_BOUNDARY", 0, 0, W, H)
    # Streets: a loop inside the fence, and cross streets between the rows of villas.
    for x, y, w, h in (
        (60, 60, W - 120, ROAD),
        (60, H - 70, W - 120, ROAD),
        (60, 70, ROAD, H - 140),
        (W - 70, 70, ROAD, H - 140),
        (265, 0, ROAD, 60),
    ):
        box("A-ROAD-ASPHALT", x, y, w, h)
    streets = (150, 300)
    for y in streets:
        msp.add_line((70, y), (W - 70, y), dxfattribs={"layer": "A-ROAD-ASPHALT"})
    box("A-PARKING", 290, 12, 110, 38)
    # Apartments along the fence: bars with a gap, G+4 at the sides and G+6 along the north street.
    for k in range(7):
        box("A-BLDG-APARTMENTS G+4", 12, 70 + k * 46, 36, 34)
        box("A-BLDG-APARTMENTS G+4", W - 48, 70 + k * 46, 36, 34)
    for k in range(10):
        box("A-BLDG-TOWERS G+6", 66 + k * 42, H - 48, 30, 32)
    # Villas in four rows facing two cross streets; the middle of the site is a park.
    for y, flip in ((118, 1), (160, -1), (268, 1), (310, -1)):
        for k in range(14):
            x = 82 + k * 27
            if 215 < x < 315 and y in (160, 268):
                continue  # the park reaches in here
            msp.add_blockref(
                "VILLA-A",
                (x, y if flip > 0 else y + 15),
                dxfattribs={"layer": "A-BLDG-VILLAS G+1", "yscale": flip},
            )
            tree(x + 21, y + 7)
    lawn("L-PARK", 90, 192, W - 180, 64)
    lawn("L-PARK", 222, 170, 92, 22)
    lawn("L-PARK", 222, 256, 92, 30)
    box("A-BLDG-CLUBHOUSE", 250, 210, 36, 24, thickness=7)
    for k in range(12):
        tree(100 + k * 30, 200)
        tree(100 + k * 30, 248)
    lawn("L-GARDEN", 66, 84, 400, 20)
    for k in range(13):
        tree(76 + k * 31, 64 + 12)
    msp.add_lwpolyline([(-60, -60), (W + 60, -60), (W + 60, H + 60), (-60, H + 60)], close=True,
                       dxfattribs={"layer": "TITLE-FRAME"})  # fmt: skip
    msp.add_text("EXAMPLE COMPOUND, NOT A REAL PROJECT", height=8, dxfattribs={"layer": "A-TEXT"})
    OUT.parent.mkdir(parents=True, exist_ok=True)
    doc.saveas(OUT)
    print(OUT, OUT.stat().st_size)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
