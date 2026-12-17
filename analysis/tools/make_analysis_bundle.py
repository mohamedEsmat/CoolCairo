"""Bundle the city analysis with the app, so ANALYZE works on a PC without this repository.

    .venv/Scripts/python.exe tools/make_analysis_bundle.py [target]

Target (default ../unity/Builds/Windows/Analysis) gets:
  python/     the self-contained CPython the venv is built on (uv-managed, relocatable), with only
              the packages the pipeline needs (pyproject dependencies and what they require,
              copied file by file from this venv's RECORD lists; no Jupyter, no dev tools).
  analysis/   analyze_city.py, run_pipeline.py, config/ and src/coolcairo (found through a .pth).
  BUNDLE.json what was bundled and when.

The app (CityAnalysis.cs) looks for <exe folder>/Analysis/python/python.exe and
Analysis/analysis/analyze_city.py when it does not run inside the repository, and passes a
writable --cache-dir under its own data folder. Every data source the pipeline uses here is free
and needs no login (Planetary Computer, OpenStreetMap, GHSL, WorldPop, Open-Meteo, NOAA).
"""

from __future__ import annotations

import json
import re
import shutil
import sys
import tomllib
from datetime import datetime
from importlib import metadata
from pathlib import Path

HERE = Path(__file__).resolve().parents[1]          # analysis/
BASE_PYTHON = Path(sys.base_prefix)                  # the uv-managed CPython under the venv
SKIP_PY = {"tcl", "include", "libs", "Scripts"}      # not needed to run (no tkinter, no building)
SKIP_LIB = {"test", "idlelib", "tkinter", "turtledemo", "ensurepip", "site-packages", "__pycache__"}


def norm(name: str) -> str:
    return re.sub(r"[-_.]+", "-", name).lower()


def closure(roots: list[str]) -> list[metadata.Distribution]:
    """The installed distributions the roots need, following their requirements (no extras)."""
    todo, seen, dists = [norm(r) for r in roots], set(), []
    while todo:
        name = todo.pop()
        if name in seen:
            continue
        seen.add(name)
        try:
            dist = metadata.distribution(name)
        except metadata.PackageNotFoundError:
            continue                                  # e.g. a Linux-only marker requirement
        dists.append(dist)
        for req in dist.requires or []:
            if "extra ==" in req:
                continue
            m = re.match(r"\s*([A-Za-z0-9_.-]+)", req)
            marker = req.split(";", 1)[1] if ";" in req else ""
            if "sys_platform" in marker and "win32" not in marker and "!=" not in marker:
                continue
            if m:
                todo.append(norm(m.group(1)))
    return dists


def main() -> int:
    target = Path(sys.argv[1]) if len(sys.argv) > 1 else HERE.parent / "unity" / "Builds" / "Windows" / "Analysis"
    target = target.resolve()
    if target.exists():
        shutil.rmtree(target)
    py = target / "python"

    # 1. The interpreter and its standard library.
    for item in BASE_PYTHON.iterdir():
        if item.name in SKIP_PY:
            continue
        if item.name == "Lib":
            shutil.copytree(item, py / "Lib", ignore=lambda d, names: [n for n in names if n in SKIP_LIB])
        elif item.is_dir():
            shutil.copytree(item, py / item.name)
        else:
            py.mkdir(parents=True, exist_ok=True)
            shutil.copy2(item, py / item.name)
    site = py / "Lib" / "site-packages"
    site.mkdir(parents=True, exist_ok=True)

    # 2. The pipeline's packages, file by file.
    deps = tomllib.loads((HERE / "pyproject.toml").read_text(encoding="utf-8"))["project"]["dependencies"]
    roots = [re.match(r"[A-Za-z0-9_.-]+", d).group(0) for d in deps]
    dists = closure(roots)
    venv_site = Path(metadata.distribution("numpy").locate_file(""))
    files = 0
    for dist in dists:
        for f in dist.files or []:
            src = Path(dist.locate_file(f))
            # Package test suites (scipy, pandas, sklearn...) are never imported by the pipeline.
            if not src.is_file() or "__pycache__" in f.parts or "tests" in f.parts or src.suffix == ".pyc":
                continue
            try:
                rel = src.resolve().relative_to(venv_site.resolve())
            except ValueError:
                continue                              # scripts in Scripts/ etc.
            dst = site / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
            files += 1

    # 3. The analysis code; src/coolcairo is found through a .pth (relative to site-packages).
    ana = target / "analysis"
    ana.mkdir(parents=True)
    for name in ("analyze_city.py", "run_pipeline.py", "pyproject.toml"):
        shutil.copy2(HERE / name, ana / name)
    shutil.copytree(HERE / "config", ana / "config", ignore=shutil.ignore_patterns("__pycache__"))
    shutil.copytree(HERE / "src", ana / "src", ignore=shutil.ignore_patterns("__pycache__", "*.egg-info"))
    # Cairo's heat model record: a city with too few blocks to convert borrows its tree / park
    # effects (enmap_materials.borrow_thin_effects reads REPO_ROOT/export/heat_model.json).
    (target / "export").mkdir()
    shutil.copy2(HERE.parent / "export" / "heat_model.json", target / "export" / "heat_model.json")
    (site / "coolcairo_src.pth").write_text("../../../analysis/src\n", encoding="utf-8")

    size = sum(p.stat().st_size for p in target.rglob("*") if p.is_file())
    (target / "BUNDLE.json").write_text(json.dumps({
        "made": datetime.now().isoformat(timespec="seconds"),
        "python": sys.version.split()[0],
        "packages": sorted(f"{d.metadata['Name']}=={d.version}" for d in dists),
        "files": files, "sizeMB": round(size / 1e6, 1)}, indent=1), encoding="utf-8")
    print(f"bundle: {target}  ({len(dists)} packages, {files} files, {size / 1e6:.0f} MB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
