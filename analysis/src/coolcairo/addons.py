"""Add-on layers for the app's district file (app v1.12).

Every `make_<layer>.py` script adds its own keys to export/district.json (and the app's copy)
without touching anything else, like make_hot_days.py: the file must round-trip byte for byte
before the write, and every key and value that was there before is compared after it.
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from coolcairo.config import EXPORT_DIR

ROOT = Path(__file__).resolve().parents[3]
DISTRICT = EXPORT_DIR / "district.json"
UNITY_COPY = ROOT / "unity" / "Assets" / "CoolCairo" / "Data" / "district.json"


def load() -> tuple[dict, str]:
    """The Cairo district and its exact text (refuses a file that would not round-trip)."""
    text = DISTRICT.read_text(encoding="utf-8")
    district = json.loads(text)
    if json.dumps(district, separators=(",", ":")) != text:
        raise SystemExit("district.json does not round-trip byte for byte; refusing to rewrite it.")
    return district, text


def block_centres(district: dict) -> tuple[np.ndarray, np.ndarray]:
    """Block centres (x, y) in the district's CRS, row-major from the south-west corner."""
    rows, cols, size = district["rows"], district["cols"], district["blockSize"]
    r, c = np.divmod(np.arange(rows * cols), cols)
    return district["originX"] + (c + 0.5) * size, district["originY"] + (r + 0.5) * size


def rounded(values, digits: int = 3, missing: float = -999.0) -> list[float]:
    out = []
    for v in np.asarray(values, dtype=float).ravel():
        out.append(round(float(v), digits) if np.isfinite(v) else missing)
    return out


def write(district: dict, text: str, top: dict | None = None, blocks: dict | None = None) -> None:
    """Add (or replace) this script's own top-level keys and block arrays, then write both copies."""
    n = district["rows"] * district["cols"]
    for k, v in (blocks or {}).items():
        assert len(v) == n, f"blocks.{k} has {len(v)} values, not {n}"
        district["blocks"][k] = v
    for k, v in (top or {}).items():
        district[k] = v
    out = json.dumps(district, separators=(",", ":"))
    before, after = json.loads(text), json.loads(out)
    mine_top, mine_blocks = set(top or {}), set(blocks or {})
    for k, v in before.items():
        if k == "blocks":
            for bk, bv in v.items():
                assert bk in mine_blocks or after["blocks"][bk] == bv, f"blocks.{bk} changed"
        else:
            assert k in mine_top or after[k] == v, f"{k} changed"
    DISTRICT.write_text(out, encoding="utf-8")
    UNITY_COPY.write_text(out, encoding="utf-8")
    print(f"wrote {DISTRICT} and {UNITY_COPY} ({len(out) // 1024} KB)")
