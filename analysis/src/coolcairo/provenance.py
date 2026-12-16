"""Provenance for published outputs: JSON sidecars and the heat model's named input table.

A sidecar says what an output was made from (scene, library, parameters, code version, licence),
so a map can be traced and re-made (course rows 19 / 22). The input table lists every heat-model
input with its source and whether a plan can change it: a small, named stack rather than all
bands (course row 27).
"""

from __future__ import annotations

import hashlib
import re
from datetime import date
from pathlib import Path

import pandas as pd

MIN_VALID_SHARE = 0.90  # QA gate: stop when fewer of the scene's land pixels get fractions.

# Own inputs of heat model v3: (group, source, unit, changed by a plan in the app, why it is in).
FEATURE_NOTES: dict[str, tuple[str, str, str, str, str]] = {
    "enmap: Pale roof": ("material", "EnMAP FCLS, confirmed library", "share of block", "yes (cool roofs)",
                         "surface material: roof type"),
    "enmap: Dusty roof": ("material", "EnMAP FCLS, confirmed library", "share of block", "yes (cool roofs)",
                          "surface material: roof type"),
    "enmap: Asphalt / paved": ("material", "EnMAP FCLS, confirmed library", "share of block",
                               "yes (trees, pavements, parks)", "dark impervious surface"),
    "enmap: Vegetation": ("material", "EnMAP FCLS, confirmed library", "share of block",
                          "yes (trees, parks)", "evaporative cooling; may only cool (monotone)"),
    "enmap: Shade": ("material", "EnMAP FCLS, flat shade spectrum", "share of block", "yes (trees)",
                     "shaded surface; may only cool (monotone)"),
    "roof_frac": ("building", "OSM footprints", "share of block", "no", "built cover"),
    "mean_height_m": ("building", "Open Buildings 2.5D / GHSL", "m", "no", "urban form, shading"),
    "depth_1730": ("spectral", "EnMAP band depth 1730 nm", "depth", "yes (with the material)",
                   "hydrocarbon (bitumen, plastics) absorption"),
    "depth_2310": ("spectral", "EnMAP band depth 2310 nm", "depth", "yes (with the material)",
                   "hydrocarbon absorption"),
    "depth_2340": ("spectral", "EnMAP band depth 2340 nm", "depth", "yes (with the material)",
                   "carbonate (concrete, limestone) absorption"),
    "shadow_share": ("building", "Open Buildings 2.5D heights + Landsat sun angle", "share of block",
                     "no", "cast shadow at the ~10:30 overpass"),
    "elevation_m": ("context", "Copernicus DEM GLO-30", "m", "no", "terrain"),
    "rel_elev_m": ("context", "Copernicus DEM GLO-30", "m", "no", "height above the 2 km surroundings"),
    "dist_desert_m": ("context", "EnMAP sand + OSM", "m", "no", "warm air and dust from open desert"),
}


def feature_table(cols: list[str], decreasing: tuple[str, ...]) -> pd.DataFrame:
    """One row per model input (own inputs, their neighbour rings, context), with its notes."""
    rows = []
    for c in cols:
        ring, own = (c.split(" ", 1) if re.match(r"r\d+-\d+ ", c) else ("", c))
        if own not in FEATURE_NOTES:
            raise KeyError(f"No notes for heat-model input {own!r}: add it to FEATURE_NOTES.")
        group, source, unit, plan, why = FEATURE_NOTES[own]
        where = f"neighbours {ring[1:]} m" if ring else "own block"
        rows.append({"input": c, "own_input": own, "where": where, "group": group,
                     "source": source, "unit": unit, "changed_by_plan": plan,
                     "constraint": "can only cool" if own in decreasing else "",
                     "why": why})
    return pd.DataFrame(rows)


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def qa_gate(valid: int, land: int, minimum: float = MIN_VALID_SHARE) -> float:
    """Share of land pixels with an output; raises when it is below `minimum`."""
    share = valid / land if land else 0.0
    if share < minimum:
        raise ValueError(f"QA gate: only {share:.1%} of land pixels have an output "
                         f"(minimum {minimum:.0%}); not writing it.")
    return share


def sidecar(product: str, inputs: dict, method: dict, encoding: dict, grid: dict, quality: dict,
            versions: dict, attribution: str, created: date | None = None) -> dict:
    """The provenance record written next to an output as <name>.json."""
    return {"product": product, "created": (created or date.today()).isoformat(),
            "inputs": inputs, "method": method, "encoding": encoding, "grid": grid,
            "quality": quality, "versions": versions, "attribution": attribution}
