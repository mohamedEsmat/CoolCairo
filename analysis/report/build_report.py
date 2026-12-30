"""Build the methodology report PDF from the pipeline.

    cd analysis
    uv run python report/build_report.py

Every number is computed by compute.py from the same code the notebooks and the app export use;
figures are drawn by figures.py; app screenshots come from `CoolCairo.exe -screenshots <folder>`.
Output: docs/CoolCairo_Methodology_Report.pdf (figures in docs/report/figures).
"""

from __future__ import annotations

import json
import re
import subprocess
import sys
from collections import Counter
from datetime import date
from pathlib import Path

import pandas as pd
from PIL import Image
from reportlab.lib import colors
from reportlab.lib.enums import TA_LEFT
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib.units import mm
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.platypus import (
    BaseDocTemplate,
    CondPageBreak,
    Frame,
    Image as RLImage,
    KeepTogether,
    ListFlowable,
    ListItem,
    PageBreak,
    PageTemplate,
    Paragraph,
    Spacer,
    Table,
    TableStyle,
)

sys.path.insert(0, str(Path(__file__).parent))
from compute import Results, compute  # noqa: E402
from figures import all_figures  # noqa: E402

from coolcairo.config import EXPORT_DIR, REPO_ROOT  # noqa: E402
from coolcairo.enmap_materials import plan_figures  # noqa: E402
from coolcairo.interventions import high_performance_extra_delta  # noqa: E402

OUT_PDF = REPO_ROOT / "docs" / "CoolCairo_Methodology_Report.pdf"
FIG_DIR = REPO_ROOT / "docs" / "report" / "figures"
SHOT_DIR = REPO_ROOT / "docs" / "report" / "screenshots"
ENMAP_CREDIT = "Contains modified EnMAP data © DLR [2025]"
ENMAP_CREDIT_ALL = "Contains modified EnMAP data © DLR [2022–2025]"
CITY_DIR = REPO_ROOT / "unity" / "Assets" / "CoolCairo" / "Resources" / "Districts"
TEST_CITIES = ("algiers", "casablanca", "dubai", "riyadh")

INK, MUTED, ACCENT, RULE, SHADE = (colors.HexColor(c) for c in
                                   ("#1f2328", "#5f6670", "#2a78d6", "#d9dbde", "#f3f5f8"))

FONTS = Path("C:/Windows/Fonts")
for name, file in (("Arial", "arial.ttf"), ("Arial-Bold", "arialbd.ttf"),
                   ("Arial-Italic", "ariali.ttf"), ("Arial-BoldItalic", "arialbi.ttf")):
    pdfmetrics.registerFont(TTFont(name, str(FONTS / file)))
pdfmetrics.registerFontFamily("Arial", normal="Arial", bold="Arial-Bold", italic="Arial-Italic",
                              boldItalic="Arial-BoldItalic")

BODY = ParagraphStyle("body", fontName="Arial", fontSize=9.5, leading=13.6, textColor=INK,
                      spaceAfter=5, alignment=TA_LEFT)
SMALL = ParagraphStyle("small", parent=BODY, fontSize=8, leading=10.5, textColor=MUTED)
CAPTION = ParagraphStyle("caption", parent=SMALL, spaceBefore=3, spaceAfter=10)
CELL = ParagraphStyle("cell", parent=BODY, fontSize=8.3, leading=10.8, spaceAfter=0)
CELL_HEAD = ParagraphStyle("cellhead", parent=CELL, fontName="Arial-Bold")
H1 = ParagraphStyle("h1", parent=BODY, fontName="Arial-Bold", fontSize=15, leading=19,
                    spaceBefore=14, spaceAfter=7, keepWithNext=1)
H2 = ParagraphStyle("h2", parent=BODY, fontName="Arial-Bold", fontSize=11, leading=14,
                    spaceBefore=9, spaceAfter=4, keepWithNext=1)
TITLE = ParagraphStyle("title", parent=BODY, fontName="Arial-Bold", fontSize=30, leading=34)
SUBTITLE = ParagraphStyle("subtitle", parent=BODY, fontSize=13, leading=18, textColor=MUTED)

PAGE_W, PAGE_H = A4
MARGIN = 20 * mm
TEXT_W = PAGE_W - 2 * MARGIN


def m(v: float, d: int = 2) -> str:
    """Number with a true minus sign."""
    s = f"{v:,.{d}f}"
    return s.replace("-", "−")


def p(text: str, style: ParagraphStyle = BODY) -> Paragraph:
    return Paragraph(text, style)


# Where each cited source can be read; in-text citations and the reference list link here.
LINKS = {
    "wang2020": "https://doi.org/10.1029/2020GL087853",
    "cairo2025": "https://doi.org/10.1038/s41598-025-08574-2",
    "acpa2002": "https://trid.trb.org/View/920184",
    "uae2023": "https://www.sciencedirect.com/science/article/pii/S2214509523001195",
    "hendel2024": "https://arxiv.org/abs/2409.12242",
    "green1988": "https://doi.org/10.1109/36.3001",
    "kraut1999": "https://doi.org/10.1109/78.782198",
    "kruse1993": "https://doi.org/10.1016/0034-4257(93)90013-N",
    "weng2004": "https://doi.org/10.1016/j.rse.2003.11.005",
    "hoerl1970": "https://doi.org/10.1080/00401706.1970.10488634",
    "heinz2001": "https://doi.org/10.1109/36.911111",
    "roberts2017": "https://doi.org/10.1111/ecog.02881",
    "stehman2019": "https://doi.org/10.1016/j.rse.2019.05.018",
    "bland1986": "https://doi.org/10.1016/S0140-6736(86)90837-8",
    "santamouris2014": "https://doi.org/10.1016/j.solener.2012.07.003",
    "polyu2024": "https://www.polyu.edu.hk/rio/news/2024/20240924---polyu-researchers-unveil-novel-"
                 "carbon-dots-driven-green-radiative-cooling-coating/",
    "scmp2026": "https://www.scmp.com/news/china/science/article/3367812/chinese-paint-cuts-wall-"
                "temperature-25-degrees-celsius-summer-test-report",
    "landsat": "https://www.usgs.gov/media/files/landsat-8-collection-2-level-2-science-product-guide",
    "openbuildings": "https://sites.research.google/gr/open-buildings/temporal/",
    "overture": "https://docs.overturemaps.org/guides/buildings/",
    "ghsl": "https://human-settlement.emergency.copernicus.eu/ghs_buH2023.php",
    "worldpop": "https://doi.org/10.5258/SOTON/WP00839",
    "planetary": "https://planetarycomputer.microsoft.com/",
    "enmap": "https://www.enmap.org/",
    "interventions": "https://github.com/mohamedEsmat/CoolCairo/blob/master/docs/intervention_research.md",
    "isd": "https://www.ncei.noaa.gov/products/land-based-station/integrated-surface-database",
    "era5land": "https://doi.org/10.5194/essd-13-4349-2021",
    "workbook": "https://github.com/mohamedEsmat/CoolCairo/blob/master/docs/CoolCairo_Heat_Model_Workbook.pdf",
    "worldcover": "https://doi.org/10.5281/zenodo.7254221",
    "tolan2024": "https://doi.org/10.1016/j.rse.2023.113888",
    "chakraborty2019": "https://doi.org/10.1016/j.jag.2018.09.015",
    "haarsma2016": "https://doi.org/10.5194/gmd-9-4185-2016",
    "openmeteo": "https://open-meteo.com/en/docs/climate-api",
    "hengl2007": "https://doi.org/10.1016/j.cageo.2007.05.001",
}


def cite(text: str, key: str) -> str:
    """A clickable citation or reference, in the report's link colour."""
    return f'<a href="{LINKS[key]}" color="#08708F">{text}</a>'


def bullets(items: list[str]) -> ListFlowable:
    return ListFlowable([ListItem(p(t), leftIndent=12, value="•") for t in items],
                        bulletType="bullet", start="•", leftIndent=12, bulletFontSize=9)


def table(rows: list[list[str]], widths: list[float], shade_first_col: bool = False) -> Table:
    data = [[p(c, CELL_HEAD if i == 0 else CELL) for c in row] for i, row in enumerate(rows)]
    t = Table(data, colWidths=[w * TEXT_W for w in widths], repeatRows=1, hAlign="LEFT")
    style = [
        ("LINEBELOW", (0, 0), (-1, 0), 0.8, INK),
        ("LINEBELOW", (0, 1), (-1, -1), 0.3, RULE),
        ("VALIGN", (0, 0), (-1, -1), "TOP"),
        ("TOPPADDING", (0, 0), (-1, -1), 3), ("BOTTOMPADDING", (0, 0), (-1, -1), 3),
        ("LEFTPADDING", (0, 0), (-1, -1), 4), ("RIGHTPADDING", (0, 0), (-1, -1), 4),
    ]
    if shade_first_col:
        style.append(("BACKGROUND", (0, 1), (0, -1), SHADE))
    t.setStyle(TableStyle(style))
    return t


def figure(path: Path, width: float, caption: str) -> KeepTogether:
    with Image.open(path) as im:
        w, h = im.size
    img = RLImage(str(path), width=width, height=width * h / w)
    img.hAlign = "LEFT"
    return KeepTogether([img, p(caption, CAPTION)])


def callout(paragraphs: list[str]) -> Table:
    t = Table([[[p(x) for x in paragraphs]]], colWidths=[TEXT_W])
    t.setStyle(TableStyle([
        ("BACKGROUND", (0, 0), (-1, -1), SHADE), ("LINEBEFORE", (0, 0), (0, -1), 3, ACCENT),
        ("LEFTPADDING", (0, 0), (-1, -1), 10), ("RIGHTPADDING", (0, 0), (-1, -1), 10),
        ("TOPPADDING", (0, 0), (-1, -1), 7), ("BOTTOMPADDING", (0, 0), (-1, -1), 3),
    ]))
    return t


def screenshot_grid(shots: list[tuple[str, str]]) -> Table:
    col_w = (TEXT_W - 6 * mm) / 2
    cells = []
    for name, caption in shots:
        with Image.open(SHOT_DIR / name) as im:
            w, h = im.size
        img = RLImage(str(SHOT_DIR / name), width=col_w, height=col_w * h / w)
        cells.append([img, p(caption, CAPTION)])
    if len(cells) % 2:
        cells.append("")
    rows = [cells[i:i + 2] for i in range(0, len(cells), 2)]
    t = Table(rows, colWidths=[col_w + 3 * mm] * 2, hAlign="LEFT")
    t.setStyle(TableStyle([("VALIGN", (0, 0), (-1, -1), "TOP"),
                           ("LEFTPADDING", (0, 0), (-1, -1), 0)]))
    return t


