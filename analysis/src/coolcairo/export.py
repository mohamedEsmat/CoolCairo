"""Write the analysis -> Unity handoff file (export/district.json).

Unity reads this with JsonUtility, so the layout is flat arrays and named fields only
(no dictionaries, no nested arrays, no NaN).

Coordinates: Unity world origin (0, 0, 0) = south-west corner of the display grid.
Unity +X = east (metres), +Z = north (metres). Block arrays are row-major, row 0 = SOUTH.
"""

from __future__ import annotations

import json
from pathlib import Path

import geopandas as gpd
import numpy as np
import pandas as pd
from shapely.geometry import Polygon
from shapely.geometry.polygon import orient

from coolcairo.interventions import CoolRoofDeltas
from coolcairo.model import FitResult

SCHEMA_VERSION = 1
MISSING = -999.0


def _block_arrays(blocks: pd.DataFrame, rows: int, cols: int) -> dict[str, list]:
    # Analysis rows run north -> south; flip so row 0 is south, matching Unity +Z.
    south_first = blocks.assign(row=rows - 1 - blocks.row).sort_values(["row", "col"])
    if len(south_first) != rows * cols:
        raise ValueError("Block table does not cover the full grid.")
    valid = south_first.lst_c.notna().to_numpy()

    def column(name: str) -> list[float]:
        return [round(float(v), 4) for v in south_first[name].fillna(MISSING)]

    growth = {}
    if "growth_class" in south_first:
        # Building cover first/last year (Open Buildings Temporal) and the Growth-view class.
        growth = {
            "builtFirst": column("built_first"),
            "builtLast": column("built_last"),
            "growthClass": south_first.growth_class.fillna(-1).astype(int).tolist(),
        }
    # EnMAP material fractions (enmap_materials.py), when the city has a confirmed library.
    from coolcairo.enmap_materials import COLUMNS

    materials = {key: column(col) for col, key in COLUMNS.values() if col in south_first}
    quality = {}
    if "confidence" in south_first:
        # Data confidence per block (quality.py): 0 low, 1 medium, 2 high; the check that set
        # it (0 footprints, 1 heights, 2 residents, -1 none); and the numbers behind it.
        quality = {
            "confidence": south_first.confidence.astype(int).tolist(),
            "confidenceReason": south_first.confidence_reason.astype(int).tolist(),
            "footprintCompleteness": column("footprint_completeness"),
            "heightMeasuredShare": column("height_measured_share"),
            "heightGhslShare": column("height_ghsl_share"),
            "footprintFilledShare": column("footprint_filled_share"),
        }
    return {
        **growth,
        **materials,
        **quality,
        "valid": valid.astype(int).tolist(),
        "lstC": column("lst_c"),
        "vegFrac": column("veg_frac"),
        "darkRoofFrac": column("dark_roof_frac"),
        "paleRoofFrac": column("pale_roof_frac"),
        "darkGroundFrac": column("dark_ground_frac"),
        "soilFrac": column("soil_frac"),
        "roofFrac": column("roof_frac"),
        "meanHeightM": column("mean_height_m"),
        "population": column("population"),
    }


