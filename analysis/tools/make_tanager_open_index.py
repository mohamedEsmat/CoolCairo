"""Index of Planet's free Tanager hyperspectral scenes, for the app's ANALYZE check.

    .venv/Scripts/python.exe tools/make_tanager_open_index.py

Reads Planet's open static STAC catalogue (CC BY 4.0, no login):
    https://www.planet.com/data/stac/tanager-core-imagery/catalog.json
and writes ../unity/Assets/CoolCairo/Resources/tanager_open_index.json: for every scene its id,
collection (urban, agriculture, ...), date and time, cloud share, footprint (outer ring, rounded),
and the surface-reflectance (ortho_sr_hdf5) download link and size. The app tests a searched
place against the footprints (CityAnalysis.TanagerOpenAt), so the check is instant and offline.
Rerun when Planet adds scenes; the file records when it was made.
"""

from __future__ import annotations

import json
import sys
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
from pathlib import Path

ROOT = "https://www.planet.com/data/stac/tanager-core-imagery/catalog.json"
OUT = Path(__file__).resolve().parents[2] / "unity" / "Assets" / "CoolCairo" / "Resources" / "tanager_open_index.json"
AGENT = "CoolCairo/1.11 (urban heat planning tool)"


def get(url: str) -> dict:
    req = urllib.request.Request(url, headers={"User-Agent": AGENT})
    with urllib.request.urlopen(req, timeout=60) as r:
        return json.load(r)


def links(doc: dict, rel: str) -> list[str]:
    return [link["href"] for link in doc.get("links", []) if link.get("rel") == rel]


def scene(collection: str, url: str) -> dict | None:
    item = get(url)
    geom = item.get("geometry") or {}
    ring = (geom.get("coordinates") or [[]])[0] if geom.get("type") == "Polygon" else \
           (geom.get("coordinates") or [[[]]])[0][0] if geom.get("type") == "MultiPolygon" else []
    if len(ring) < 4:
        return None
    props = item.get("properties", {})
    sr = item.get("assets", {}).get("ortho_sr_hdf5", {})
    return {
        "id": item["id"], "collection": collection,
        "datetime": props.get("datetime", "")[:19],
        "cloud": props.get("eo:cloud_cover", props.get("cloud_percent", -1)),
        "ring": [[round(x, 4), round(y, 4)] for x, y, *_ in ring],
        "srHref": sr.get("href", ""), "srBytes": sr.get("file:size", 0),
    }


def main() -> int:
    catalog = get(ROOT)
    jobs = []
    for child in links(catalog, "child"):
        coll = get(child)
        name = coll.get("id", child.rstrip("/").split("/")[-2])
        jobs += [(name, href) for href in links(coll, "item")]
    print(f"{len(jobs)} scenes in {len(links(catalog, 'child'))} collections; reading items...")
    with ThreadPoolExecutor(max_workers=12) as pool:
        scenes = [s for s in pool.map(lambda j: scene(*j), jobs) if s]
    scenes.sort(key=lambda s: s["datetime"])
    OUT.write_text(json.dumps({
        "source": ROOT, "licence": "CC BY 4.0 (Planet Labs PBC)",
        "made": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "scenes": scenes}, separators=(",", ":")), encoding="utf-8")
    print(f"{len(scenes)} scenes -> {OUT} ({OUT.stat().st_size / 1e3:.0f} kB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