def test_cities() -> list[dict]:
    """Headline numbers for each test city, read from the district file the app loads."""
    out = []
    for key in TEST_CITIES:
        d = json.loads((CITY_DIR / f"{key}.json").read_text(encoding="utf-8"))
        b, mdl = d["blocks"], d["model"]
        ref = mdl["heatReferenceC"]
        rows = [(t, n) for v, t, n in zip(b["valid"], b["lstC"], b["population"]) if v]
        lst = sorted(t for t, _ in rows)
        out.append({
            "city": d["city"], "district": d["name"], "n_model": mdl["nBlocks"],
            # App v1.11: the model block holds heat model v3 on Sentinel-2; the straight-line
            # scores stay as linear*.
            "r2": mdl["r2SpatialCv"], "mae": mdl["maeSpatialCv"],
            "r2_lin": mdl.get("linearR2SpatialCv", mdl["r2SpatialCv"]),
            "v3": mdl.get("heatModel") == "v3-sentinel2",
            "lst_median": lst[len(lst) // 2],
            "residents": sum(n for _, n in rows),
            "exposure": sum(n * max(0.0, t - ref) for t, n in rows),
            "hyper": d["hyperspectral"], "growth": d["growth"],
        })
    return out


def git_commit() -> str:
    try:
        out = subprocess.run(["git", "rev-parse", "--short", "HEAD"], cwd=REPO_ROOT,
                             capture_output=True, text=True, check=True)
        dirty = subprocess.run(["git", "status", "--porcelain", "--", "analysis/src",
                                "analysis/config"], cwd=REPO_ROOT, capture_output=True,
                               text=True).stdout.strip()
        return out.stdout.strip() + (" (with uncommitted analysis changes)" if dirty else "")
    except (OSError, subprocess.CalledProcessError):
        return "unknown"


def share_words(r2: float) -> str:
    """R² in words for the text: a quarter, a third, ..."""
    for limit, words in ((0.29, "a quarter"), (0.37, "a third"), (0.45, "two fifths"),
                         (0.55, "half")):
        if r2 < limit:
            return words
    return f"{r2:.0%}"


def on_page(canvas, doc) -> None:
    if doc.page == 1:
        return
    canvas.saveState()
    canvas.setFont("Arial", 7.5)
    canvas.setFillColor(MUTED)
    canvas.drawString(MARGIN, 12 * mm, "CoolCairo · Methodology report · Team 46")
    canvas.drawRightString(PAGE_W - MARGIN, 12 * mm, str(doc.page))
    canvas.setStrokeColor(RULE)
    canvas.line(MARGIN, 15 * mm, PAGE_W - MARGIN, 15 * mm)
    canvas.restoreState()


def story(r: Results, figs: dict[str, Path]) -> list:
    cfg, f, c = r.cfg, r.fit, r.fit.coefficients
    e, t, dl = r.exposure, r.targeted, r.deltas
    by_sat = Counter()
    for s in r.district["sources"]:
        by_sat[s["satellite"]] += len(s.get("sceneIds", []))
    n_landsat = by_sat["Landsat 8"] + by_sat["Landsat 9"]
    n_s2 = by_sat["Sentinel-2A"] + by_sat["Sentinel-2B"] + by_sat["Sentinel-2C"]
    years = cfg["dates"]["years"]
    period = f"June–August {years[0]}–{years[-1]}"
    hs = r.height_shares
    fs = r.buildings.footprint_source.value_counts(normalize=True).to_dict()
    fp_osm = fs.get('osm', 0.0)
    fp_ml = 1.0 - fp_osm
    en = r.district.get('enmap', {})
    # App v1.11: heat model v3 on Sentinel-2 inputs (analysis/src/coolcairo/heat_model_s2.py),
    # written to district.json's model block; this report's model is the straight-line one.
    s2v3 = r.district["model"]
    hv = r.heights
    evs_all = json.loads((REPO_ROOT / "results" / "enmap_vs_s2.json").read_text(encoding="utf-8"))
    evs = evs_all["results"]["main 1000 m"]["scores"]
    # Heat model v4 (20 Dec 2026): v3's scores on the same split, and the test that chose v4.
    v3_scores = json.loads((EXPORT_DIR / "heat_model.json").read_text(encoding="utf-8"))["v3"]["v3_scores"]
    smj = json.loads((REPO_ROOT / "results" / "spectral_model.json").read_text(encoding="utf-8"))
    sm3, sm4 = smj["versions"]["v3"], smj["versions"]["mixture 20 + rings"]
    evs_app = evs_all["results"]["main 1000 m"]["enmap_app_minus"]["s2 unmixed"]
    evs_full = evs_all["results"]["main 1000 m"]["enmap_spectrum_minus"]["s2 everything"]
    air = json.loads((REPO_ROOT / "results" / "air_temperature_check.json").read_text(encoding="utf-8"))
    sep = {row["features"]: row for row in r.separability.to_dict("records")}
    bsi_acc = sep["Sentinel-2, BSI index only (rule in use)"]["balanced_accuracy"]
    s2_acc = sep["Sentinel-2, 6 bands"]["balanced_accuracy"]
    en_sim = sep["EnMAP reduced to Sentinel-2 bands"]["balanced_accuracy"]
    en_full = sep["EnMAP full spectrum"]["balanced_accuracy"]
    en_bands = sep["EnMAP full spectrum"]["n_features"]
    h = r.heat_r2
    mn = r.extra["mnf"]
    ace_dir = REPO_ROOT / "docs" / "ace"
    ace_sum = json.loads((ace_dir / "summary.json").read_text(encoding="utf-8"))
    ace_tab = pd.read_csv(ace_dir / "implantation.csv")
    ace_pd = ace_tab.pivot(index="fraction", columns="detector", values="detected_at_1pct_false_alarms")
    ace_auc = ace_tab.pivot(index="fraction", columns="detector", values="auc")
    rob_dir = REPO_ROOT / "docs" / "robustness"
    rob = json.loads((rob_dir / "summary.json").read_text(encoding="utf-8"))
    rob_tr = pd.read_csv(rob_dir / "transfer.csv").set_index("city")
    rob_co = pd.read_csv(rob_dir / "coefficients.csv", index_col="feature")
    val = json.loads((REPO_ROOT / "docs" / "validity" / "summary.json").read_text(encoding="utf-8"))
    fail = json.loads((REPO_ROOT / "docs" / "validity" / "failures.json").read_text(encoding="utf-8"))
    refi = json.loads((REPO_ROOT / "docs" / "refinement" / "summary.json").read_text(encoding="utf-8"))
    sam_sum = json.loads((REPO_ROOT / "docs" / "spectral_library" / "sam" / "summary.json")
                         .read_text(encoding="utf-8"))
    unmix_sum = json.loads((REPO_ROOT / "docs" / "spectral_library" / "unmixing" / "summary.json")
                           .read_text(encoding="utf-8"))
    en_blocks = pd.DataFrame({re.sub(r"(?<!^)(?=[A-Z])", "_", k).lower(): v
                              for k, v in r.district["blocks"].items()})
    hp_extra = high_performance_extra_delta(cfg)
    en_coated = dict(en, coolRoofPaleDeltaC=en["coolRoofPaleDeltaC"] + hp_extra,
                     coolRoofDustyDeltaC=en["coolRoofDustyDeltaC"] + hp_extra)
    en_plan_hp = plan_figures(cfg, en_blocks, en_coated, r.district["model"]["heatReferenceC"])
    gr, gcfg = r.growth, cfg["growth"]
    g0, g1 = gr["first"], gr["last"]
    gam, gad = gr["area_model"], gr["area_display"]
    gheat = gr["heat"]
    gnew = gr["blocks"][gr["blocks"].transition == "Built 2016-2023"]
    gsens = gr["sensitivity"]
    osm_missing = float((gnew.roof_frac < 0.05).mean())
    a = r.adoption
    d = r.display
    caps = cfg["interventions"]
    cr, cp = cfg["cool_roof"], cfg["cool_pavement"]
    fly = r.district["flyIn"]
    m2 = r.m2
    tc = test_cities()
    tch = [c for c in tc if c["hyper"]["available"]]
    if m2["checked"]:
        m2_text = (f"{m2['points']} stratified random points (5 per class) were compared with "
                   "Google Maps satellite imagery (Airbus, 2026). "
                   f"{m2['checked']} could be judged; the interim classes agree at "
                   f"{m2['agreement']:.0%} of them. The two misses are a dusty asphalt road and a "
                   "dusty concrete roof labelled bare sand (the model already counts soil-like "
                   "pixels inside building footprints as pale roofs). The two points that could not be judged were "
                   "a shadowed gap and a mixed edge. The check was done by an AI assistant that "
                   "could see the pipeline's labels, so it is not blind; the sheet "
                   "(<i>docs/m2_spot_check.xlsx</i>) records what was seen at every point for "
                   "review.")
    else:
        m2_text = (f"The sheet with {m2['points']} stratified random points is ready "
                   "(<i>docs/m2_spot_check.xlsx</i>) but has not been filled in yet, so no agreement "
                   "figure is reported. This report reads the sheet automatically when it is rebuilt.")

    m2_short = (f"{m2['agreement']:.0%} agreement" if m2["checked"]
                else "no agreement figure yet")
    s: list = []
    # ---------------------------------------------------------------- title page
    s += [Spacer(1, 38 * mm), p("CoolCairo", TITLE), Spacer(1, 4 * mm),
          p("Block-level urban heat decision support for MENA cities, starting with Nasr City, "
            "Cairo", SUBTITLE),
          Spacer(1, 2 * mm), p("Methodology report", SUBTITLE), Spacer(1, 14 * mm),
          callout([
              "<b>Problem statement.</b> We want to <b>map</b> summer heat risk (land surface "
              "temperature, the surface materials driving it, and the residents exposed to it) in "
              "<b>fast-growing cities across the Middle East and North Africa</b>, starting with "
              f"<b>Nasr City, Cairo</b> ({period}) as the first example, so that <b>city planners</b> "
              "can <b>decide which blocks to prioritise for cool roofs, street trees, cool pavements "
              "and pocket parks</b>."]),
          Spacer(1, 14 * mm),
          table([
              ["", ""],
              ["Event", "Arab Youth Space Hackathon 2026 (UAE Space Agency / Space42)"],
              ["Challenge", "813 Challenge: Urban Expansion, Land Use Change &amp; Heat Risk"],
              ["Team", "Team 46: Dr. Liquaa Mahmoud (team lead), Eng. Mohamed Esmat (technical lead), "
               "Eng. Mahmoud Mostafa (data & hyperspectral analyst)"],
              ["Deliverables", "Windows desktop app, reproducible Python analysis (notebooks 00–08), "
                               "this report, slides, demo video (youtu.be/jkDC3HfMiQc)"],
              ["Report built", f"{date.today():%d %B %Y} from commit {git_commit()}"],
          ], [0.2, 0.8], shade_first_col=True),
          PageBreak()]

    # ---------------------------------------------------------------- 1 summary
    s += [p("1  Summary", H1),
          p("Cities across the Middle East and North Africa sit on desert and grow fast; Cairo's "
            "eastern districts are a clear case. Summer surfaces there routinely pass 45 °C, but "
            "heat is not even: it follows what the ground is made of. CoolCairo turns open "
            "satellite data into a planning tool that answers one question per city block: <i>how "
            "hot is it, why, how many people live there, and what would a cooling measure "
            "change?</i> Nasr City is the first district built and tested; the free, region-wide "
            "data lets the same method run in any city, and the same pipeline already runs, "
            "unchanged, for four test cities: Algiers, Casablanca, Dubai and Riyadh."),
          p("We measure summer land surface temperature (LST) with Landsat 8/9, map surface "
            "materials with Sentinel-2, add building footprints (OpenStreetMap, with Google and "
            "Microsoft machine-learned outlines where it has none), heights (Google Open Buildings, "
            "GHSL) and residents (WorldPop), and aggregate everything to 90 m blocks. A "
            "linear model links block temperature to materials and building height; published "
            "albedo physics and our model give the effect of four cooling measures. A Windows "
            "desktop app shows the district in 3D and lets a planner paint measures onto blocks "
            "and read the result live. We also tested whether EnMAP hyperspectral data adds value. "
            "After the NSA Space Academy hyperspectral course (November 2026) the app's model runs "
            "on EnMAP material fractions instead of Sentinel-2 classes (Section 5.7); since app v1.4 "
            "(December 2026) its heat model v2 sees those fractions at Landsat's 100 m thermal "
            "footprint and adds three short-wave-infrared absorption depths, and since app v1.9 heat model v3 (app v1.9) adds the neighbouring blocks' surfaces in three rings (0–150, 150–300, 300–500 m), terrain height, height relative to the surroundings and distance to open desert, with one smooth curve per input. Heat model v4 (app v1.13, 21 December 2026) also takes the full EnMAP spectrum, and app v1.14 (30 December 2026) lines the EnMAP map up with Sentinel-2 first (Section 6.4). The course's refinement "
            "checks are in Section 6.4."),
          p("<b>Key results</b>"),
          bullets([
              f"<b>App's heat model (EnMAP materials, heat model v4, Section 5.7):</b> "
              f"spatial R² <b>{en['r2Enmap']:.2f}</b> against {en['r2EnmapV3']:.2f} for heat model v3 (app v1.10–v1.12), {en['r2EnmapV2']:.2f} for v2, "
              f"{en['r2EnmapV1']:.2f} for the first EnMAP "
              f"model (November 2026) and {en['r2Sentinel2']:.2f} for the first Sentinel-2 model, on the same blocks "
              f"and tiles. Up to v3 most of that rise is the better model: with v3 on both, "
              f"Sentinel-2 reaches {evs['s2 unmixed']['r2']:.2f} (Section 5.4). The step to v4 is the full hyperspectral spectrum. EnMAP measured the roofs as already fairly bright (albedo "
              f"{en['albedoDustyRoof']:.2f}–{en['albedoPaleRoof']:.2f}) and a third of the district as "
              f"asphalt, so the targeted plan became cool roofs + street trees + cool pavements: "
              f"<b>−{-en['targetedPct']:.0f}%</b> heat exposure (−{-en['targetedPctWeak']:.0f} to "
              f"−{-en['targetedPctStrong']:.0f}% with every effect at the weak or strong end of its "
              "evidence).",
              f"<b>Heat model (Sentinel-2, the proof of concept this report was built on):</b> "
              f"spatially cross-validated R² <b>{f.r2_spatial_cv:.2f}</b>, mean "
              f"absolute error ±{f.mae_spatial_cv:.1f} °C, {f.n_blocks:,} urban blocks, 1 km tiles "
              "held out together. Heat model v3 on the same Sentinel-2 inputs (app v1.11): "
              f"<b>{s2v3['r2SpatialCv']:.2f}</b> (±{s2v3['maeSpatialCv']:.1f} °C).",
              f"<b>Heat risk, Nasr City display district:</b> {e.residents:,.0f} residents and "
              f"{e.exposure_person_degC:,.0f} person·°C of heat exposure above the east-Cairo urban "
              f"median ({r.reference_c:.1f} °C).",
              f"<b>Cooling measures at full adoption (Sentinel-2 model)</b> cut that exposure by "
              f"{-e.cool_roofs_pct:.0f}% (cool roofs), {-e.street_trees_pct:.0f}% (street trees), "
              f"{-e.cool_pavements_pct:.0f}% (cool pavements) and {-e.pocket_parks_pct:.0f}% "
              f"(pocket parks). Targeting cool roofs and pocket parks at the riskiest third of "
              f"blocks alone cuts it by <b>{-t['exposure_change_pct']:.0f}%</b>.",
              f"<b>Urban growth {g0}–{g1}:</b> building footprint area in east Cairo grew "
              f"{100 * (gam[g1] / gam[g0] - 1):.1f}% and {len(gnew):,} blocks turned from desert "
              f"to built-up. These new blocks run about "
              f"{gheat.loc['Built 2016-2023', 'mean_lst_c'] - gheat.loc['Built before 2016', 'mean_lst_c']:.0f} °C "
              "hotter than established neighbourhoods.",
              f"<b>Hyperspectral value:</b> EnMAP block spectra explain block surface temperature at "
              f"R² <b>{h.loc['Our features + EnMAP', 1000]:.2f}</b> (with our features) versus "
              f"{h.loc['Our features + Sentinel-2', 1000]:.2f} with Sentinel-2. For separating "
              "buildings from desert, EnMAP adds nothing beyond a multi-year Sentinel-2 composite.",
              "<b>Four test cities</b> (Section 5.6): the unchanged pipeline reaches spatial R² "
              f"{min(c['r2_lin'] for c in tc):.2f}–{max(c['r2_lin'] for c in tc):.2f} with the straight "
              f"line and {min(c['r2'] for c in tc):.2f}–{max(c['r2'] for c in tc):.2f} with heat model v3 "
              "(app v1.11), and in every test city "
              "with a cloud-free EnMAP scene (Algiers, Dubai, Riyadh) EnMAP again explains block "
              "heat better than Sentinel-2.",
          ])]

    # ---------------------------------------------------------------- 2 use case
    s += [p("2  Problem and use case", H1),
          p("<b>Users.</b> City and district planners in MENA cities (first: Cairo Governorate), "
            "and the NGOs and consultancies that prepare greening and retrofit programmes for them."),
          p("<b>Decision.</b> Where to cool first, and with which measure in each block, so surface "
            "temperatures fall where people live, for their health and for the city's environment. "
            "A planner needs to see where heat and people coincide, what drives the heat in each "
            "block, and the expected effect of a measure before acting."),
          p("<b>Why satellites.</b> Field surveys of surface temperature and materials cannot "
            "cover a city block by block every summer. Landsat measures surface temperature every "
            "8 days (two satellites), Sentinel-2 sees materials and vegetation at 10 m every 5 days, "
            "and both archives are free, so the same method repeats each year and in any city."),
          p("<b>Why the MENA region.</b> Its cities share the problem: a desert climate, dark roofs "
            "and asphalt, sandy lots, and fast growth onto the desert. Every dataset used here is "
            "free and covers the whole region, so the method runs in any city. Nasr City is the "
            "first one built and tested. The same pipeline also runs, with Cairo's settings, for "
            "a district in each of four test cities (Section 5.6); these are a test of transfer, "
            "not validated results."),
          p("<b>Why Nasr City first.</b> A dense, planned district with flat concrete roofs, "
            "wide asphalt streets and leftover sandy lots: all four measures apply, and its regular "
            "grid makes block-level results easy to read. It borders open desert, which makes the "
            "material question (pale roof or bare sand?) hard and worth solving.")]

    # ---------------------------------------------------------------- 3 data
    s += [p("3  Study area and data", H1),
          p(f"The model is fitted over east Cairo (Heliopolis, Nasr City, Abbassia; "
            f"{cfg['model_aoi']['bbox_wgs84'][0]}–{cfg['model_aoi']['bbox_wgs84'][2]}° E, "
            f"{cfg['model_aoi']['bbox_wgs84'][1]}–{cfg['model_aoi']['bbox_wgs84'][3]}° N, "
            f"{r.extra['n_blocks_model']:,} blocks) so it sees real variation in materials and "
            f"vegetation. The app shows a Nasr City subset of {d.shape[0]} blocks "
            f"({d.row.max() + 1} × {d.col.max() + 1}) with {r.extra['n_display_buildings']:,} "
            "buildings. All analysis runs in WGS 84 / UTM zone 36N (EPSG:32636)."),
          figure(figs["study_area"], TEXT_W,
                 "<b>Figure 1.</b> Model area. (a) Sentinel-2 summer median true colour; (b) Landsat "
                 "summer median land surface temperature per 90 m block, centred on the urban "
                 "median. Desert and bare ground (orange) are hotter than the built and irrigated "
                 "city (blue). The box marks the district shown in the app."),
          CondPageBreak(60 * mm),
          table([
              ["Source", "Product and selection", "Use", "Licence / attribution"],
              ["Landsat 8/9 (USGS, via Microsoft Planetary Computer)",
               f"Collection 2 Level-2 surface temperature (ST_B10), {period}, cloud cover "
               f"≤ {cfg['max_cloud_cover']}%: {n_landsat} scenes (Landsat 8: {by_sat['Landsat 8']}, "
               f"Landsat 9: {by_sat['Landsat 9']})", "Surface temperature", "Public domain"],
              ["Sentinel-2 L2A (ESA Copernicus, via Planetary Computer)",
               f"Same window: {n_s2} granules (2A: {by_sat['Sentinel-2A']}, 2B: "
               f"{by_sat['Sentinel-2B']}, 2C: {by_sat['Sentinel-2C']}) on "
               f"{r.extra['s2_scenes']} acquisition days; bands B02, B03, B04, B08, B11, B12",
               "Materials, vegetation, imagery", "Contains modified Copernicus Sentinel data "
                                                 f"[{years[0]}–{years[-1]}]"],
              ["EnMAP L2A (DLR EOC Geoservice)",
               f"Cairo: one scene, {r.district['hyperspectral']['acquired']}, {en_bands} usable "
               "bands (420–2400 nm, water-vapour windows removed). Test cities: one daytime scene "
               "each over Algiers, Dubai and Riyadh (Section 5.6)", "Hyperspectral tests",
               f"{ENMAP_CREDIT_ALL}. Raw data not redistributed"],
              ["OpenStreetMap (osmnx)", f"Building footprints with height and level tags "
               f"(extract 23 Sep 2026): {fp_osm:.0%} of the model area's "
               f"{r.extra['n_buildings_model']:,} buildings", "Roofs, heights",
               "© OpenStreetMap contributors, ODbL"],
              ["Overture Maps buildings (release 2026-11-18.0)", "Google Open Buildings and "
               "Microsoft ML Building Footprints outlines, added only where OSM has no building "
               f"({fp_ml:.0%} of buildings)", "Roofs where OSM has gaps", "ODbL"],
              ["Google Open Buildings 2.5D Temporal", "Annual layers 2016–2023, 4 m: heights (2023), building presence (growth)",
               "Heights, urban growth", "CC BY 4.0 / ODbL"],
              ["GHSL R2023A (European Commission JRC)", "Built-up height 2018, 100 m",
               "Heights where Open Buildings has none", "CC BY 4.0"],
              ["WorldPop Global2 R2025A", "2024, 100 m, constrained", "Residents per block",
               "CC BY 4.0"],
              ["NASA Blue Marble Next Generation", "July 2004; 2.4 km globe, 500 m over Egypt and the Middle East", "Globe in the app", "Public domain"],
          ], [0.21, 0.37, 0.15, 0.27]),
          p("<b>Table 1.</b> Data sources. All satellite data are streamed from public STAC "
            "archives except EnMAP, which needs a free DLR account and is downloaded manually.",
            CAPTION)]

    # ---------------------------------------------------------------- 4 methods
    v2_scores = json.loads((EXPORT_DIR / "heat_model.json").read_text(encoding="utf-8"))["scores"]["v2"]
    s += [CondPageBreak(70 * mm), p("4  Methods", H1),
          p("The pipeline is a Python package (<i>analysis/src/coolcairo</i>); notebooks 01–06 are "
            "thin drivers, and every threshold, date and literature value sits in one config file "
            "(<i>analysis/config/aoi.yaml</i>) with its source."),
          p("4.1  Grid and blocks", H2),
          p(f"Rasters share a {cfg['pixel_size']} m analysis grid (Sentinel-2 also on a 10 m grid). "
            f"Every number shown to a user is per <b>{cfg.block_size} m block</b> (3 × 3 Landsat "
            "pixels), close to Landsat's native 100 m thermal resolution, so no result claims "
            "detail the thermal sensor cannot see."),
          p("4.2  Land surface temperature", H2),
          p("We use the USGS Collection 2 Level-2 surface temperature product (already corrected for "
            "atmosphere and emissivity) rather than deriving LST ourselves. Pixels flagged as fill, "
            "cloud, dilated cloud, cirrus or cloud shadow in QA_PIXEL are removed; the per-pixel "
            f"median over all {n_landsat} summer scenes gives a robust typical summer daytime "
            "(about 10:30 local overpass) surface temperature, averaged to blocks."),
          p("4.3  Surface materials", H2),
          p("A transparent rule set classifies each 10 m Sentinel-2 pixel of the summer median "
            "composite (clouds, shadows and saturated pixels removed via the scene "
            "classification layer):"),
          bullets([
              f"<b>Vegetation:</b> NDVI &gt; {cfg['s2_classification']['ndvi_vegetation']}.",
              f"<b>Dark surface</b> (asphalt, dark roofs): mean visible reflectance "
              f"≤ {cfg['s2_classification']['brightness_dark_max']}.",
              f"<b>Bare sand / soil:</b> remaining pixels with Bare Soil Index "
              f"&gt; {cfg['s2_classification']['bsi_soil_min']}.",
              "<b>Pale surface</b> (light concrete, pale roofs): everything else.",
          ]),
          p("Pale roofs and desert sand have the same brightness in Cairo, so brightness alone "
            "cannot separate them. The BSI threshold was chosen as the best single cut between "
            "pixels inside mapped OSM footprints and open ground more than 300 m from any "
            f"footprint: threshold {r.soil['threshold']:.3f}, balanced accuracy "
            f"{r.soil['balanced_accuracy']:.0%} (notebook 02 re-derives it). Building footprints "
            "(Section 4.4) then "
            "split each class into roof and ground, giving the block shares used by the model: "
            "vegetation, dark roof, pale roof, dark ground and bare sand (soil-like pixels inside a "
            "footprint count as dusty pale roofs)."),
          p("4.4  Buildings and heights", H2),
          p("<b>Footprints.</b> OpenStreetMap maps only part of Cairo's buildings: with its "
            "footprints alone, 3.4% of east Cairo is roof and the model had 2,538 urban blocks. "
            "We therefore add machine-learned outlines (Google Open Buildings, Microsoft ML "
            "Building Footprints) from a fixed Overture Maps release, keeping every OSM footprint "
            "and adding an outline only if at most 10% of it lies inside OSM buildings. Over the "
            f"model area {fp_ml:.0%} of the {r.extra['n_buildings_model']:,} buildings are such "
            "outlines. They are detections from imagery, not surveys, so a block that relies on "
            "them for most of its roof area is at best <i>medium</i> confidence in the app "
            "(Section 6)."),
          p("<b>Heights</b> follow a priority chain: OSM <i>height</i> tag, then OSM <i>building:levels</i> "
            f"× {cfg['storey_height_m']} m, then the median Google Open Buildings 2.5D height inside "
            f"the footprint (at least {cfg['open_buildings_min_pixels']} pixels), then the GHSL "
            f"100 m built-up height, then a default of {cfg['default_levels']} storeys. Over the "
            f"model area {hs.get('open_buildings', 0):.0%} of buildings take Open Buildings heights, "
            f"{hs.get('ghsl', 0):.0%} GHSL, {hs.get('default', 0):.1%} the default and "
            f"{hs.get('osm_height', 0) + hs.get('osm_levels', 0):.1%} OSM tags."),
          p("4.5  Residents and heat exposure", H2),
          p("WorldPop 2024 residents (100 m) are resampled to the 30 m grid by area averaging and "
            "summed per block. <b>Heat risk</b> is the screening indicator <i>residents × degrees "
            "above a reference</i> (person·°C), with the reference set to the median summer LST of "
            f"urban blocks in the model area ({r.reference_c:.2f} °C). Blocks cooler than typical "
            "built-up east Cairo therefore count zero, and the indicator rises with both heat and "
            "people."),
          p("4.6  Heat model", H2),
          p("<b>What the model is.</b> The heat model explains each block's summer surface "
            "temperature from what the block is made of. Modelling urban land surface temperature "
            "from the fractions of the surfaces in each area is an established approach: vegetation "
            "fraction from spectral unmixing explains LST better than a vegetation index ("
            + cite("Weng, Lu &amp; Schubring 2004", "weng2004") + "). We fit a linear model by "
            "ordinary least squares: block LST = intercept + one coefficient × each surface share "
            "+ one coefficient × mean building height. Each coefficient is the change in LST when a "
            "whole block switches from the reference surface to that surface. Only urban blocks (≥ "
            f"{cfg['min_building_coverage']:.0%} roof cover, valid LST) are used. A linear model was "
            "chosen on purpose: the app evaluates measures as a weighted sum in real time, and every "
            "coefficient can be read and checked."),
          p("<b>How it is scored.</b> Neighbouring blocks share heat, so random cross-validation "
            "would leak and inflate R² (" + cite("Roberts et al. 2017", "roberts2017") + "). We "
            f"report <b>spatial cross-validation</b>: blocks are grouped into "
            f"{f.cv_tile_size_m / 1000:.0f} km tiles and whole tiles are held out "
            f"({f.cv_folds}-fold GroupKFold). R² is the share of block-to-block variation explained "
            "in tiles the model never saw. The model and the hidden-tile test are worked through by "
            "hand, with every formula, on six real blocks in the heat model workbook ("
            + cite("docs/CoolCairo_Heat_Model_Workbook.pdf", "workbook") + ")."),
          p("<b>How the model was built, step by step.</b> The form of the model never changed; "
            "each step gave it better inputs, and each was scored with the same spatial test."),
          table([
              ["Step", "What changed", "Urban blocks", "Spatial R²"],
              ["1 · Proof of concept (Oct 2026)",
               "Materials from Sentinel-2 (Section 4.3); buildings from OpenStreetMap only", "2,538", "0.25"],
              ["2 · Fill OpenStreetMap's gaps",
               "Google and Microsoft building outlines added (Section 4.4); materials still Sentinel-2",
               f"{f.n_blocks:,}", m(f.r2_spatial_cv)],
              ["3 · EnMAP materials (app v1.3)",
               "Sentinel-2 classes replaced by EnMAP material fractions from fully constrained "
               "unmixing (Section 5.7)", f"{f.n_blocks:,}", m(en.get("r2EnmapV1", float("nan")))],
              ["4 · Heat model v2 (app v1.4–v1.8)",
               "Fractions seen at Landsat's 100 m thermal footprint, plus three short-wave-infrared "
               "absorption depths (Section 5.7)", f"{f.n_blocks:,}", m(en.get("r2EnmapV2", float("nan")))],
              ["5 · Heat model v3 (app v1.9; shadow v1.10)",
               "Step 4 plus the neighbours' surfaces in three rings, terrain, distance to desert and "
               "building shadow at the overpass; one smooth curve per input (Section 5.7)", f"{f.n_blocks:,}", m(en.get("r2EnmapV3", float("nan")))],
              ["6 · Heat model v4 (app v1.13; map realigned in v1.14)",
               "Step 5 plus the full EnMAP spectrum as 20 principal components, with the same "
               "footprint and rings (Section 5.7)", f"{f.n_blocks:,}", m(en["r2Enmap"])],
              ["Reference · full EnMAP spectrum",
               "203 EnMAP bands + our features, ridge regression (Section 4.8); no "
               "neighbours, terrain or shadow", f"{f.n_blocks:,}", m(h.loc["Our features + EnMAP", 1000])],
          ], [0.24, 0.5, 0.12, 0.14]),
          p("<b>Heat model, step by step.</b> Spatial R² with 1 km tiles held out.", CAPTION),
          bullets([
              "<b>Step 1.</b> OpenStreetMap maps only part of Cairo's buildings (3.4% of east Cairo "
              "is roof with its footprints alone), so many built-up blocks looked like open ground "
              "and only 2,538 blocks passed the urban filter. The model learned from a thin, uneven "
              "sample.",
              f"<b>Step 2.</b> Machine-learned outlines fill the gaps. The urban sample grows to "
              f"{f.n_blocks:,} blocks, roofs are counted where they really are, and R² rises to "
              f"{m(f.r2_spatial_cv)}. The six features are the shares of vegetation, dark roof, dark "
              "ground, bare sand and all roofs, plus mean building height, with pale ground as the "
              "reference; this is the model of Sections 5.1–5.3.",
              f"<b>Step 3.</b> Sentinel-2's few bands confuse pale roofs, dusty sand and paving. "
              "EnMAP's ~200 bands, unmixed with a spectral library checked by eye, give each block "
              "six fractions (sand, pale roof, dusty roof, asphalt, vegetation, shade; sand is the "
              f"reference). On the same blocks and tiles R² rises to {m(en.get('r2EnmapV1', float('nan')))}. "
              "This was the app's model from November 2026 (app v1.3).",
              "<b>Step 4.</b> Landsat's thermal pixel is about 100 m, so a block's temperature also "
              "carries its neighbours' surfaces, while the 30 m fractions are sharper. Heat model v2 "
              "smooths the fractions to that footprint (Gaussian, FWHM 100 m) and adds three "
              "continuum-removed absorption depths (1730 and 2310 nm for bitumen, 2340 nm for "
              f"carbonate): R² {m(en.get('r2EnmapV2', float('nan')))} (MAE "
              f"{m(en.get('maeEnmapV2', float('nan')))} °C), {m(v2_scores['2000']['r2'])} and "
              f"{m(v2_scores['3000']['r2'])} with 2 and 3 km tiles. It still takes a plan as "
              "input, one coefficient per material; the app used it from v1.4 to v1.8.",
              "<b>Step 5.</b> A block's temperature also follows what surrounds it beyond the "
              "footprint, its height and how far the open desert is. Heat model v3 adds the step-4 "
              "inputs averaged over the blocks 0–150, 150–300 and 300–500 m away (their surfaces, "
              "never their temperature, so a plan changes its neighbours' rings too), terrain height "
              "(Copernicus DEM GLO-30), height relative to the blocks within 2 km and distance to the "
              "nearest open-desert block, and replaces the straight lines by one smooth curve per "
              "input (boosted trees without interactions, like a GAM; more vegetation or shade can "
              f"only cool): R² {m(v3_scores['1000']['r2'])} (MAE "
              f"{m(v3_scores['1000']['mae_c'])} °C), {m(v3_scores['2000']['r2'])} and "
              f"{m(v3_scores['3000']['r2'])} with 2 and 3 km tiles. The rings alone give "
              "0.63 with straight lines and 0.68 with curves. The app uses it since v1.9 (R² 0.70). "
              "App v1.10 adds the share of each block in cast shadow at the ~10:30 overpass, from "
              "Open Buildings 2.5D heights at the Landsat scenes' median sun (66.6° elevation, "
              "108.5° azimuth), with its rings: 0.70 → 0.75; with map coordinates also in, 0.71 → "
              "0.77, so it is not location in disguise. A 200 m buffer between test tiles and "
              "training blocks lowers v1.9's 0.70 only to 0.68 (course check row 75j). App v1.11 "
              "runs the same machinery on the Sentinel-2 shares plus GHSL's built-up share, for "
              f"every city without EnMAP materials: R² {m(s2v3['r2SpatialCv'])} in Cairo (Section 5.3).",
              "<b>Step 6.</b> Six fractions and three depths leave out most of what ~200 bands "
              "measure. Heat model v4 keeps all of step 5 and adds the block's whole spectrum, "
              "compressed to 20 principal components, seen through the same thermal footprint and "
              f"averaged over the same rings: R² {m(en['r2Enmap'])} (MAE {m(en['maeEnmap'])} °C), "
              f"{m(en['r2Enmap2km'])} and {m(en['r2Enmap3km'])} with 2 and 3 km tiles. Earlier "
              "editions said the full spectrum cannot take a plan as input, because a planner "
              "cannot choose band values. The plan now does it for them: a pixel's spectrum is close "
              "to the area-weighted mix of its surfaces (the assumption already behind the "
              "unmixing), so turning a share of a block from asphalt or sand into plants moves the "
              "spectrum by that share times the difference between the two library spectra. Cool "
              "roofs and pavements do not go through the spectrum: a 0.70 coating is brighter than "
              "any Cairo pixel, so they keep published physics (Section 4.7). The version was "
              "chosen by a rule fixed before the test (Section 6.4).",
              f"<b>Reference.</b> The full EnMAP spectrum in a plain ridge regression, without "
              f"neighbours, terrain or shadow, reaches {m(h.loc['Our features + EnMAP', 1000])}.",
          ]),
          p("4.7  Cooling measures", H2),
          p("Landsat LST of a block is close to the area-weighted mean of its surfaces, so each "
            "measure's effect is a <i>per-unit-area</i> temperature change times the share of block "
            "area treated. Where our regression gives a physically plausible value we use it; "
            "where it does not, we use published albedo physics."),
          table([
              ["Measure", "What changes", "Effect per unit block area", "Basis"],
              ["Cool roofs", "Dark and pale roofs coated white (albedo → "
                             f"{cr['albedo_after']})",
               f"{m(dl['cool_roof_dark'])} °C (dark) / {m(dl['cool_roof_pale'])} °C (pale)",
               f"{m(cr['dts_per_albedo'], 1)} K per unit albedo ({cite('Wang et al. 2020', 'wang2020')}) "
               f"× albedo change; dark {cr['albedo_dark_roof']} ({cite('Cairo study, 2025', 'cairo2025')}), "
               f"pale {cr['albedo_pale_roof']} ({cite('ACPA 2002', 'acpa2002')})"],
              ["Street trees", f"Up to {caps['tree_max_share_of_dark_ground']:.0%} of dark ground "
                               "planted", f"{m(dl['trees'])} °C",
               "Our regression: vegetation minus dark ground"],
              ["Cool pavements", f"Dark ground coated, albedo {cp['albedo_before']} → "
                                 f"{cp['albedo_after']}", f"{m(dl['pavement'])} °C",
               "Same albedo sensitivity as roofs; conservative against a "
               f"{cite('UAE desert field study', 'uae2023')} (60 → 47 °C)"],
              ["Pocket parks", f"Up to {caps['park_max_share_of_sand']:.0%} of bare sand greened",
               f"{m(dl['park'])} °C", "Our regression: vegetation minus bare sand"],
          ], [0.15, 0.27, 0.2, 0.38]),
          p("<b>Table 2.</b> Cooling measures. Caps are assumptions stated in the app: trees leave "
            "room for traffic, parks leave room for paths and facilities.", CAPTION),
          p("The fitted dark-roof coefficient is negative (dark roofs look <i>cooler</i> than pale "
            "roofs), which is physically implausible and most likely building shadow being "
            "classified as dark roof at 10 m. An automatic sign check flags this and the model "
            "therefore uses the literature value for cool roofs; switching to the regression is "
            "one config line if better material data fixes the sign.")
          if c["dark_roof_frac"] < 0 else
          p(f"The fitted dark-roof coefficient is now positive ({m(c['dark_roof_frac'])} °C: dark "
            "roofs warmer than pale ones) since roofs the footprints miss are filled from Google "
            "Open Buildings (Section 4.4); with the OSM and Overture footprints alone it was "
            "negative (dark roofs looking cooler, most likely building shadow classified as dark "
            "roof at 10 m). Dark roofs are only about 1% of the district, so the coefficient rests "
            "on few blocks, and cool roofs keep the literature value (Table 2)."),
          p("<b>Cool coatings in practice.</b> Reflective coatings are proven and entering mass "
            "production. A radiative-cooling coating kept container-house roofs about 24 °C cooler "
            "at the surface than concrete in a 2.5-year field trial in Hong Kong and cut "
            f"air-conditioning energy by 10% ({cite('PolyU 2024', 'polyu2024')}); a similar "
            "radiative-cooling paint entered mass production in China in 2026, reported as up to "
            f"25 °C cooler on surfaces in a six-month test ({cite('SCMP 2026', 'scmp2026')}, citing <i>Science and Technology Daily</i>; not yet "
            "independently verified). These are peak surface temperatures of the coated surface "
            "itself and are not comparable with our block-average summer medians. Such coatings "
            "reflect and emit more than the white paint we model, so our cool-roof effects are "
            "conservative."),
          p("4.8  Does hyperspectral data add value?", H2),
          p("Two controlled tests compare EnMAP with Sentinel-2 on identical pixels, the same "
            "classifier and the same spatial folds, so only the spectra differ. EnMAP is also "
            "reduced to Sentinel-2's six passbands (box-car average) to separate the effect of "
            "spectral detail from that of a different sensor and date."),
          bullets([
              "<b>Built vs desert.</b> 30 m pixels ≥ 90% inside OSM footprints (built, n = "
              f"{r.extra['labels_built']:,}) versus pixels more than 300 m from any footprint and "
              f"not vegetated (open, n = {r.extra['labels_open']:,}); logistic regression with "
              "balanced class weights (EnMAP compressed to 20 components by standardised PCA: "
              "every band scaled to unit variance first), balanced accuracy.",
              "<b>Block heat.</b> Mean spectrum per block as predictors of block LST, alone and "
              "added to our model features; ridge regression (" + cite("Hoerl &amp; Kennard 1970", "hoerl1970") + ") with the penalty chosen by inner "
              "cross-validation; spatial R² with 1, 2 and 3 km held-out tiles.",
              "<b>Compression check.</b> Both tests repeated with EnMAP compressed by "
              "standardised PCA or by Minimum Noise Fraction (MNF; "
              f"{cite('Green et al. 1988', 'green1988')}, course "
              "notebook 13), which ranks components by signal-to-noise instead of variance. "
              "Band noise comes from shift differences in the most uniform 40 × 40 pixel window "
              "(lowest variation at 1650 nm); each compression is fitted inside the training "
              "folds.",
              "<b>Sub-pixel target detection.</b> Four detectors from course notebook 14: "
              "spectral angle (SAM), matched filter (MF), constrained energy minimisation (CEM) "
              f"and the adaptive coherence estimator (ACE; {cite('Kraut &amp; Scharf 1999', 'kraut1999')}), "
              "with background covariance shrunk towards the identity (λ = 0.001). Target: one "
              "large bright roof from the spectral library (3 × 3 pixels); its signature is the "
              "median of 4 pixels, and the other 5 are mixed into real background pixels at 2–30% "
              "of the pixel (implantation, linear mixing). Score: the share of implanted pixels "
              "found when 1% of clean background pixels are flagged.",
          ])]

    s += [p("4.9  Urban growth", H2),
          p(f"Google Open Buildings 2.5D Temporal gives one building map per year ({g0}–{g1}, "
            "dated 30 June), predicted from Sentinel-2 at an effective 4 m. Its "
            "<i>building presence</i> band is a model confidence from 0 to 1; a pixel counts as "
            f"built at ≥ {gcfg['presence_min']} (values are strongly two-peaked; 0.4 and 0.6 are "
            "reported as a check). Built pixels are averaged to the same 10 m and 90 m grid as "
            "every other layer, giving each block a building cover per year. A block is "
            f"built-up at ≥ {gcfg['built_block_min']:.0%} cover, the model's urban cut-off, so "
            f"blocks fall into <i>built before {g0}</i>, <i>built {g0}–{g1}</i> or <i>still "
            f"open</i>. The app also marks built-up blocks whose cover rose by ≥ "
            f"{gcfg['denser_min'] * 100:.0f} percentage points as <i>denser</i>.")]

    # ---------------------------------------------------------------- 5 results
    coef_rows = [["Feature", "Coefficient", "Reading"],
                 ["Intercept", f"{m(f.intercept)} °C", "Block of pale ground, no buildings"],
                 ["Vegetation share", m(c["veg_frac"]), "Vegetation cools"],
                 ["Dark roof share", m(c["dark_roof_frac"]),
                  "Implausible sign: shadow (see 4.7)" if c["dark_roof_frac"] < 0
                  else "Dark roofs warmer than pale roofs"],
                 ["Dark ground share", m(c["dark_ground_frac"]),
                  "Warmer than pale ground" if c["dark_ground_frac"] > 0.5 else "About as hot as pale ground"],
                 ["Bare sand share", m(c["soil_frac"]), "Sand is the hottest surface"],
                 ["Roof share", m(c["roof_frac"]),
                  "Pale roofs warmer than pale ground" if c["roof_frac"] > 0
                  else "Pale roofs cooler than pale ground"],
                 ["Mean building height", f"{m(c['mean_height_m'], 3)} per m",
                  "Taller blocks are cooler (shade)"]]
    s += [CondPageBreak(90 * mm), p("5  Results", H1),
          p("5.1  Heat model", H2),
          p(f"The model explains {share_words(f.r2_spatial_cv)} of the block-to-block variation in held-out areas "
            f"(spatial R² {f.r2_spatial_cv:.2f}; {f.r2_train:.2f} in-sample) with a mean error of "
            f"±{f.mae_spatial_cv:.1f} °C, against a spread of {r.train.lst_c.std():.1f} °C "
            "(standard deviation) between urban blocks. It is good enough to rank drivers and "
            "compare measures, not to predict a single block's temperature exactly; its "
            "predictions are compressed towards the mean (Figure 2)."),
          table(coef_rows, [0.3, 0.2, 0.5]),
          p("<b>Table 3.</b> Fitted coefficients (°C per unit share of block area, or per metre "
            "of height).", CAPTION),
          figure(figs["model_fit"], 0.55 * TEXT_W,
                 "<b>Figure 2.</b> Observed block LST against predictions for blocks in held-out "
                 "1 km tiles."),
          p("5.2  Heat risk in Nasr City", H2),
          p(f"Most of the display district is cooler than the east-Cairo urban median (mean block "
            f"LST {t['mean_lst_before']:.1f} °C against a {r.reference_c:.1f} °C reference). Heat "
            "risk therefore concentrates in a few places: a band along the district's northern "
            "edge, a handful of isolated blocks in the east, and the south-west corner "
            "(Figure 3). These are the blocks a planner would look at first."),
          figure(figs["district"], 0.9 * TEXT_W,
                 "<b>Figure 3.</b> Nasr City display district. (a) Sentinel-2 true colour; (b) "
                 "interim material classes; (c) block LST; (d) heat exposure per block, residents "
                 "× °C above the reference. White blocks in (d) are cooler than the reference."),
          p("5.3  Effect of cooling measures", H2),
          p(f"Averaged over all {f.n_blocks:,} urban blocks, full adoption changes block LST by "
            f"{m(a.loc['mean', 'cool_roofs'])} °C (cool roofs), {m(a.loc['mean', 'street_trees'])} °C "
            f"(street trees), {m(a.loc['mean', 'cool_pavements'])} °C (cool pavements) and "
            f"{m(a.loc['mean', 'pocket_parks'])} °C (pocket parks); the strongest single blocks "
            f"cool by up to {-a.loc['min', 'cool_roofs']:.1f} °C with roofs and "
            f"{-a.loc['min', 'pocket_parks']:.1f} °C with parks. Measured in heat exposure, the "
            "measures matter more than these averages suggest: exposure counts only degrees above "
            "the reference, so one or two degrees of cooling removes most of a hot block's "
            "exposure (Figure 4)."),
          p(f"Targeting is the point of the tool. Cool roofs and pocket parks on only the "
            f"{t['blocks']} riskiest blocks (a third of the district, {t['residents_cooled']:,.0f} "
            f"residents) cut district heat exposure from {t['exposure_before']:,.0f} to "
            f"{t['exposure_after']:,.0f} person·°C (<b>{m(t['exposure_change_pct'], 0)}%</b>), more "
            "than any single measure applied everywhere."),
          p(f"<b>App v1.11: heat model v3 on Sentinel-2.</b> The figures above come from this "
            "report's straight-line model. Since app v1.11 the app's Sentinel-2 view, every test "
            "city and any city analysed in the app use heat model v3's machinery (Section 4.6, "
            "step 5: neighbour rings, terrain, distance to open desert, one smooth curve per "
            "input) on the Sentinel-2 shares plus GHSL's built-up share, on every built-up block: "
            f"spatial R² {f.r2_spatial_cv:.2f} → <b>{s2v3['r2SpatialCv']:.2f}</b> (MAE "
            f"±{s2v3['maeSpatialCv']:.2f} °C, {s2v3['nBlocks']:,} blocks; "
            f"{s2v3['r2SpatialCv2km']:.2f} and {s2v3['r2SpatialCv3km']:.2f} with 2 and 3 km "
            "tiles). Street trees and pocket parks are then measured on the model as in the EnMAP "
            f"model: {m(s2v3['treesDeltaC'])} °C per unit area ({m(s2v3['treesDeltaCWeak'])} to "
            f"{m(s2v3['treesDeltaCStrong'])}) and {m(s2v3['pocketParkDeltaC'])} °C "
            f"({m(s2v3['pocketParkDeltaCWeak'])} to {m(s2v3['pocketParkDeltaCStrong'])}), close to the "
            f"EnMAP model's {m(en['treesDeltaC'])} and {m(en['pocketParkDeltaC'])}. In the app, one "
            "measure in every block then removes 68 / 37 / 55 / 55% of heat exposure (cool roofs, "
            "street trees, cool pavements, pocket parks; street trees 26% with the straight line) "
            "and the targeted cool roofs + pocket parks plan still −89% (527 instead of 530 "
            "person·°C); the app's self-test checks these figures."),
          figure(figs["interventions"], 0.92 * TEXT_W,
                 "<b>Figure 4.</b> Change in Nasr City heat exposure. Blue: each measure at full "
                 "adoption within its cap in every block. Orange: the targeted plan shown in the "
                 "app screenshots (Section 8)."),
          p("5.4  Value of hyperspectral data", H2),
          p(f"<b>Block heat, straight-line models: EnMAP adds clear value.</b> EnMAP block spectra alone explain block LST "
            f"at R² {h.loc['EnMAP full spectrum', 1000]:.2f}, against "
            f"{h.loc['Sentinel-2 (6 bands)', 1000]:.2f} for Sentinel-2 and "
            f"{h.loc['EnMAP reduced to Sentinel-2 bands', 1000]:.2f} for the same EnMAP scene "
            "reduced to Sentinel-2's bands, so the gain comes from spectral detail, not from the "
            f"sensor or date. Added to our features: {h.loc['Our features + EnMAP', 1000]:.2f} "
            f"versus {h.loc['Our features + Sentinel-2', 1000]:.2f}. The advantage holds with 2 and "
            f"3 km held-out tiles ({h.loc['Our features + EnMAP', 2000]:.2f} and "
            f"{h.loc['Our features + EnMAP', 3000]:.2f} versus "
            f"{h.loc['Our features + Sentinel-2', 2000]:.2f} and "
            f"{h.loc['Our features + Sentinel-2', 3000]:.2f})."),
          figure(figs["hyperspectral"], 0.95 * TEXT_W,
                 "<b>Figure 5.</b> Spatial cross-validated R² of block LST by predictor set and "
                 f"held-out tile size. {ENMAP_CREDIT}."),
          p("<b>Block heat, today's model: the six EnMAP materials match Sentinel-2; the full "
            f"spectrum beats it.</b> Heat model v3 was refitted on the same {evs_all['blocks']:,} "
            "blocks with the same buildings, shadow, terrain, neighbour rings and thermal footprint, "
            f"changing only the surface inputs, over {evs_all['repeats']} random splits of the 1 km "
            "tiles (Table 4b; <i>check_enmap_vs_s2.py</i>). The app's EnMAP materials gain "
            f"{evs_app['r2_gain']:+.3f} R² over Sentinel-2 unmixed with the same library (95% range "
            f"{evs_app['range95'][0]:+.3f} to {evs_app['range95'][1]:+.3f}): no clear "
            "difference. EnMAP's full spectrum, as 20 principal components, gains "
            f"{evs_full['r2_gain']:+.3f} ({evs_full['range95'][0]:+.3f} to "
            f"{evs_full['range95'][1]:+.3f}) over everything Sentinel-2 offers together, and the "
            "gain holds with 2 and 3 km tiles. The spectrum carries extra heat information that "
            "the six materials miss; heat model v4 was built to use it (Section 4.6, step 6). This second comparison was added "
            "after a one-split trial run. One April EnMAP scene is compared with a three-summer "
            "Sentinel-2 median."),
          KeepTogether([table([["Surface inputs of heat model v3", "R², 1 km tiles", "2 km",
                                "3 km", "Typical error (1 km)"]]
                + [[label] + [f"{evs_all['results'][f'main {k} m']['scores'][key]['r2']:.3f}"
                              for k in (1000, 2000, 3000)] + [f"{evs[key]['mae_c']:.2f} °C"]
                   for label, key in (
                       ("None (buildings, shadow, terrain)", "none"),
                       ("Sentinel-2, simple classes", "s2 classes"),
                       ("Sentinel-2, unmixed with our library", "s2 unmixed"),
                       ("Sentinel-2, everything together", "s2 everything"),
                       ("EnMAP cut to Sentinel-2 bands, unmixed", "enmap as s2"),
                       ("EnMAP, the app's six materials + depths", "enmap app"),
                       ("EnMAP, full spectrum", "enmap spectrum"))],
                [0.4, 0.16, 0.12, 0.12, 0.2]),
          p("<b>Table 4b.</b> Like-for-like test of surface inputs, December 2026. Mean over the "
            "random splits, so they differ slightly from the app's fixed split.", CAPTION)]),
          p(f"<b>Built vs desert: EnMAP adds nothing here.</b> The single BSI index reaches a "
            f"balanced accuracy of {bsi_acc:.2f}; all six Sentinel-2 bands reach {s2_acc:.2f}, "
            f"more than EnMAP's full spectrum ({en_full:.2f}) or EnMAP reduced to Sentinel-2 bands "
            f"({en_sim:.2f}). Adding EnMAP to Sentinel-2 changes accuracy from {r.fused[0]:.3f} to "
            f"{r.fused[1]:.3f} (fold spread ±{r.fused[2]:.3f}). A {r.extra['s2_scenes']}-day "
            "Sentinel-2 median beats a single EnMAP date for this task; the remaining confusion is "
            "spatial (mixed pixels), not spectral."),
          p(f"<b>PCA or MNF: the same answer.</b> Of EnMAP's {mn['n_bands']} bands, "
            f"{mn['eig_above_3']} MNF components have a signal-to-noise eigenvalue above 3 and "
            f"{mn['eig_above_10']} above 10. With the same number of components, MNF and PCA give "
            "the same block-heat R², and both stay below ridge regression on all bands "
            f"({h.loc['EnMAP full spectrum', 1000]:.2f} alone, "
            f"{h.loc['Our features + EnMAP', 1000]:.2f} with our features): ridge already copes "
            "with correlated bands, and the heat signal is spread over many weak components. "
            "MNF separates built from desert about one point better than PCA, within the spread "
            "between folds. The EnMAP gain therefore does not depend on how the spectra are "
            "compressed, and the tests keep their methods (Table 4)."),
          KeepTogether([table([["Compression", "Components", "Built vs desert", "Heat, spectra only",
                  "Heat, + our features"]]
                + [[x["method"], str(x["components"]),
                    f"{x['built_vs_desert']:.3f} ± {x['built_vs_desert_std']:.3f}",
                    f"{x['heat_spectra']:.2f}", f"{x['heat_with_features']:.2f}"]
                   for x in mn["rows"]]
                + [["All bands (in use)", str(mn["n_bands"]), "–",
                    f"{h.loc['EnMAP full spectrum', 1000]:.2f}",
                    f"{h.loc['Our features + EnMAP', 1000]:.2f}"]],
                [0.24, 0.14, 0.22, 0.2, 0.2]),
          p("<b>Table 4.</b> EnMAP compressed by standardised PCA or MNF: balanced accuracy "
            "(± spread over folds) and block-heat R², 1 km held-out tiles, fitted inside the "
            "training folds. Built vs desert with all bands is not run (PCA to 20 is the "
            "method in use).", CAPTION)]),
          p(f"<b>Sub-pixel roofs: ACE finds them, the spectral angle does not.</b> With 1% false "
            f"alarms, ACE finds {ace_pd.loc[0.1, 'ACE']:.0%} of implanted roofs that fill a tenth "
            f"of a pixel, against {ace_pd.loc[0.1, 'SAM']:.0%} for SAM, "
            f"{ace_pd.loc[0.1, 'MF']:.0%} for the matched filter and {ace_pd.loc[0.1, 'CEM']:.0%} "
            f"for CEM; at 20% fill ACE and the matched filter find almost all of them "
            "(Table 5). This repeats the course's result on our own scene. It is an upper bound: "
            "the mixing is linear and the targets come from the same roof as the signature. "
            f"On the whole scene, ACE above the 99.8th percentile of background scores "
            f"({ace_sum['threshold_ace']:.3f}) flags {ace_sum['detected_pixels']} pixels in "
            f"{ace_sum['sites_total']} sites, {ace_sum['detected_share_on_roofs']:.0%} of them on "
            "building footprints. A blind check (Dec 2026) labelled "
            f"{ace_sum['sites_in_sheet']} of these sites and {ace_sum['controls_in_sheet']} hidden "
            "control roofs of the same brightness on very-high-resolution imagery (one rater, a "
            "second review of every site, disagreements settled before the key was opened). "
            "Metal roof covered most of the pixels at 16 of 38 detections and 6 of 12 controls "
            "(Fisher p = 0.74); metal roof or mixed at 30 of 38 and 9 of 12. So ACE finds roofs "
            "like its target, a pale coated metal roof (all 7 elevated rail stations in the sheet "
            "and most airport hangars are detections), not metal roofs in general; older metal "
            "factory sheds were left out. Detections averaged 48.3 °C summer LST against 48.7 °C "
            "for the controls, so these roofs are not hotter than other bright roofs "
            "(<i>docs/ace/results.md</i>)."),
          KeepTogether([table([["Roof fills", "SAM", "MF", "CEM", "ACE"]]
                + [[f"{f:.0%} of pixel"] + [f"{ace_pd.loc[f, d]:.0%} ({ace_auc.loc[f, d]:.2f})"
                                            for d in ("SAM", "MF", "CEM", "ACE")]
                   for f in ace_pd.index],
                [0.2, 0.2, 0.2, 0.2, 0.2]),
          p("<b>Table 5.</b> Implanted roof pixels found at 1% false alarms (area under the ROC "
            "curve in brackets), 1,000 implanted and 5,000 clean background pixels per fill. "
            f"Script: <i>analysis/make_ace_map.py</i>. {ENMAP_CREDIT}.", CAPTION)]),
          p("<b>Decision.</b> This report's model stays on Sentinel-2, which covers every summer "
            "and every city. EnMAP's value is in explaining heat, and the same block-heat test in "
            "three more cities gives the same answer (Section 5.6). Since November 2026 the app "
            "runs Cairo on EnMAP material fractions unmixed with a spectral library checked by eye "
            f"(heat model v4: spatial R² {en['r2Enmap']:.2f} against "
            f"{en.get('r2Sentinel2', float('nan')):.2f} for the Sentinel-2 shares on the same "
            "blocks and folds; <i>docs/spectral_library/README.md</i>), with this report's "
            "Sentinel-2 model one click away (heat model v3 on Sentinel-2 since app v1.11). Algiers, "
            "Dubai and Riyadh have the same choice; Casablanca has no usable EnMAP scene and stays "
            "on Sentinel-2.")]

    s += [p("5.5  Urban growth and heat", H2),
          p(f"Across the model area, building footprint area grew from {gam[g0]:.1f} km² in {g0} "
            f"to {gam[g1]:.1f} km² in {g1} (<b>+{gam[g1] - gam[g0]:.1f} km², "
            f"+{100 * (gam[g1] / gam[g0] - 1):.1f}%</b>), almost every year (Figure 6b). "
            f"{len(gnew):,} blocks ({len(gnew) * cfg.block_size**2 / 1e6:.1f} km²) changed from "
            f"open land to built-up; WorldPop counts {gr['new_residents']:,.0f} residents in them "
            "in 2024. They are partly scattered infill inside the existing city (single blocks "
            "crossing the 10% cut-off, some of which will be noise) and partly compact new "
            "clusters on the southern desert edge (Figure 6a). Nasr City itself was already "
            "built: its building area rose only "
            f"from {gad[g0]:.2f} to {gad[g1]:.2f} km², mostly by densification."),
          p(f"<b>New development runs hot.</b> Newly built blocks average "
            f"{gheat.loc['Built 2016-2023', 'mean_lst_c']:.1f} °C in summer, against "
            f"{gheat.loc['Built before 2016', 'mean_lst_c']:.1f} °C for blocks built before {g0} "
            f"and {gheat.loc['Still open', 'mean_lst_c']:.1f} °C for open desert (Figure 6c). "
            "Building on sand cools the surface somewhat, but new districts stay about "
            f"{gheat.loc['Built 2016-2023', 'mean_lst_c'] - gheat.loc['Built before 2016', 'mean_lst_c']:.0f} °C "
            "hotter than mature neighbourhoods with their trees and shade, so cooling measures "
            "are best designed in while these areas are still being built. This is a "
            "comparison across places in one period, not a measured change over time."),
          figure(figs["urban_growth"], TEXT_W,
                 f"<b>Figure 6.</b> Urban growth {g0}–{g1} from Google Open Buildings Temporal. "
                 "(a) Block classes, same colours as the app's Growth view; the box marks Nasr "
                 "City. (b) Building footprint area per year. (c) Mean summer LST (2023–25) by "
                 "class, with block counts."),
          table([["Presence cut-off", f"Footprint area {g0}", f"Footprint area {g1}",
                  "Newly built-up blocks"]]
                + [[f"{t:.1f}" + (" (used)" if t == gcfg["presence_min"] else ""),
                    f"{row.area_first:.1f} km²", f"{row.area_last:.1f} km²",
                    f"{row.newly_built_blocks:,.0f}"] for t, row in gsens.iterrows()],
                [0.25, 0.25, 0.25, 0.25]),
          p("<b>Table 6.</b> Sensitivity to the building-presence cut-off: absolute areas "
            "shift, but growth and the number of newly built blocks stay similar.", CAPTION)]

    def enmap_cell(c: dict) -> str:
        hy = c["hyper"]
        if not hy["available"]:
            return "no cloud-free scene"
        return (f"{hy['r2Multispectral']:.2f} → <b>{hy['r2Hyperspectral']:.2f}</b> "
                f"({date.fromisoformat(hy['acquired']):%d %b %Y})")

    s += [CondPageBreak(90 * mm), p("5.6  Test cities", H2),
          p("To test whether the method transfers, the same pipeline and settings run for one "
            "district in each of four more MENA cities: only the geography, projection and "
            "WorldPop file change (<i>analysis/config/aoi_&lt;city&gt;.yaml</i>, written by "
            "<i>make_city_configs.py</i>). Each city gets its own model area, model fit, heat "
            "reference (its own urban median) and app district, with the same data window "
            f"({period}). All four run in the app next to Nasr City."),
          table([["City (district)", "Model blocks", "Spatial R², straight line → v3 (MAE)", "Median block LST",
                  "Residents (display)", "Heat exposure", "Sentinel-2 → EnMAP R²"]]
                + [["Cairo (Nasr City)", f"{s2v3['nBlocks']:,}",
                    f"{f.r2_spatial_cv:.2f} → <b>{s2v3['r2SpatialCv']:.2f}</b> (±{s2v3['maeSpatialCv']:.1f} °C)",
                    f"{float(d.lst_c.median()):.1f} °C", f"{e.residents:,.0f}",
                    f"{e.exposure_person_degC:,.0f}",
                    f"{h.loc['Our features + Sentinel-2', 1000]:.2f} → "
                    f"<b>{h.loc['Our features + EnMAP', 1000]:.2f}</b> "
                    f"({date.fromisoformat(r.district['hyperspectral']['acquired']):%d %b %Y})"]]
                + [[f"{c['city']} ({c['district']})", f"{c['n_model']:,}",
                    f"{c['r2_lin']:.2f} → <b>{c['r2']:.2f}</b> (±{c['mae']:.1f} °C)", f"{c['lst_median']:.1f} °C",
                    f"{c['residents']:,.0f}", f"{c['exposure']:,.0f}", enmap_cell(c)]
                   for c in tc],
                [0.19, 0.1, 0.14, 0.12, 0.13, 0.11, 0.21]),
          p("<b>Table 7.</b> Test cities next to Cairo. Spatial R² with 1 km held-out tiles, for "
            "this report's straight-line Sentinel-2 model and for heat model v3 on the same "
            "Sentinel-2 inputs (app v1.11; model blocks and MAE for v3); "
            "median LST, residents and heat exposure (person·°C above each city's own urban "
            "median) for the app's display district; last column: block-heat R² with our features "
            "plus Sentinel-2 versus plus EnMAP spectra, same blocks and folds (Section 5.4).",
            CAPTION),
          p(f"<b>The model transfers.</b> With this report's straight-line model, spatial R² ranges "
            f"from {min(c['r2_lin'] for c in tc):.2f} to {max(c['r2_lin'] for c in tc):.2f}, against "
            f"{f.r2_spatial_cv:.2f} in Cairo: enough to rank blocks, not to predict one block. Heat "
            "model v3 on the same Sentinel-2 inputs (app v1.11, Section 5.3) raises it to "
            f"{min(c['r2'] for c in tc):.2f}–{max(c['r2'] for c in tc):.2f}, against "
            f"{s2v3['r2SpatialCv']:.2f} in Cairo. As in Cairo, every city uses the literature value for cool roofs. What "
            "transfers is the method, refitted on each city's own data: Cairo's fitted model "
            "applied unchanged fails elsewhere (Section 6.2)."),
          p(f"<b>Hyperspectral data helps in every city tested.</b> In all {len(tch)} test cities "
            "with a usable EnMAP scene, EnMAP spectra explain block heat better than Sentinel-2 "
            "with the same features, blocks and folds: "
            + "; ".join(f"{c['city']} {c['hyper']['r2Multispectral']:.2f} → "
                        f"{c['hyper']['r2Hyperspectral']:.2f}" for c in tch)
            + ". The scenes come from different seasons and years (2022–2024), so the gain does "
              "not depend on one date. Casablanca's only daytime scene (17 January 2024) has "
              "cloud over the district and is not used."),
          p("<b>Data gaps.</b> Google Open Buildings 2.5D Temporal covers Algiers but not "
            "Casablanca, Dubai or Riyadh, where most heights come from GHSL's 100 m built-up height "
            "and there is no growth view; the test cities use OSM footprints only. In Algiers, building area in the display district grew from "
            f"{tc[0]['growth']['builtFirstKm2']:.2f} to {tc[0]['growth']['builtLastKm2']:.2f} km² "
            f"({tc[0]['growth']['firstYear']}–{tc[0]['growth']['lastYear']}), with "
            f"{tc[0]['growth']['newBlocks']} newly built blocks; blocks over the sea (NDVI &lt; 0) "
            "are left out of the growth classes. The test cities have no material spot check or "
            "local validation yet.")]

    # ---------------------------------------------------------------- 5.7 EnMAP model
    hm = json.loads((EXPORT_DIR / "heat_model.json").read_text(encoding="utf-8"))
    enc, hmj = pd.Series(hm["coefficients"]), hm["scores"]
    samc = sam_sum["comparison"]
    pc = unmix_sum["pixel_checks"]
    vcont = val["continuous"]
    loa = {k: (v["loa_high"] - v["loa_low"]) / 2 for k, v in vcont.items()}
    roof_share = pc["osm_roof_mean_fractions"]["Pale roof"] + pc["osm_roof_mean_fractions"]["Dusty roof"]
    s += [CondPageBreak(90 * mm), p("5.7  The app's model after the course: EnMAP materials", H2),
          p("In November 2026 the team took the NSA Space Academy hyperspectral course and applied "
            "its methods to the EnMAP scene of 22 April 2025. Since 19 November the app's heat "
            "model takes its materials from EnMAP instead of the Sentinel-2 rule of Section 4.3. "
            "Every step is reproduced in notebooks 07 and 08 from saved results, because the EnMAP "
            "licence does not allow sharing the imagery."),
          bullets([
              f"<b>Spectral library checked by eye.</b> Candidate pixels for sand, pale roof, dusty "
              f"roof, asphalt and vegetation were each confirmed on high-resolution imagery; "
              f"{sum(sam_sum['library_pixels'].values())} passed "
              f"(<i>docs/spectral_library/README.md</i>).",
              f"<b>Material discrimination.</b> The spectral angle ({cite('Kruse et al. 1993', 'kruse1993')}) "
              "alone confuses pale roofs, dusty sand and paving, which have similar shapes. Adding "
              "brightness and continuum-removed absorption depths (1730 and 2310 nm for bitumen, "
              "2340 nm for carbonate) raised leave-one-out accuracy from "
              f"{samc['angle']['leave_one_out_accuracy']:.0%} to "
              f"{samc['angle_brightness_depths']['leave_one_out_accuracy']:.0%}, OSM roofs classed as "
              f"roof from {samc['angle']['osm_roof_as_roof_class']:.0%} to "
              f"{samc['angle_brightness_depths']['osm_roof_as_roof_class']:.0%}, and cut unclassified "
              f"pixels from {samc['angle']['unclassified_share']:.0%} to "
              f"{samc['angle_brightness_depths']['unclassified_share']:.0%}.",
              f"<b>Fully constrained unmixing</b> ({cite('Heinz &amp; Chang 2001', 'heinz2001')}) splits "
              "each 30 m pixel into six fractions (the five classes plus shade), each ≥ 0 and summing "
              f"to 1; median residual RMSE {pc['residual_rmse_median']:.4f} reflectance. Pixels under "
              f"OSM roofs come out {roof_share:.0%} roof on average, open ground "
              f"{pc['open_ground_mean_fractions']['Sand / bare ground']:.0%} sand. "
              "Fractions are averaged to the 90 m blocks.",
              "<b>Heat model.</b> The same linear model and spatial test as Section 4.6, with the six "
              "EnMAP fractions (sand as reference) plus building cover and height. Heat model v2 "
              "(app v1.4) sees the fractions as Landsat's thermal sensor does, smoothed to its 100 m "
              "footprint (Gaussian, FWHM 100 m), and adds the three absorption depths above as "
              "predictors; the first EnMAP model (v1, app v1.3) used the 90 m block means. Heat "
              "model v3 (app v1.9) adds the neighbours' surfaces in three rings, terrain and distance "
              "to open desert, with one smooth curve per input (Section 4.6, step 5). Heat model v4 "
              "adds the full spectrum as 20 principal components (step 6).",
          ]),
          table([
              [f"Same {en['modelBlocks']:,} blocks", "Sentinel-2 classes", "EnMAP fractions v1 (app v1.3)",
               "Heat model v2 (app v1.4)", "Heat model v3 (app v1.10)", "Heat model v4 (app v1.14)",
               "EnMAP spectra + our features, ridge"],
              ["Spatial R², 1 km tiles", m(en["r2Sentinel2"]), m(en["r2EnmapV1"]), m(en["r2EnmapV2"]),
               m(v3_scores["1000"]["r2"]), m(en["r2Enmap"]), m(val["split_r2"]["Our features + EnMAP spectra"]["1 km tiles"])],
              ["Spatial R², 2 / 3 km tiles",
               f"{m(hmj['sentinel2']['2000']['r2'])} / {m(hmj['sentinel2']['3000']['r2'])}",
               f"{m(hmj['v1']['2000']['r2'])} / {m(hmj['v1']['3000']['r2'])}",
               f"{m(hmj['v2']['2000']['r2'])} / {m(hmj['v2']['3000']['r2'])}",
               f"{m(v3_scores['2000']['r2'])} / {m(v3_scores['3000']['r2'])}",
               f"{m(en['r2Enmap2km'])} / {m(en['r2Enmap3km'])}", "–"],
              ["Mean absolute error, °C", m(en["maeSentinel2"]), m(en["maeEnmapV1"]), m(en["maeEnmapV2"]),
               m(v3_scores["1000"]["mae_c"]), m(en["maeEnmap"]), m(vcont["Heat model: Our features + EnMAP spectra"]["mae"])],
              ["95% limits of agreement, ± °C",
               m(loa["Heat model: Sentinel-2 materials + buildings"], 1),
               m(loa["Heat model: EnMAP materials + buildings"], 1), "–", "–", "–",
               m(loa["Heat model: Our features + EnMAP spectra"], 1)],
              ["Random 5-fold R² (optimism)",
               m(val["split_r2"]["Sentinel-2 materials + buildings"]["random 5-fold"]),
               m(val["split_r2"]["EnMAP materials + buildings"]["random 5-fold"]), "–", "–", "–",
               m(val["split_r2"]["Our features + EnMAP spectra"]["random 5-fold"])],
          ], [0.19, 0.13, 0.14, 0.13, 0.13, 0.14, 0.14]),
          p("<b>Table 10.</b> Heat model with each material source. All EnMAP columns use the "
            "realigned map (Section 6.4). The app uses heat model v4 since v1.13: the fractions and the "
            "full spectrum together, with a plan moving both (Section 4.6, step 6). The agreement checks of Section 6.3 "
            "(last two rows) were run before heat models v2 to v4.", CAPTION),
          table([["EnMAP fraction", "°C if the whole block were this material, vs sand"]]
                + [[k, m(v)] for k, v in enc.items()
                   if k not in ("roof_frac", "mean_height_m") and not k.startswith("depth_")],
                [0.4, 0.6]),
          p("<b>Table 11.</b> Coefficients of heat model v2 (app v1.4–v1.8; v3 has curves, not "
            "coefficients). Pale roofs are not cooler "
            "than sand here; on heat model v3 this is resolved (Section 6.4). The cool-roof effect comes from "
            "albedo physics, as in Section 4.7. Building cover "
            f"({m(enc['roof_frac'])} °C per unit), height ({m(enc['mean_height_m'])} °C per m) and "
            "the three absorption depths are in the model too; a plan that greens asphalt or sand "
            "changes the depths too, from that surface's library spectrum to vegetation's.", CAPTION),
          p(f"<b>Measured albedo changes the measures.</b> Broadband albedo computed from the library "
            f"spectra is {en['albedoPaleRoof']:.2f} for pale roofs, {en['albedoDustyRoof']:.2f} for "
            f"dusty roofs and {en['albedoAsphalt']:.2f} for asphalt; the proof of concept assumed "
            f"{cr['albedo_dark_roof']} for dark roofs. With {m(cr['dts_per_albedo'], 1)} K per unit "
            f"albedo ({cite('Wang et al. 2020', 'wang2020')}), coating to {cr['albedo_after']:.2f} gives "
            f"{m(en['coolRoofPaleDeltaC'])} °C (pale) and {m(en['coolRoofDustyDeltaC'])} °C (dusty) per "
            f"unit roof area; cool pavement on asphalt {m(en['coolPavementDeltaC'])} °C; a street tree "
            f"on asphalt {m(en['treesDeltaC'])} °C and a pocket park on sand "
            f"{m(en['pocketParkDeltaC'])} °C, both measured on heat model v4: 10% of every eligible "
            "block is greened in the model (the absorption depths and the full spectrum moving from "
            "that surface's library spectrum to vegetation's) and the change in predicted temperature is read per unit of "
            "area. The central value greens the hottest third of eligible blocks and counts the "
            "treated blocks plus the adjacent ring (0–150 m), the part the past-change test supports "
            "(Section 6.4). Every "
            f"effect has a weak end too, which the app shows as a range: half the albedo sensitivity "
            f"({m(en['dtsPerAlbedoWeak'], 1)} K) for roofs and pavements; for trees and parks from the "
            f"treated block alone ({m(en['treesDeltaCDirect'])} °C for trees) to the full spread over "
            f"all three rings ({m(en['treesDeltaCFullSpread'])} °C), widened to the 5th–95th "
            "percentile of the model refitted 30 times on resampled 1 km tiles (trees "
            f"{m(en['treesDeltaCWeak'])} to {m(en['treesDeltaCStrong'])} °C). For comparison, heat "
            "model v2 gave −3.9 °C from the fractions alone and −7.7 °C with the full depth change "
            "(app v1.8 counted half: −5.8 °C), and a model on the whole EnMAP spectrum gives "
            "−3.9 °C. Roofs sit "
            f"in building footprints, split into pale and dusty in EnMAP's proportions; trees and "
            f"pavements act on asphalt outside footprints."),
          p(f"<b>The plan.</b> EnMAP sees asphalt, not sand, as the largest open hot surface, so the "
            f"targeted plan changed from cool roofs + pocket parks to <b>{en['targetedMeasures']}</b> on "
            f"the riskiest third of blocks ({en['targetedBlocks']} blocks): heat exposure "
            f"<b>−{-en['targetedPct']:.0f}%</b> (−{-en['targetedPctWeak']:.0f} to "
            f"−{-en['targetedPctStrong']:.0f}% from the weak to the strong end), "
            f"{en['targetedResidentsCooled']:,.0f} residents in "
            f"cooled blocks. One measure everywhere: cool roofs −{-en['pctCoolRoofs']:.0f}%, street "
            f"trees −{-en['pctStreetTrees']:.0f}%, cool pavements −{-en['pctCoolPavements']:.0f}%, pocket "
            f"parks −{-en['pctPocketParks']:.0f}%."),
          p(f"<b>High-performance coating (app v1.3).</b> The app's ROOF COAT switch compares the "
            f"standard white coating ({cr['albedo_after']:.2f}) with a radiative-cooling paint "
            f"({cr['albedo_high_performance']:.2f}): {m(cr['dts_per_albedo'], 1)} × "
            f"({cr['albedo_high_performance']:.2f} − {cr['albedo_after']:.2f}) = {m(hp_extra, 1)} °C more per "
            f"unit roof area, counting only the extra sunlight reflected. The targeted plan then "
            f"reaches −{-en_plan_hp['targetedPct']:.0f}%. It is a sensitivity test: Cairo dust lowers "
            "any coating's albedo, and the published figures use the standard coating.")]

    # ---------------------------------------------------------------- 6 quality
    s += [p("6  Quality control and validation", H1),
          bullets([
              "<b>Spatial cross-validation</b> for every reported R² and accuracy, with tile sizes "
              "of 1 km and, for the hyperspectral tests, 2 and 3 km.",
              "<b>Coefficient sign checks</b> run with every fit: dark roofs warmer than pale "
              "roofs, vegetation cooler than dark ground and than bare sand. A failed check "
              "switches the measure to literature values. Cool roofs use the literature value "
              "in any case (the regression's dark-roof term rests on about 1% of the district).",
              f"<b>Building heights</b> checked against OSM-tagged heights (n = {hv['n']}): bias "
              f"{m(hv['bias_m'], 1)} m, mean absolute error {hv['mae_m']:.1f} m, median "
              f"{hv['median_abs_err_m']:.1f} m, RMSE {hv['rmse_m']:.1f} m, R² about the 1:1 line "
              f"{hv['r2_1to1']:.2f} (Pearson r = {hv['correlation']:.2f}); Bland–Altman in "
              "Section 6.3.",
              "<b>Data provenance</b>: the app's start-up screen queries the archives for the exact "
              "scene IDs used here and shows a live preview from each satellite; scene lists are "
              "exported with the data.",
              "<b>66 unit tests</b> (pytest) cover classification rules, block aggregation, the model, "
              "intervention arithmetic, the export format, the footprint fill, the station-data parsing, the MNF transform, the target detectors, the buffered cross-validation, the agreement metrics and the quick example's numbers.",
              "<b>Data confidence per block</b> (high / medium / low) in the app: the weakest of "
              "footprint completeness (against Google Open Buildings 2023 presence), the share of "
              "measured heights, and the population source; machine-learned footprints cap a "
              "block at medium.",
              "<b>354 automated checks run inside the built app</b> (<i>CoolCairo.exe -selftest</i>), "
              "including that every test city's data and maps load; all pass in the build from "
              "this commit, and the app exits with an error if any fails.",
              f"<b>Material classes (milestone M2).</b> {m2_text}",
              "<b>EnMAP material map, blind check (Dec 2026).</b> 150 random points, 30 per mapped "
              "class, were labelled by a team member on high-resolution imagery without seeing the "
              "map. The map's class matches the main material at <b>31%</b> of points and the main or "
              "second material at <b>47%</b> (area-weighted 27% and 43%; Cohen's kappa 0.32 and "
              "macro-F1 0.47 on the 100 points with one clear material). Sand and vegetation are "
              "mapped well (F1 0.71 and 0.72); pale roofs, dusty roofs and asphalt are not (F1 "
              "0.30–0.33), as they look alike at 30 m. Without the 68 borderline points (hazy "
              "imagery, near-equal shares) strict agreement rises only to 40%. The app therefore "
              "takes roof location from building footprints and uses the fractions as averages over "
              "100 m blocks.",
          ])]
    ad, an = air["district"], air["n_scenes"]
    s += [p("6.1  Surface and air temperature", H2),
          p("The model works with surface temperature; people feel air temperature, which "
            "satellites do not measure. East Cairo has one weather station with hourly records "
            f"for {years[0]}–{years[-1]}, {air['station']} "
            f"({cite('NOAA Integrated Surface Database', 'isd')}), about 10 km north-east of the "
            "district, so block-to-block air differences cannot be tested. What can be tested is "
            f"each Landsat morning on its own. On {an} clear summer mornings "
            f"({air['first']} to {air['last']}, station report within "
            f"{r.cfg['air_check']['max_gap_min']} min of the overpass), Nasr City's median surface "
            f"was <b>{ad['offset_mean_c']:.1f} °C hotter than the air</b> (± {ad['offset_sd_c']:.1f} °C; "
            f"air {air['air_at_overpass_mean_c']:.1f} °C on average). Hotter-surface mornings were "
            f"hotter-air mornings: <b>r = {ad['r_air_at_overpass']:.2f}</b> with air temperature at "
            f"the overpass and r = {ad['r_air_daytime_max']:.2f} with the day's highest air "
            f"temperature (mean {air['air_daytime_max_mean_c']:.1f} °C). The station reports whole "
            "degrees, which caps how high r can be. Surface temperature therefore tracks the heat "
            "people feel from day to day, but is not the same number, and a cooling of a "
            "block's surface cools the air above it much less (Section 7)."),
          figure(figs["air_check"], 0.55 * TEXT_W,
                 "<b>Figure 7.</b> Nasr City median Landsat surface temperature against air "
                 f"temperature at {air['station']} at the same time (NOAA ISD), one dot per clear "
                 "summer morning. Dashed: air plus the mean difference.")]
    sa_path = REPO_ROOT / "results" / "surface_air.json"
    if sa_path.exists() and "surface_air_day" in figs:
        sa = json.loads(sa_path.read_text(encoding="utf-8"))
        s += [p("Over a whole summer day the picture is the same (Figure 7b). Averaged over every "
                f"June–August hour of {sa['years'][0]}–{sa['years'][-1]}, the air at the airport is "
                f"coolest at dawn and peaks at <b>{sa['airPeakC']:.1f} °C around {sa['airPeakHour']}:00</b>, "
                "hours after the satellite passes. The ground in ERA5-Land, the Copernicus reanalysis "
                f"({cite('Muñoz-Sabater et al. 2021', 'era5land')}; top 7 cm of soil in the 9 km cell over "
                "the district, read through the Open-Meteo archive), keeps heating until early afternoon. "
                "So Landsat's 10:30 surface is not the day's hottest surface, and sunlit surfaces in the "
                f"afternoon are likely hotter still. At the overpass the district's surface "
                f"({sa['surfaceMeanC']:.1f} °C) is {sa['surfaceMeanC'] - sa['airAtOverpassC']:.0f} °C above the air. "
                "ERA5-Land soil is a rural model value, not a roof or a street, so the chart shows the "
                "shape of the day, not the district's surface temperature at other hours. The app shows the "
                "same chart under <i>Analysis maps</i> in the Heat view."),
              figure(figs["surface_air_day"], 0.75 * TEXT_W,
                     "<b>Figure 7b.</b> Mean summer day: 2 m air temperature at "
                     f"{sa['station']} (NOAA ISD), ERA5-Land top-soil temperature, and Nasr City's "
                     f"median Landsat surface temperature at the overpass ({sa['nScenes']} mornings; bar: "
                     "10th to 90th percentile).")]

    s2f, enf, spf = ("Sentinel-2 materials + buildings", "EnMAP materials + buildings",
                     "Our features + EnMAP spectra")
    br, rfr, tr = rob["buffer_r2"], rob["random_forest_r2_200m"], rob_tr
    s += [p("6.2  Robustness of the heat model", H2),
          p("Three checks from the course's GeoAI session (week 3), run on the app v1.3 models "
            "(EnMAP fractions before heat model v2) and the same blocks and "
            f"1 km tiles as every R² above ({rob['blocks']:,} blocks, {rob['folds']} folds; "
            "<i>analysis/make_robustness.py</i>, outputs in <i>docs/robustness/</i>)."),
          p("<b>Buffer between training and test.</b> Landsat's thermal pixel is about 100 m, so "
            "blocks on either side of a tile edge share part of their temperature. Dropping "
            "training blocks within 200 m of each held-out tile "
            f"({cite('Roberts et al. 2017', 'roberts2017')}) lowers R² by at most "
            f"{rob['max_r2_drop_at_200m']:.3f}: {br[s2f]['0']:.2f} → {br[s2f]['200']:.2f} for "
            f"this report's model, {br[enf]['0']:.2f} → {br[enf]['200']:.2f} for the app's EnMAP "
            f"fractions, {br[spf]['0']:.2f} → {br[spf]['200']:.2f} with the full EnMAP spectra "
            f"(at 500 m: {br[s2f]['500']:.2f}, {br[enf]['500']:.2f}, {br[spf]['500']:.2f}). The "
            "scores in this report are not inflated by leakage across tile edges."),
          p("<b>A random forest next to our models.</b> With the 200 m buffer, a random forest "
            f"on the same features reaches R² {rfr[s2f]:.2f} (Sentinel-2 shares) and "
            f"{rfr[enf]:.2f} (EnMAP fractions), against {br[s2f]['200']:.2f} and "
            f"{br[enf]['200']:.2f} for the linear model, so part of the effect is not linear; on "
            f"the full spectra, ridge regression stays ahead ({br[spf]['200']:.2f} against "
            f"{rfr[spf]:.2f}). EnMAP beats Sentinel-2 with either model. The app keeps the linear "
            "model on purpose: each measure's effect is one visible coefficient, and effects add "
            "up across measures, which a forest does not offer."),
          p("<b>Domain shift.</b> Cairo's model applied unchanged to the test cities misses "
            "their level by "
            + ", ".join(f"{tr.loc[c, 'cairo_bias_c']:+.1f} °C ({c})" for c in tr.index)
            + "; even after removing that offset it explains almost none of the block-to-block "
            f"pattern (R² {tr.cairo_r2_bias_removed.min():.2f} to "
            f"{tr.cairo_r2_bias_removed.max():.2f}) and ranks blocks worse than each city's own "
            f"model (Spearman {tr.cairo_spearman.min():.2f}–{tr.cairo_spearman.max():.2f} against "
            f"{tr.own_spearman.min():.2f}–{tr.own_spearman.max():.2f}). A model refitted on 300 "
            "local blocks recovers most of the full local score (Table 8), and Landsat gives "
            "every block a label, so the pipeline refits in each city. The vegetation "
            f"({rob_co.loc['veg_frac'].min():.1f} to {rob_co.loc['veg_frac'].max():.1f} °C) and "
            f"sand (+{rob_co.loc['soil_frac'].min():.1f} to +{rob_co.loc['soil_frac'].max():.1f} °C) "
            "effects are similar in all five cities; the dark-roof coefficient changes sign "
            f"({rob_co.loc['dark_roof_frac'].min():+.1f} to "
            f"{rob_co.loc['dark_roof_frac'].max():+.1f} °C), "
            "so no city's roof effect should be reused elsewhere."),
          KeepTogether([table([["City", "Own model R²", "Cairo model R²", "Cairo bias",
                                "Cairo, bias removed", "Own model, 300 blocks"]]
                + [[c, f"{row.own_r2:.2f}", f"{row.cairo_r2:.1f}", f"{row.cairo_bias_c:+.1f} °C",
                    f"{row.cairo_r2_bias_removed:.2f}", f"{row.own_r2_300_local_blocks:.2f}"]
                   for c, row in tr.iterrows()],
                [0.16, 0.16, 0.17, 0.15, 0.18, 0.18]),
          p("<b>Table 8.</b> Cairo's heat model (Sentinel-2 shares + buildings) applied unchanged "
            "to the test cities, against each city's own model, spatial R² with 1 km held-out "
            "tiles. Last column: own model trained on 300 random blocks per fold (mean of 10 "
            "draws).", CAPTION)])]

    sun_path = REPO_ROOT / "results" / "sunlit_only.json"
    if sun_path.exists():
        sun = json.loads(sun_path.read_text(encoding="utf-8"))
        sv, shw = sun["versions"], sun["pixel_shadow"]

        def sun_row(label: str, key: str) -> list[str]:
            v = sv[key]
            a = v["scores"]["all"]
            return [label, f"{1 - v['pixels_kept']:.0%}", f"{a['r2']:.3f}", f"±{a['mae_c']:.2f} °C",
                    f"{m(v['effects_c']['trees'], 1)} °C", f"{m(v['effects_c']['parks'], 1)} °C",
                    f"{v['same_main_material']:.0%}"]

        rnd = [v for k, v in sv.items() if k.startswith("random, as many as 2%")]
        rr = [v["scores"]["all"]["r2"] for v in rnd]
        rs = [v["same_main_material"] for v in rnd]
        only = sv["sunlit blocks only (training)"]["scores"]
        base = sv["all pixels (the app)"]["scores"]
        s += [p("<b>Sunlit pixels only (December 2026).</b> The jury of the UN review (10 December "
                "2026) suggested repeating the analysis without shaded pixels. Building shadows were "
                "modelled at 4 m for the sun at the EnMAP scene "
                f"({sun['scene_sun']['elevation_deg']:.0f}° high); on average "
                f"{shw['mean']:.1%} of a 30 m pixel is in shadow. Leaving out every pixel above a "
                "shadow limit, then recomputing the fractions, the heat model and the tree and park "
                f"effects on the same {sun['common_blocks']:,} blocks and 1 km tiles, changes almost "
                f"nothing (Table 12). Dropping as many pixels at random as the 2% limit does gives R² "
                f"{min(rr):.3f}–{max(rr):.3f} and the same main material in {min(rs):.0%} of blocks, so "
                "most of the small change comes from having fewer pixels, not from shade "
                "(<i>analysis/check_sunlit_only.py</i>)."),
              KeepTogether([table([
                  ["EnMAP pixels used", "Left out", "R²", "Error", "Street trees", "Pocket parks",
                   "Same main material"],
                  sun_row("All (the app)", "all pixels (the app)"),
                  sun_row("Shadow up to 10%", "sunlit, shadow <= 10%"),
                  sun_row("Shadow up to 5%", "sunlit, shadow <= 5%"),
                  sun_row("Shadow up to 2%", "sunlit, shadow <= 2%"),
              ], [0.22, 0.11, 0.1, 0.13, 0.14, 0.14, 0.16]),
                  p("<b>Table 12.</b> Heat model v3 without shaded EnMAP pixels, scored on held-out 1 km "
                    "tiles. Effects are per unit of block area. Last column: blocks whose largest "
                    "material stays the same.", CAPTION)]),
              p("Training only on blocks with almost no shade at the Landsat overpass (2% or less, "
                f"{sun['sunlit_blocks']:,} blocks) is worse: R² falls from {base['all']['r2']:.2f} to "
                f"{only['all']['r2']:.2f}, and on shaded blocks from {base['shaded blocks']['r2']:.2f} to "
                f"{only['shaded blocks']['r2']:.2f}. Shade is part of what makes a block cool, so the model "
                "measures it instead of removing it. One limit: the 100 m Landsat temperature cannot be "
                "split into sunlit and shaded parts, so the temperatures themselves keep their shade.")]

    # ---------------------------------------------------------------- 6.3 validity
    sr, opt, vc, st = val["split_r2"], val["optimism_r2"], val["continuous"], val["stable"]
    tiles = [k for k in sr[spf] if k != "random 5-fold"]
    hm, hs = vc[f"Heat model: {spf}"], vc[f"Heat model: {s2f}"]
    he = vc[f"Heat model: {enf}"]
    bh = vc["Building heights: Open Buildings vs OSM tags"]
    hot_word = "too cool" if hm["hot_bias"] < 0 else "too hot"
    pairs, yrs = st["pairs"], st["years"]
    rk_path = REPO_ROOT / "results" / "residual_kriging.json"
    if rk_path.exists():
        rk = json.loads(rk_path.read_text(encoding="utf-8"))
        vg, kr, ho = rk["variogram"], rk["regressionKriging"], rk["heldOut"]
        s += [p(f"<b>Where the model's errors lie (December 2026, diagnostic only).</b> The held-out "
                f"errors of the app's EnMAP heat model v3 ({rk['blocks']:,} blocks, {rk['folds']} folds of "
                f"1 km tiles) are not random in space: neighbouring blocks err the same way (Moran's I "
                f"{rk['moransI']['I']:.2f}, z = {rk['moransI']['z']:.0f}), and an exponential variogram puts "
                f"the reach of that pattern at about <b>{vg['practicalRangeM']:,.0f} m</b> with almost no "
                f"nugget ({vg['structuredShare']:.0%} of the error variance is spatially structured). "
                f"Kriging the residuals of training blocks onto held-out ones (regression-kriging, "
                f"{cite('Hengl et al. 2007', 'hengl2007')}; residuals from an inner cross-validation, so "
                f"the gain is honest) raises held-out R² from {ho['r2']:.2f} to <b>{kr['r2']:.2f}</b> "
                f"(error {ho['mae_c']:.2f} → {kr['mae_c']:.2f} °C). The app does not use it: kriging "
                "fills in the measured temperature of a place, and a plan changes surfaces, not "
                "places, so no plan result would change. The ~1 km reach points to one missing "
                "neighbourhood-scale input (wind exposure, the wider terrain or building age) "
                "(<i>docs/residual_kriging.md</i>).")]

    s += [p("6.3  Validation design and agreement", H2),
          p("Checks from the course's accuracy-assessment session (week 3), following "
            f"{cite('Stehman &amp; Foody 2019', 'stehman2019')}: state how the test was designed, "
            "show what a weaker design would have claimed, and report agreement with more than "
            "one number (<i>analysis/make_validity.py</i>, outputs in <i>docs/validity/</i>)."),
          p("<b>Random versus spatial split.</b> With random 5-fold cross-validation, "
            "neighbouring blocks that share heat fall on both sides of the split. The same "
            f"models then score R² {sr[s2f]['random 5-fold']:.2f}, {sr[enf]['random 5-fold']:.2f} "
            f"and {sr[spf]['random 5-fold']:.2f} (Sentinel-2 shares, EnMAP fractions, EnMAP "
            f"spectra), against {sr[s2f]['1 km tiles']:.2f}, {sr[enf]['1 km tiles']:.2f} and "
            f"{sr[spf]['1 km tiles']:.2f} with held-out 1 km tiles: a random split would "
            f"overstate R² by {min(opt.values()):.2f}–{max(opt.values()):.2f}. The gap is small "
            "because blocks are 90 m and the features are block averages, but it grows with "
            f"the size of the held-out area for the spectra model ({sr[spf][tiles[0]]:.2f} at "
            f"{tiles[0][:-6]} to {sr[spf][tiles[-1]]:.2f} at {tiles[-1][:-6]}), while the "
            "material models stay flat (Table 9). Every R² in this report uses held-out 1 km "
            "tiles."),
          KeepTogether([table([["Features", "Random 5-fold"] + tiles]
                + [[f, f"{sr[f]['random 5-fold']:.2f}"] + [f"{sr[f][k]:.2f}" for k in tiles]
                   for f in (s2f, enf, spf)],
                [0.32, 0.14, 0.135, 0.135, 0.135, 0.135]),
          p("<b>Table 9.</b> Heat-model R² by validation design: same blocks and models "
            f"({val['blocks']:,} blocks, {val['folds']} folds); columns after the second: "
            "held-out square tiles of that size. EnMAP materials: the first fractions model (app "
            "v1.3); heat model v2 is scored in Table 10.", CAPTION)]),
          p("<b>Agreement, not only R².</b> R² cannot see a constant offset, so each continuous "
            "product also gets bias, RMSE, R² about the 1:1 line and Bland–Altman limits of "
            f"agreement ({cite('Bland &amp; Altman 1986', 'bland1986')}). On held-out 1 km tiles "
            f"the EnMAP-spectra heat model has bias {m(round(hm['bias'], 2) + 0.0, 2)} °C, MAE {hm['mae']:.2f} °C, "
            f"RMSE {hm['rmse']:.2f} °C, and 95 % of blocks fall within {m(hm['loa_low'], 1)} to "
            f"{m(hm['loa_high'], 1)} °C of the measurement (Sentinel-2 model: RMSE "
            f"{hs['rmse']:.2f} °C, limits {m(hs['loa_low'], 1)} to {m(hs['loa_high'], 1)} °C). "
            f"The error depends on the level (Bland–Altman slope {m(hm['ba_slope'], 2)}; "
            f"Sentinel-2 model {m(hs['ba_slope'], 2)}): like any regression, the models pull "
            f"extremes towards the average, so they are {hot_word} for the hottest "
            f"{val['hot_share']:.0%} of blocks (above {hm['hot_threshold']:.1f} °C) by "
            f"{abs(hm['hot_bias']):.1f} °C on average with EnMAP spectra, "
            f"{abs(he['hot_bias']):.1f} °C with EnMAP fractions and {abs(hs['hot_bias']):.1f} °C "
            "with Sentinel-2 shares. The app ranks blocks by measured Landsat temperature, not "
            "by the model, so the hottest blocks are still found; but a modelled cooling for "
            "those blocks is an average effect, not a forecast of their exact temperature."),
          p(f"Building heights from Open Buildings against OSM tags (n = {bh['n']:,}) show why R² "
            f"about 1:1 matters: Pearson r² is {bh['pearson_r2']:.2f}, but R² about the 1:1 line "
            f"is only {bh['r2_1to1']:.2f} (bias {m(bh['bias'], 1)} m, RMSE {bh['rmse']:.1f} m, "
            f"limits {m(bh['loa_low'], 0)} to {m(bh['loa_high'], 0)} m). Heights enter the heat "
            "model only as a block average, and OSM tags are used wherever they exist (Figure 8)."),
          figure(REPO_ROOT / "docs" / "validity" / "bland_altman.png", TEXT_W,
                 "<b>Figure 8.</b> Bland–Altman plots: estimate minus reference against their "
                 "mean (left, shading: number of blocks, log scale; right, one dot per building). "
                 "Blue: mean bias and "
                 "95 % limits of agreement; red: trend of the error with the level. Left: heat "
                 "model with EnMAP spectra, out-of-fold predictions on held-out 1 km tiles. Right: "
                 "Open Buildings heights against OSM-tagged heights."),
          p("<b>What change Landsat can see.</b> Blocks already built-up in 2016 with little "
            f"change by 2023 ({st['blocks']:,} blocks) should keep their temperature pattern "
            f"from one summer to the next. Comparing the summer medians of {yrs[0]}–{yrs[-1]} ("
            + ", ".join(f"{n} scenes in {y}" for y, n in st["scenes_per_year"].items())
            + "), the whole area shifts with the weather ("
            + "; ".join(f"{q['from']} → {q['to']}: {m(q['offset'], 1)} °C" for q in pairs)
            + "). After removing that shift, a stable block still moves by "
            f"{st['resid_sd_mean']:.2f} °C (standard deviation), and 95 % of stable blocks move "
            f"by less than <b>{st['threshold_95_mean']:.1f} °C</b> (mean over the three pairs of "
            f"summers, {min(q['threshold_95'] for q in pairs):.1f}–"
            f"{max(q['threshold_95'] for q in pairs):.1f} °C). This is the detection threshold "
            "for monitoring a pilot with Landsat: a treated block must cool by more than about "
            f"{st['threshold_95_mean']:.1f} °C, compared with similar untreated blocks in the "
            "same summer, before the change can be told apart from year-to-year noise; a group "
            "of treated blocks can show a smaller average change. Construction after 2023 is "
            "not excluded, so the threshold is slightly conservative."),
          ]

    fa, fb, fc, fd = fail["cases"]
    ef = "enmap_fractions"
    s += [p("<b>Failure cases.</b> The three blocks the EnMAP-spectra model gets most wrong on "
            f"held-out tiles (errors above {min(abs(c['residual_c']) for c in (fa, fb, fc)):.1f} °C, "
            f"against a typical error of {fail['residual_sd_c']:.2f} °C), and one spot-check point "
            "the Sentinel-2 rule got wrong (Figure 9; <i>analysis/make_failures.py</i>). The "
            "explanations are our reading of the image, spectrum and block numbers, not a proof."),
          bullets([
              f"<b>A, {m(fa['residual_c'], 1)} °C (model too cool).</b> A road along the edge of a "
              f"bare open lot. The block's own spectrum is dark ({fa[ef]['Asphalt / paved']:.0%} "
              f"asphalt and {fa[ef]['Shade']:.0%} shade fractions), so the model expects paved "
              f"ground, but the measured {fa['measured_c']:.1f} °C is that of the hot lot around "
              "it: Landsat's 100 m thermal pixel is wider than the 90 m block. Lesson: blocks at "
              "the edge of large open land inherit its heat.",
              f"<b>B, {m(fb['residual_c'], 1)} °C (model too hot).</b> Al-Azhar Park: "
              f"{fb[ef]['Vegetation']:.0%} vegetation and a clear red edge in the spectrum, "
              f"measured {fb['measured_c']:.1f} °C. A large irrigated park cools more than the "
              "model's average vegetation effect, which is learnt mostly from street trees and "
              "gardens. Lesson: the app's pocket-park cooling is, if anything, an underestimate "
              "for big parks.",
              f"<b>C, {m(fc['residual_c'], 1)} °C (model too cool).</b> A strip of low, fully "
              f"roofed sheds (mean height {fc['mean_height_m']:.1f} m) between large pale-roofed "
              f"halls, measured {fc['measured_c']:.1f} °C. Its spectrum is as close to pale roof, "
              f"dusty roof and sand ({min(fc['sam_deg'][k] for k in ('Pale roof', 'Dusty roof', 'Sand / bare ground')):.1f}–"
              f"{max(fc['sam_deg'][k] for k in ('Pale roof', 'Dusty roof', 'Sand / bare ground')):.1f}° "
              "spectral angle), so the spectrum cannot say what makes these roofs so hot (thin "
              "or light roofing is likely; a site visit or very-high-resolution image would "
              "tell). Lesson: roof build-up matters, not only roof colour.",
              f"<b>D, spot-check point {fd['point']}.</b> The Sentinel-2 rule called it "
              f"{fd['predicted_class'].lower()}; the image shows dusty asphalt (Ibrahim Shawqi "
              "St, beside parked buses). The EnMAP pixel lies within "
              f"{min(fd['sam_deg'][k] for k in ('Dusty roof', 'Sand / bare ground', 'Asphalt / paved')):.1f}–"
              f"{max(fd['sam_deg'][k] for k in ('Dusty roof', 'Sand / bare ground', 'Asphalt / paved')):.1f}° "
              "of dusty roof, sand and asphalt: dust makes the three nearly the same shape, so "
              "spectral shape alone cannot separate them; brightness and short-wave-infrared "
              "absorption depths are needed as well.",
          ]),
          figure(REPO_ROOT / "docs" / "validity" / "failures.png", TEXT_W,
                 "<b>Figure 9.</b> Failure cases. Top: Sentinel-2 true colour, 600 m across, red "
                 "square = the 90 m block (A–C) or the 30 m EnMAP pixel (D). Bottom: its EnMAP "
                 "spectrum (red) against the checked library's class means. Titles: measured "
                 "Landsat temperature, the model's held-out prediction and the difference.")]

    # ---------------------------------------------------------------- 6.4 refinement
    mc = refi["monte_carlo"]["pct_removed"]
    ts = refi["threshold_sensitivity"]
    co = refi["coregistration"]
    s += [CondPageBreak(80 * mm), p("6.4  Refinement checks (course week 4)", H2),
          p("Checks from the course's advanced-analytics session, first run on 25 November 2026 with "
            "the app v1.3 model and rerun on 30 December 2026 with heat model v4 on the realigned map, street trees drawn "
            "from its bootstrap (<i>analysis/make_refinement.py</i>, <i>docs/refinement/</i>, "
            "notebook 07 §6). The app also shows the plan's "
            f"uncertainty as a range: −{-en['targetedPctWeak']:.0f} to "
            f"−{-en['targetedPctStrong']:.0f}% from the weak to the strong end of the evidence "
            "(Section 5.7)."),
          bullets([
              f"<b>How many blocks to treat.</b> Heat exposure counts only degrees above the "
              f"reference ({ts['reference_c']:.2f} °C), so it sits in the "
              f"{ts['blocks_hotter_than_reference']} blocks hotter than that. Treating the riskiest "
              f"15% already removes {-ts['plan_targeted_pct']:.0f}%; the plan's third cools more "
              "blocks but cannot remove more exposure as defined (Figure 10).",
              f"<b>Monte Carlo, {refi['monte_carlo']['draws']:,} draws.</b> Heat-model coefficients "
              "refitted on resampled 1 km tiles, albedos from resampled library pixels, and block "
              "temperature noise of a three-summer composite: the plan removes "
              f"{mc['all data sources']['targeted']['median']:.1f}% (90% range "
              f"{mc['all data sources']['targeted']['p5']:.1f}–{mc['all data sources']['targeted']['p95']:.1f}%). "
              "Also drawing the cool-roof sensitivity from its published range (−4 to −8 K per unit "
              f"albedo) widens it to {mc['all + cool-roof range']['targeted']['p5']:.1f}–"
              f"{mc['all + cool-roof range']['targeted']['p95']:.1f}% (Figure 11). Block material "
              "fractions and the population grid are held fixed. Published cool-roof sensitivities "
              "span about −3 to −19 K per unit albedo; at those ends the plan would remove "
              f"{-refi['cool_roof_literature_span']['-3 K per unit albedo']['targeted']:.0f}% and "
              f"{-refi['cool_roof_literature_span']['-19 K per unit albedo']['targeted']:.1f}% "
              "(shown, not used).",
              f"<b>Area of applicability (app v1.10).</b> A plan can push a block's inputs where the "
              "model has no data. A dissimilarity index on the heat model's own inputs (Meyer and "
              "Pebesma 2021; standardised, distance to the nearest training block over the mean "
              "distance between training blocks; threshold the largest cross-validated value that is "
              f"not an outlier, {en.get('aoaThreshold', float('nan')):.2f}) flags "
              f"{en.get('aoaOutsideToday', 0)} of {en.get('aoaBlocks', 0)} district blocks today and "
              f"{en.get('aoaPlanOutside', 0)} of the targeted plan's {en.get('aoaPlanTreated', 0)} "
              "treated blocks after it; the app says so in its notes. Because boosted trees do not "
              "extrapolate, a block beyond the data keeps the effect at the edge of the data (a unit "
              "test checks this). No street-tree or pocket-park effect may exceed −10 °C per unit "
              "area, and a city where fewer than 100 blocks could be converted uses Cairo's value "
              "(Dubai's trees were −14.6 °C from 23 blocks).",
              f"<b>Masks.</b> The scene metadata report 0% cloud, haze, cirrus and snow; the land/water "
              f"layer removes {refi['masks']['removed_as_water']} of "
              f"{refi['masks']['pixels_on_grid']:,} pixels as water.",
              "<b>Co-registration (corrected in app v1.14, 30 December 2026).</b> Phase correlation "
              "against the Sentinel-2 composite found the delivered EnMAP scene offset by about 34 m "
              "(median of 9 tiles). The first test, on heat model v2, credited most of the gain to "
              "smoothing, so app v1.13 and earlier kept the scene as delivered. Repeated on heat "
              "model v4 with a rule fixed before the run, on the same 14,713 blocks: moving the scene "
              "0.6 pixel south and 0.85 pixel east raises R² from 0.808 to 0.816 with 1 km tiles "
              "(+0.004 to +0.011, 95% range), and by about 0.008 with 2 and 3 km tiles; the same move "
              "the wrong way, with the same smoothing, lowers it to 0.794. Known past changes are predicted "
              "slightly better too, so the app now moves the scene before anything else is computed. "
              f"In the app's pipeline R² is {en['r2Enmap']:.3f} (0.808 before). The offset left is about "
              f"{co['tile_shift_m_median']:.0f} m. Against the 150 blind-checked points the materials map "
              "agrees strictly at 34.7% (30.7% before) and leniently at 50.0% (47.3%), which is within "
              "chance.",
              "<b>Street-tree effect, two independent checks (16 December 2026).</b> (1) A ridge model "
              "on each block's full EnMAP spectrum (203 bands) + roof cover + height (R² 0.65), with "
              "the plan's change written into the spectra as library mixes, gives −3.9 °C per unit "
              "area of asphalt planted, the same as heat model v2 with the absorption depths held "
              "fixed; for coatings it cannot judge, since it follows spectral shape rather than "
              "albedo and a 0.70 coating is twice as bright as any Cairo pixel. (2) Past change: "
              "built blocks with stable cover that greened between 2016–18 and 2023–25 cooled by "
              "−0.75 °C where heat model v2 predicts −0.86 (NDVI +0.05, 182 blocks; direction right "
              "for 96%), but per unit of vegetation the model is about 1.7 times too strong "
              "(−3.4 vs −2.0 °C, 6,273 blocks). App v1.8 therefore counted half the depth change.",
              "<b>Heat model v3 against past change (16 December 2026).</b> Each block's Landsat "
              "change from 2016–18 to 2023–25 minus the median change of unchanged blocks within "
              "2 km, against the model's out-of-fold prediction for the same surface change: blocks "
              "0.10 NDVI greener cooled −0.87 °C, v3 predicts −0.99 (v2 −2.41); newly built blocks "
              "−0.95, v3 −0.50 (v2 −2.22); per unit of vegetation −1.99 vs −2.29 (v2 −3.23). Because "
              "the area-wide change is removed, the test supports the treated blocks and their near "
              "neighbours, not the wider spread; so the app's central tree and park effects count the "
              f"adjacent ring (with v4, trees {m(en['treesDeltaC'])} °C, range {m(en['treesDeltaCWeak'])} to "
              f"{m(en['treesDeltaCStrong'])}); the weak and strong ends come from the treated block "
              "alone and the full spread.",
              "<b>Choosing heat model v4 (20 December 2026).</b> Eight ways of adding the spectrum "
              "were compared with v3 by a rule fixed before the run: R² at least 0.02 higher on "
              "hidden 1 km tiles with the 95% range above zero, and higher with 2 and 3 km tiles; "
              "past-change gaps no more than 0.05 °C worse; and tree and park effects inside v3's "
              "range. Twenty components with rings passed all three with the best score (rerun on the realigned "
              "map, 30 December 2026, with the same choice): "
              f"{sm4['scores']['1000']['gain']:+.3f} R² ({sm4['scores']['1000']['range95'][0]:+.3f} to "
              f"{sm4['scores']['1000']['range95'][1]:+.3f}, {smj['repeats']} random splits). Its average gap to "
              f"the measured change fell from {sm3['past_change']['green_gap_c']:.2f} to "
              f"{sm4['past_change']['green_gap_c']:.2f} °C on blocks whose greenery changed and from "
              f"{sm3['past_change']['built_gap_c']:.2f} to {sm4['past_change']['built_gap_c']:.2f} °C on newly "
              "built ones (<i>analysis/check_spectral_model.py</i>, <i>results/spectral_model.json</i>).",
              "<b>Pale vs dusty roofs on heat model v3 (16 December 2026).</b> Heat model v2's slopes "
              "made pale roofs 2.4 °C per unit area warmer than dusty ones, against physics (about "
              "0.6 °C cooler from albedo 0.35 vs 0.27; matched real block pairs +0.16 °C, −0.08 to "
              "+0.41). Measured on v3 like the tree effect (10% of each block with dusty roof ≥ 0.15, "
              "2,766 blocks, turned pale in the model, band depths moving with it; 30-draw tile "
              "bootstrap), the treated block changes by +0.19 °C (−0.02 to +0.41), the same as the "
              "matched pairs: no difference Landsat can measure. With the adjacent ring −0.24 (−1.01 "
              "to +0.13) and with all rings −0.80 (−2.46 to +0.14): pale cooler in about 90% of "
              "refits, the direction physics expects, though the ranges include 0. Cool roofs keep "
              "using published physics.",
          ]),
          figure(REPO_ROOT / "docs" / "refinement" / "plan_curve.png", TEXT_W * 0.8,
                 "<b>Figure 10.</b> Heat exposure removed against the share of blocks treated "
                 "(cool roofs + street trees + cool pavements, riskiest blocks first)."),
          figure(REPO_ROOT / "docs" / "refinement" / "monte_carlo.png", TEXT_W * 0.8,
                 "<b>Figure 11.</b> Monte Carlo spread of the targeted plan, by uncertainty source.")]

    # ---------------------------------------------------------------- 7 limitations
    s += [p("7  Limitations and other measures considered", H1),
          bullets([
              "<b>Surface, not air, temperature.</b> Satellites measure how hot surfaces get, at "
              f"about 10:30; Nasr City's surfaces then run about {air['district']['offset_mean_c']:.0f} °C "
              "above the air, and only one station can check air temperature (Section 6.1). Studies suggest city-wide cool roofs lower air temperature by roughly "
              f"0.1–0.33 °C per +0.1 roof albedo ({cite('Santamouris 2014', 'santamouris2014')}, "
              f"cited in {cite('Wang et al. 2020', 'wang2020')}); "
              "the effect on air is smaller and spreads beyond the treated blocks.",
              "<b>Block level only.</b> Landsat's thermal band is 100 m, so no per-building "
              "temperature is claimed.",
              "<b>The ~2045 view is a shift, not a local projection.</b> It adds the median change in "
              "summer daily maximum <i>air</i> temperature of seven global climate models to every "
              "block's surface; how surfaces warm, and how the city changes by then, are not modelled "
              "(Section 8.1).",
              "<b>Plan Review is a first version.</b> It ranks plans for New Cairo; it has not been "
              "tried on a real developer's masterplan (Section 8.2).",
              f"<b>Model fit</b> (spatial R² {f.r2_spatial_cv:.2f} for this report's "
              f"Sentinel-2 model, {s2v3['r2SpatialCv']:.2f} for heat model v3 on Sentinel-2, "
              f"{en['r2EnmapV3']:.2f} for EnMAP heat model v3 and {en['r2Enmap']:.2f} for v4). Effects are averages "
              "for blocks like the treated one, not guarantees for a single block.",
              "<b>Interim material classes.</b> Rules on Sentinel-2 confuse dark roofs with "
              f"shadow and dusty surfaces with sand; the spot check found {m2_short}, from "
              "20 points checked non-blind.",
              "<b>Growth comes from yearly model predictions</b> (Open Buildings Temporal), so "
              "small year-to-year changes are partly noise; only the 2016 → 2023 change is used. "
              f"{osm_missing:.0%} of newly built blocks have almost no building footprints yet, "
              "even with the machine-learned outlines, so the heat model's roof features "
              "under-represent the newest areas.",
              f"<b>Most footprints are machine-learned</b> ({fp_ml:.0%} of buildings, Google and "
              "Microsoft outlines): they fill OpenStreetMap's gaps but are detections, not surveys. "
              "With OpenStreetMap footprints alone (this report's first edition, October 2026) the "
              "model had 2,538 urban blocks, spatial R² 0.25 and a targeted-plan reduction of 74%; "
              "removing <i>footprint_fill</i> from the config reproduces those numbers. Since "
              "December 2026 a block's roof area also counts the 4 m cells Google Open Buildings "
              "2023 sees as built (presence 0.5 or more) where no footprint lies "
              "(<i>roof_presence_fill</i>): a blind check of 150 points against high-resolution "
              "imagery matched that roof cover at r 0.83, against 0.64 for footprints alone, and "
              "the heat model gained the dense housing the footprints missed (12,451 → "
              f"{en['modelBlocks']:,} training blocks). Heights still come from footprints only.",
              "<b>One EnMAP scene per city</b> (Cairo in April; only Dubai's is mid-summer). The "
              "hyperspectral result is a strong, repeated signal, not yet a production model. "
              "Per pixel, the material map separates sand and vegetation well but not pale roofs, "
              "dusty roofs and asphalt (blind check: 31% strict, 47% lenient agreement; Section 6).",
              "<b>Test cities use Cairo's settings unchanged</b> (material thresholds, cut-offs, "
              "measures) and have no local validation; they show that the method transfers, not "
              "that their numbers are final. A fitted model does not travel: each city needs its own "
              "fit (Section 6.2).",
              "<b>Heat risk is a screening indicator</b> (heat × residents). It leaves out "
              "vulnerability such as age, housing quality and access to cooling, and WorldPop "
              "counts are modelled, not census.",
              "<b>Costs are capital only.</b> Since v1.4 the app prices each plan from published "
              "unit costs (<i>docs/unit_costs_sources.md</i>; about US$6.5–21.0 million for the "
              "targeted Nasr City plan and US$2.6–8.5 million for the lean plan on its 82 hottest "
              "blocks). The app shows summer irrigation water separately, as a volume (about 640–890 m³ "
              "a day for the targeted plan), not as a cost. Maintenance and Egyptian supplier quotes "
              "are not included. Researched ranges are in <i>docs/intervention_research.md</i>.",
          ]),
          p("<b>Measures researched and left out of the app.</b> <i>Green roofs</i> cool roofs "
            "strongly but cost about EGP 5,500–11,000 per m² and need irrigation and structural "
            "capacity that most Nasr City roofs lack. <i>Shade sails</i> cool the ground beneath "
            "them sharply, but a satellite sees the sail's hot upper surface, so the effect "
            "cannot be measured or validated with this method. <i>Water features</i> (fountains, "
            "small lakes) were not modelled: their cooling is local, they use scarce water, and "
            "open water was absent from the training blocks.")]

    # ---------------------------------------------------------------- 8 tool
    s += [PageBreak(), p("8  The decision-support tool", H1),
          p("CoolCairo is a Windows desktop app (Unity 6). It loads the exported district "
            "(<i>export/district.json</i>: blocks, buildings, model coefficients, provenance) and "
            "evaluates the same linear model in real time. Screenshots below are captured by the "
            "app itself (<i>CoolCairo.exe -screenshots</i>) from the release build."),
          screenshot_grid([
              ("01_loading.png", "<b>a</b> Satellite archive sync: the app queries Planetary "
                                 "Computer and DLR for the scenes used and shows a live preview "
                                 "from each satellite."),
              ("02_globe.png", "<b>b</b> MENA globe (NASA Blue Marble, 2.4 km). Five live "
                               "cities: Cairo (Nasr City) and the four test cities."),
              ("02b_approach.png", "<b>c</b> Approach, ~760 km up: a 500 m Blue Marble image of "
                                   "Egypt and the Middle East keeps the descent sharp."),
              ("03_flyin.png", f"<b>d</b> End of the fly-in: 10 m Sentinel-2 image of Cairo "
                               f"({fly['date']}), Nasr City in the centre."),
              ("05_materials_today.png", "<b>e</b> Materials view: vegetation, dark, pale and "
                                         "sand per block, 3D buildings with estimated heights."),
              ("04_heat_today.png", "<b>f</b> Surface heat view: summer LST per block."),
              ("06_risk_today.png", "<b>g</b> Heat risk view: residents × °C above the "
                                    "reference."),
              ("06b_growth.png", "<b>h</b> Growth view: building cover 2016 → 2023 per block "
                                 "(Google Open Buildings Temporal)."),
              ("07_risk_after_plan.png", "<b>i</b> After a plan (cool roofs and pocket parks on "
                                         "the riskiest third of blocks): live before → after "
                                         "card; coloured rings mark the treated blocks."),
              ("08_heat_after_plan.png", "<b>j</b> Surface heat after the same plan; the ring "
                                         "key is in the legend."),
          ])]

    d12 = r.district
    sp, sh, lc, cn = (d12.get(k) or {} for k in ("scenePlayback", "shadeByHour", "landCover", "canopy"))
    gh, uh, ag, cl = (d12.get(k) or {} for k in ("ghslContext", "uhiCard", "sensorAgreement", "climate2050"))
    if sp and cl and ag:
        blk, mdl = d12["blocks"], d12["model"]
        ref12 = mdl["heatReferenceC"]

        def exposure(shift: float) -> float:
            return sum(pp * max(0.0, t + shift - ref12) for v, t, pp in
                       zip(blk["valid"], blk["lstC"], blk["population"]) if v)
        e_now, e_45 = exposure(0.0), exposure(cl["deltaC"])
        med = sp["districtMedianC"]
        hrs = sh["hours"]
        n_blk = len(blk["valid"])
        shade = [sum(sh["share"][k * n_blk:(k + 1) * n_blk]) / n_blk for k in range(len(hrs))]
        corr = dict(zip(ag["correlationNames"], ag["correlations"]))
        veg = [v for k, v in corr.items() if k.endswith("_veg")]
        s += [CondPageBreak(60 * mm), p("8.1  Added in app v1.12 (December 2026)", H2),
              p("Six additions, all for Nasr City, each built by a script in <i>analysis/</i> and "
                "checked by the app's self-test. None changes the heat model or a plan result."),
              bullets([
                  f"<b>Each scene</b> (Surface heat → DAYS): the {sp['scenes']} clear summer Landsat "
                  f"scenes of {sp['dates'][0][:4]}–{sp['dates'][-1][:4]} one by one, on one colour scale "
                  f"(district median {min(med):.1f} to {max(med):.1f} °C); cloudy blocks are grey. "
                  "It shows how much a single morning differs from the typical summer the plans use.",
                  "<b>Summers ~2045</b> (Surface heat and "
                  f"Heat risk → SUMMERS): +{cl['deltaC']:.1f} °C, the median change in summer daily maximum "
                  f"temperature at the district, {cl['futureYears'][0]}–{cl['futureYears'][1]} against "
                  f"{cl['baseYears'][0]}–{cl['baseYears'][1]}, in {len(cl['models'])} CMIP6 high-resolution "
                  f"models ({cite('Haarsma et al. 2016', 'haarsma2016')}, through the "
                  f"{cite('Open-Meteo climate API', 'openmeteo')}; range +{cl['deltaMinC']:.2f} to "
                  f"+{cl['deltaMaxC']:.2f} °C). Days as hot as today's hottest 10% rise from "
                  f"{cl['hotDaysBase']:.0f} to {cl['hotDaysFuture']:.0f} per summer. Heat exposure keeps "
                  f"today's reference ({ref12:.1f} °C), so it rises from {e_now:,.0f} to "
                  f"<b>{e_45:,.0f}</b> person·°C before any plan: nearly every block passes today's "
                  "typical block. Every plan is then scored against the warmer summers.",
                  f"<b>Land cover and tree canopy</b> (Materials → LAYER): ESA WorldCover 10 m "
                  f"({cite('Zanaga et al. 2022', 'worldcover')}) finds {lc['builtShare']:.0%} of the district "
                  f"built-up and {lc['treeShare']:.0%} trees; the Meta / WRI 1 m canopy-height map "
                  f"({cite('Tolan et al. 2024', 'tolan2024')}) finds {cn['districtCover']:.1%} under trees "
                  f"of {cn['minHeightM']:.0f} m or more (mean height {cn['meanHeightM']:.1f} m). The note adds "
                  f"GHSL context: built-up area in east Cairo grew from {gh['eastCairoBuiltKm2'][0]:.0f} to "
                  f"{gh['eastCairoBuiltKm2'][-1]:.0f} km² between {gh['epochs'][0]} and {gh['epochs'][-1]}, "
                  f"and the district is an \"{gh['smodName']}\". A surface heat-island line by the "
                  f"method of the Yale Global Surface UHI Explorer "
                  f"({cite('Chakraborty &amp; Lee 2019', 'chakraborty2019')}) on our own Landsat gives "
                  f"<b>{uh['suhiC']:+.1f} °C</b> by day: the desert around east Cairo is hotter than the "
                  "city, as in many arid cities, so the useful contrast is between blocks, not city "
                  "against countryside.",
                  f"<b>Shade by hour</b> (Materials → LAYER → Shade): each block's share in building "
                  f"shadow from {hrs[0]:02d}:00 to {hrs[-1]:02d}:00 on {sh['date'][8:10].lstrip('0')} July, "
                  f"from the 4 m building heights: {shade[0]:.0%} at {hrs[0]:02d}:00, "
                  f"{min(shade):.1%} at midday. Trees and awnings are not in the height data.",
                  f"<b>Do three satellites agree?</b> (Data confidence → CHECK): vegetation and sand "
                  f"shares per block from Sentinel-2, EnMAP and Landsat ({ag['landsatScenes']} summer "
                  f"scenes). {ag['agreeShare']:.0%} of blocks agree within 0.10, "
                  f"{ag['partlyShare']:.0%} partly, {ag['disagreeShare']:.0%} disagree. Vegetation agrees "
                  f"well (r {min(veg):.2f}–{max(veg):.2f}); sand does not (EnMAP against Sentinel-2 r "
                  f"{corr['s2_enmap_sand']:.2f}), as the blind check found (Section 6).",
                  "<b>Exports and a spot check.</b> The Tools panel writes the block grid as a "
                  "GeoTIFF (five bands: today's and the plan's temperature and heat exposure, "
                  "residents; in the district's UTM grid) and a 12 s flythrough video. MENU → "
                  "<i>Spot-check 20 random blocks</i> shows random blocks from straight above on the "
                  "Sentinel-2 image with buildings hidden; the user picks what covers most of each, "
                  "and the agreement is saved and shown next to the TESTED badge.",
              ]),
              screenshot_grid([
                  ("11_scene_hottest.jpg", "<b>k</b> Each scene: the hottest of the 32 summer "
                                           "mornings, on the shared colour scale."),
                  ("12_risk_2045.jpg", "<b>l</b> Heat risk in summers ~2045, today's reference kept."),
                  ("13_landcover.jpg", "<b>m</b> Land cover (ESA WorldCover) with the GHSL and "
                                       "heat-island note."),
                  ("14_canopy.jpg", "<b>n</b> Tree canopy ≥ 3 m (Meta / WRI)."),
                  ("15_shade.jpg", "<b>o</b> Building shade by hour; the scene's sun turns to match."),
                  ("16_sensor_agreement.jpg", "<b>p</b> Three-satellite agreement per block."),
                  ("17_spot_check.jpg", "<b>q</b> Spot-check mode: one random block from above."),
              ])]

    pr_path = REPO_ROOT / "results" / "plan_review_test_newcairo.json"
    mp_path = REPO_ROOT / "results" / "masterplan_test_newcairo.json"
    dn_path = REPO_ROOT / "results" / "plan_review_test_newcairo_built0.2.json"
    if pr_path.exists() and mp_path.exists() and dn_path.exists():
        mp = json.loads(mp_path.read_text(encoding="utf-8"))
        dense = json.loads(dn_path.read_text(encoding="utf-8"))
        ma, dp = mp["all"], dense["by_development"]["plan only"]

        def mp_row(label: str, key: str) -> list[str]:
            v = ma[key]
            return [label, f"{v['pairs_ranked_right']:.0%}", f"±{v['mae_c']:.2f} °C", m(v["r2"])]

        s += [CondPageBreak(60 * mm), p("8.2  Plan Review: scoring a compound before it is built", H2),
              p("<b>First version, in the app since v1.13</b> (December 2026; still being improved). A developer's "
                "plan for empty land in New Cairo is drawn from six block types, or opened as a "
                "masterplan drawing (DXF or GeoJSON), and heat model v3, fitted on the Sentinel-2 "
                "inputs a drawing can state, predicts its summer surface heat. The <b>score</b> (0–100) is the share of 142 "
                "finished New Cairo neighbourhoods that would be hotter if they stood on the same site. "
                "The app also marks the hottest third of the plan's blocks and offers four changes, each "
                "with its cost, water and new score."),
              bullets([
                  "<b>Reading a drawing.</b> Layers are recognised by name (English or Arabic) and can be "
                  "changed with a click. Heights come from the drawing, a layer name such as G+4, or a "
                  "chosen number of floors. A DWG has to be saved as DXF first.",
                  "<b>From a drawing to the model's inputs.</b> A satellite does not see a road or a "
                  "lawn as pure asphalt or pure green. How much vegetation, dark ground and sand the "
                  "satellite sees on each drawn surface was measured on "
                  f"{mp['conversion_blocks']:,} finished blocks away from the test sites. Ground left "
                  "undrawn counts as ordinary finished yards unless the user says otherwise.",
              ]),
              p(f"<b>Test on real developments.</b> {ma['developments']} New Cairo developments that were "
                "desert in 2016 and built by 2023 were hidden from the model together with everything "
                "within 500 m. Their predicted heat was then compared with Landsat, and the question was "
                "the one the score answers: of two developments at least 1 °C apart "
                f"({ma['pairs_1c_apart']} pairs), which is hotter?"),
              KeepTogether([table([
                  ["What the model was given", "Hotter one picked", "Mean error", "R²"],
                  mp_row("Surfaces measured by satellite", "measured surfaces"),
                  mp_row("Map of the development, greenery known", "map with its greenery"),
                  mp_row("Map of the development, greenery mostly missing", "map"),
                  mp_row("Location only (the same plan everywhere)", "same plan"),
              ], [0.5, 0.18, 0.18, 0.14]),
                  p("<b>Table 13.</b> Plan Review on hidden developments. Maps stand in for masterplans: "
                    "buildings and heights from Google Open Buildings, roads and gardens from "
                    "OpenStreetMap, which draws few gardens.", CAPTION)]),
              p("So a drawing needs its landscape layers: without them it does no better than knowing "
                "the location alone, and the app warns the user. On the "
                f"{dense['developments']} denser developments the measured surfaces pick the hotter one in "
                f"{dp['pairs_ranked_right']:.0%} of pairs, with a mean error of ±{dp['mae_c']:.2f} °C. Three limits: a "
                "map of what was built is not a masterplan, and no developer's drawing has been tested "
                "yet; the score ranks plans by summer-morning surface heat and is not a temperature "
                "forecast; and whether following the suggestions cools a real compound by the predicted "
                "amount has not been measured (<i>analysis/check_plan_review.py</i>, "
                "<i>analysis/check_masterplan.py</i>)."),
              screenshot_grid([
                  ("18_masterplan.jpg", "<b>r</b> The example drawing (a made-up compound) opened on empty "
                                        "land, with its layers, score and four priced changes."),
                  ("19_masterplan_hotspots.jpg", "<b>s</b> Hot spots of the same plan: the hottest third "
                                                 "outlined, mostly unplanted edges and apartment blocks."),
              ])]

    # ---------------------------------------------------------------- 9 reproducibility
    s += [p("9  Reproducibility", H1),
          p("Everything in this report is rebuilt from code. Python 3.12 dependencies are locked "
            "with uv; satellite data stream from public archives without an account."),
          table([
              ["Step", "Command (in <i>analysis/</i>)"],
              ["Install locked dependencies", "uv sync"],
              ["Unit tests", "uv run pytest"],
              ["Data, model, export for the app", "uv run python run_pipeline.py"],
              ["Notebooks 01–06", "uv run jupyter lab"],
              ["Test city (data, model, export)", "COOLCAIRO_CONFIG=config/aoi_&lt;city&gt;.yaml "
               "COOLCAIRO_DATA_DIR=data/&lt;city&gt; COOLCAIRO_EXPORT_DIR=../export/&lt;city&gt; "
               "uv run python run_pipeline.py, then report/city_figures.py"],
              ["This report", "uv run python report/build_report.py"],
              ["App", "Unity 6000.0.83f1: CoolCairo → Setup project and scene, then Build Windows "
                      "desktop app"],
          ], [0.38, 0.62]),
          Spacer(1, 6),
          p("EnMAP is optional: with a free DLR EOC Geoservice account, download the scene listed in "
            "<i>analysis/config/enmap_scenes.txt</i> into <i>analysis/data/enmap/</i> (test cities: "
            "<i>enmap_scenes_&lt;city&gt;.txt</i> into <i>data/&lt;city&gt;/enmap/</i>). Without it "
            "the pipeline runs and skips the hyperspectral results. Raw EnMAP data are not in the "
            "repository (licence).")]

    # ---------------------------------------------------------------- references
    # Each reference ends with its link (the text shown is the address itself, so a printed copy works too).
    def ref(text: str, key: str, shown: str | None = None) -> str:
        return f"{text} {cite(shown or LINKS[key], key)}"

    refs = [
        ref("Wang, L., Huang, M. &amp; Li, D. (2020). Where are white roofs more effective in cooling "
            "the surface? <i>Geophysical Research Letters</i> 47(15), e2020GL087853.", "wang2020"),
        ref("The impact of increasing urban surface albedo on outdoor air and surface temperatures "
            "during summer in newly developed areas (2025). <i>Scientific Reports</i>.", "cairo2025"),
        ref("American Concrete Pavement Association (2002). Albedo: a measure of pavement surface "
            "reflectance. <i>R&amp;T Update</i> 3.05 (TRID record).", "acpa2002"),
        ref("Evaluation and thermal performance of cool pavement under desert weather conditions "
            "(2023). <i>Case Studies in Construction Materials</i>.", "uae2023"),
        ref("Hendel, M. (2024). Cool pavements. arXiv:2409.12242.", "hendel2024"),
        ref("Green, A. A., Berman, M., Switzer, P. &amp; Craig, M. D. (1988). A transformation for "
            "ordering multispectral data in terms of image quality with implications for noise "
            "removal. <i>IEEE Transactions on Geoscience and Remote Sensing</i> 26(1), 65–74.",
            "green1988"),
        ref("Kraut, S. &amp; Scharf, L. L. (1999). The CFAR adaptive subspace detector is a "
            "scale-invariant GLRT. <i>IEEE Transactions on Signal Processing</i> 47(9), 2538–2541.",
            "kraut1999"),
        ref("Weng, Q., Lu, D. &amp; Schubring, J. (2004). Estimation of land surface "
            "temperature–vegetation abundance relationship for urban heat island studies. "
            "<i>Remote Sensing of Environment</i> 89(4), 467–483.", "weng2004"),
        ref("Hoerl, A. E. &amp; Kennard, R. W. (1970). Ridge regression: biased estimation for "
            "nonorthogonal problems. <i>Technometrics</i> 12(1), 55–67.", "hoerl1970"),
        ref("Kruse, F. A. et al. (1993). The spectral image processing system (SIPS): interactive "
            "visualization and analysis of imaging spectrometer data. <i>Remote Sensing of "
            "Environment</i> 44(2–3), 145–163.", "kruse1993"),
        ref("Heinz, D. C. &amp; Chang, C.-I. (2001). Fully constrained least squares linear spectral "
            "mixture analysis method for material quantification in hyperspectral imagery. <i>IEEE "
            "Transactions on Geoscience and Remote Sensing</i> 39(3), 529–545.", "heinz2001"),
        ref("Roberts, D. R. et al. (2017). Cross-validation strategies for data with temporal, "
            "spatial, hierarchical, or phylogenetic structure. <i>Ecography</i> 40(8), 913–929.",
            "roberts2017"),
        ref("Stehman, S. V. &amp; Foody, G. M. (2019). Key issues in rigorous accuracy assessment "
            "of land cover products. <i>Remote Sensing of Environment</i> 231, 111199.",
            "stehman2019"),
        ref("Bland, J. M. &amp; Altman, D. G. (1986). Statistical methods for assessing agreement "
            "between two methods of clinical measurement. <i>The Lancet</i> 327(8476), 307–310.",
            "bland1986"),
        ref("Santamouris, M. (2014). Cooling the cities: a review of reflective and green roof "
            "mitigation technologies to fight heat island and improve comfort in urban environments. "
            "<i>Solar Energy</i> 103, 682–703.", "santamouris2014"),
        ref("The Hong Kong Polytechnic University (2024). PolyU researchers unveil novel carbon "
            "dots-driven green radiative cooling coating. News release, 24 September 2024.",
            "polyu2024", "polyu.edu.hk (news release)"),
        ref("South China Morning Post (2026). Chinese paint cuts wall temperature 25 degrees Celsius "
            "in summer test: report. September 2026.", "scmp2026", "scmp.com/news/china/science/article/3367812"),
        ref("U.S. Geological Survey. Landsat 8–9 Collection 2 Level-2 Science Product Guide.", "landsat",
            "usgs.gov (product guide)"),
        ref("Google Research. Open Buildings 2.5D Temporal Dataset.", "openbuildings"),
        ref("Overture Maps Foundation. Buildings theme, release 2026-11-18.0.", "overture"),
        ref("Pesaresi, M. &amp; Politis, P. (2023). GHS-BUILT-H R2023A: built-up height, 2018. European Commission, Joint Research Centre.", "ghsl"),
        ref("WorldPop. Global2 R2025A population counts, Egypt 2024, 100 m constrained.", "worldpop"),
        ref("Microsoft Planetary Computer STAC API (Landsat C2 L2, Sentinel-2 L2A).", "planetary"),
        ref("DLR Earth Observation Center. EnMAP HSI L2A, EOC Geoservice.", "enmap"),
        ref("NOAA National Centers for Environmental Information. Integrated Surface Database "
            "(Global Hourly), station 623660 Cairo International Airport.", "isd"),
        ref("Muñoz-Sabater, J. et al. (2021). ERA5-Land: a state-of-the-art global reanalysis dataset for "
            "land applications. Earth System Science Data 13, 4349–4383. Hourly data read through the "
            "Open-Meteo historical weather API.", "era5land"),
        ref("Zanaga, D. et al. (2022). ESA WorldCover 10 m 2021 v200. Zenodo.", "worldcover"),
        ref("Tolan, J. et al. (2024). Very high resolution canopy height maps from RGB imagery using "
            "self-supervised vision transformer and convolutional decoder trained on aerial lidar. "
            "<i>Remote Sensing of Environment</i> 300, 113888.", "tolan2024"),
        ref("Chakraborty, T. &amp; Lee, X. (2019). A simplified urban-extent algorithm to characterize "
            "surface urban heat islands on a global scale and examine vegetation control on their "
            "spatiotemporal variability. <i>International Journal of Applied Earth Observation and "
            "Geoinformation</i> 74, 269–280.", "chakraborty2019"),
        ref("Haarsma, R. J. et al. (2016). High Resolution Model Intercomparison Project (HighResMIP "
            "v1.0) for CMIP6. <i>Geoscientific Model Development</i> 9, 4185–4208.", "haarsma2016"),
        ref("Open-Meteo. Climate change API (CMIP6 HighResMIP, daily, downscaled to 10 km).",
            "openmeteo"),
        ref("Hengl, T., Heuvelink, G. B. M. &amp; Rossiter, D. G. (2007). About regression-kriging: "
            "from equations to case studies. <i>Computers &amp; Geosciences</i> 33(10), 1301–1315.",
            "hengl2007"),
        ref("Further intervention and cost sources, each with its link:", "interventions",
            "docs/intervention_research.md"),
        ref("CoolCairo Team 46 (2026). The heat model and the hidden-area test, by hand "
            "(workbook).", "workbook", "docs/CoolCairo_Heat_Model_Workbook.pdf"),
    ]
    s += [p("References", H1),
          ListFlowable([ListItem(p(x, SMALL), leftIndent=16) for x in refs], bulletType="1",
                       leftIndent=16, bulletFontName="Arial", bulletFontSize=8),
          Spacer(1, 8),
          p("<b>Data attribution.</b> Contains modified Copernicus Sentinel data "
            f"[{years[0]}–{years[-1]}]. Landsat courtesy of the U.S. Geological Survey. "
            f"{ENMAP_CREDIT_ALL}. Building footprints © OpenStreetMap contributors (ODbL) and Overture Maps "
            "(ODbL). Google Open Buildings (CC BY 4.0 / ODbL). GHSL © European Union (CC BY 4.0). WorldPop (CC BY 4.0). ESA WorldCover (CC BY 4.0). Meta / WRI canopy height (CC BY 4.0). CMIP6 HighResMIP via Open-Meteo (CC BY 4.0). NASA Blue Marble.", SMALL)]
    return s


def build(out: Path = OUT_PDF) -> Path:
    print("Computing results (cached stages make this quick after the first run)...")
    r = compute()
    print("Drawing figures...")
    figs = all_figures(r, FIG_DIR)
    out.parent.mkdir(parents=True, exist_ok=True)
    doc = BaseDocTemplate(str(out), pagesize=A4, leftMargin=MARGIN, rightMargin=MARGIN,
                          topMargin=MARGIN, bottomMargin=22 * mm,
                          title="CoolCairo methodology report", author="Team 46",
                          subject="Block-level urban heat decision support for Nasr City, Cairo")
    frame = Frame(MARGIN, 22 * mm, TEXT_W, PAGE_H - MARGIN - 22 * mm, id="body",
                  leftPadding=0, rightPadding=0, topPadding=0, bottomPadding=0)
    doc.addPageTemplates([PageTemplate(id="page", frames=[frame], onPage=on_page)])
    doc.build(story(r, figs))
    print(f"Wrote {out}")
    return out


if __name__ == "__main__":
    build()