def _building_arrays(
    buildings: gpd.GeoDataFrame, origin: tuple[float, float], block_size: float,
    rows: int, cols: int,
) -> dict[str, list]:
    ox, oy = origin
    xz: list[float] = []
    starts, counts, heights, block_index = [], [], [], []
    for geom, height in zip(buildings.geometry, buildings.height_m, strict=True):
        if not isinstance(geom, Polygon):
            continue
        ring = orient(geom.simplify(0.5), sign=1.0).exterior.coords[:-1]  # CCW, open ring.
        if len(ring) < 3:
            continue
        c = geom.centroid
        col = int((c.x - ox) // block_size)
        row = int((c.y - oy) // block_size)
        if not (0 <= col < cols and 0 <= row < rows):
            continue
        starts.append(len(xz) // 2)
        counts.append(len(ring))
        heights.append(round(float(height), 2))
        block_index.append(row * cols + col)
        for x, y in ring:
            xz.extend((round(x - ox, 2), round(y - oy, 2)))
    return {
        "count": len(counts),
        "vertexStart": starts,
        "vertexCount": counts,
        "heightM": heights,
        "blockIndex": block_index,
        "xz": xz,
    }


def _height_shares(buildings: gpd.GeoDataFrame) -> dict[str, float]:
    """Share of buildings per height source: OSM height tag, OSM storeys, Open Buildings, GHSL, default."""
    if "height_source" not in buildings or len(buildings) == 0:
        return {}
    shares = buildings.height_source.value_counts(normalize=True)
    keys = {"osm_height": "osmHeight", "osm_levels": "osmLevels",
            "open_buildings": "openBuildings", "ghsl": "ghsl", "default": "default"}
    return {out: round(float(shares.get(src, 0.0)), 4) for src, out in keys.items()}


def write_district(
    path: Path,
    *,
    name: str,
    crs: str,
    origin: tuple[float, float],
    block_size: float,
    rows: int,
    cols: int,
    blocks: pd.DataFrame,
    buildings: gpd.GeoDataFrame,
    fit: FitResult,
    cool_roof: CoolRoofDeltas,
    cool_pavement_delta_c: float = 0.0,
    caps: dict | None = None,
    cool_roof_method: str,
    heat_reference_c: float = 0.0,
    provenance: dict[str, str],
    sources: list[dict] | None = None,
    preview_bbox_wgs84: list[float] | None = None,
    hyperspectral: dict | None = None,
    enmap_materials: dict | None = None,
    fly_in: dict | None = None,
    growth: dict | None = None,
    city: str = "",
    population_source: str = "worldpop",
    data_quality: dict | None = None,
    model_v3: dict | None = None,
) -> dict:
    c = fit.coefficients
    payload = {
        "schemaVersion": SCHEMA_VERSION,
        "name": name,
        "crs": crs,
        "originX": origin[0],
        "originY": origin[1],
        "blockSize": block_size,
        "rows": rows,
        "cols": cols,
        "blocks": _block_arrays(blocks, rows, cols),
        "buildings": _building_arrays(buildings, origin, block_size, rows, cols),
        "model": {
            "intercept": fit.intercept,
            "vegFrac": c["veg_frac"],
            "darkRoofFrac": c["dark_roof_frac"],
            "darkGroundFrac": c["dark_ground_frac"],
            "soilFrac": c["soil_frac"],
            "roofFrac": c["roof_frac"],
            "meanHeightM": c["mean_height_m"],
            "r2SpatialCv": fit.r2_spatial_cv,
            "maeSpatialCv": fit.mae_spatial_cv,
            "nBlocks": fit.n_blocks,
            # Surface temperature change per unit block area coated, by starting roof type.
            "coolRoofDarkDeltaC": cool_roof.dark,
            "coolRoofPaleDeltaC": cool_roof.pale,
            "coolRoofMethod": cool_roof_method,
            # Per unit block area converted; caps are shares of the block's dark ground / sand.
            "coolPavementDeltaC": cool_pavement_delta_c,
            "pocketParkDeltaC": c["veg_frac"] - c["soil_frac"],
            "treeMaxShare": (caps or {}).get("tree_max_share_of_dark_ground", 0.25),
            "parkMaxShare": (caps or {}).get("park_max_share_of_sand", 0.5),
            # Heat exposure = residents x max(0, LST - heatReferenceC), person-degrees.
            "heatReferenceC": heat_reference_c,
            # Heat model v3 on Sentinel-2 (heat_model_s2, app v1.11): replaces the scores and the
            # tree / park effects above, which stay as linear* for comparison.
            **({"linearR2SpatialCv": fit.r2_spatial_cv, "linearMaeSpatialCv": fit.mae_spatial_cv,
                **model_v3} if model_v3 else {"heatModel": "linear-sentinel2"}),
        },
        "provenance": provenance,
        # Satellite scenes used, re-verified against the archive by the app at startup.
        "sources": sources or [],
        "previewBbox": preview_bbox_wgs84 or [],
        # EnMAP result shown in the app; "available": 0 when EnMAP was not processed.
        "hyperspectral": hyperspectral or {"available": 0},
        # EnMAP material fractions and the heat model built on them (enmap_materials.py);
        # "available": 0 when the city has no confirmed spectral library.
        "enmap": enmap_materials or {"available": 0},
        # Sentinel-2 image the app fades in during the globe fly-in (see stac.fly_in_image).
        "flyIn": fly_in or {},
        # Urban growth summary for the Growth view; "available": 0 when not computed.
        "growth": growth or {"available": 0},
        # City of the district, and where the display buildings' heights come from (shares),
        # so the app can say what data each city has.
        "city": city,
        "heightSources": _height_shares(buildings),
        # "worldpop", or "ghs_pop" where the country has no WorldPop file (pipeline.population_source).
        "populationSource": population_source,
        # Shares of measured blocks per confidence label, the thresholds, and what the
        # footprints were checked against (quality.py); "available": 0 when not computed.
        "dataQuality": data_quality or {"available": 0},
    }
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(payload, separators=(",", ":")), encoding="utf-8")
    return payload


def grid_shape(blocks: pd.DataFrame) -> tuple[int, int]:
    return int(blocks.row.max()) + 1, int(blocks.col.max()) + 1


def grid_origin(blocks: pd.DataFrame, block_size: float) -> tuple[float, float]:
    """South-west corner of the block grid in CRS metres (block x/y are centres)."""
    return float(np.min(blocks.x) - block_size / 2), float(np.min(blocks.y) - block_size / 2)
