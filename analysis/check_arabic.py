"""Check the app's Arabic tables against the texts the code asks for.

The Unity app translates through two calls (unity/Assets/CoolCairo/Scripts/Lang/L.cs):
  L.T("Surface heat")             key: the text itself
  L.F($"{n:N0} residents cooled") key: the composite format string "{0:N0} residents cooled"
and texts placed in the scene (Main.unity) by exact match. The tables are
unity/Assets/CoolCairo/Resources/Lang/ar/*.json, {"items": [{"en", "ar", "at"?, "note"?}]}.

  python check_arabic.py                      report on everything
  python check_arabic.py --files UI/GameMenu.cs UI/HudStyle.cs
                                              only keys used in these files (paths under Scripts/)
  python check_arabic.py --files ... --skeleton out.json
                                              also write the missing keys as table items to fill in
  python check_arabic.py --keys out.json      write every key with where it is used

Exit code 1 if a key has no translation or a translation breaks its placeholders or tags.
"""

from __future__ import annotations

import argparse
import collections
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
SCRIPTS = REPO / "unity" / "Assets" / "CoolCairo" / "Scripts"
TABLES = REPO / "unity" / "Assets" / "CoolCairo" / "Resources" / "Lang" / "ar"
SCENE = REPO / "unity" / "Assets" / "CoolCairo" / "Main.unity"

CALL = re.compile(r"(?<![\w.])L\s*\.\s*(T|F)\s*\(")
TAG = re.compile(
    r"</?(?:#[0-9A-Fa-f]{3,8}|(?:b|i|u|s|color|size|alpha|mark|font|font-weight|voffset|cspace|mspace|indent|"
    r"line-indent|line-height|margin|margin-left|margin-right|lowercase|uppercase|allcaps|smallcaps|sup|sub|"
    r"link|nobr|style|rotate|gradient|width|align|material|br|sprite|space|pos|page)(?:[= ][^<>]*)?)>"
)
HOLE = re.compile(r"(?<!\{)\{(\d+)(,[^:{}]*)?(:[^{}]*)?\}")
ARABIC_INDIC = re.compile(r"[\u0660-\u0669\u06F0-\u06F9]")
TASHKEEL = re.compile(r"[\u064B-\u065F\u0670]")
SKIP_FILES = ("SelfTest", "AutoTest", "DemoShot", "DemoRecorder")


@dataclass
class Use:
    kind: str  # "T", "F" or "dyn" (a call with no literal)
    key: str
    where: str


# ---------- C# scanning ----------

ESC = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", '"': '"', "'": "'", "\\": "\\", "a": "\a", "b": "\b",
       "f": "\f", "v": "\v"}


def _escape(src: str, i: int) -> tuple[str, int]:
    """C# escape sequence at src[i] == '\\'; returns (text, next index)."""
    c = src[i + 1]
    if c in ESC:
        return ESC[c], i + 2
    if c == "u":
        return chr(int(src[i + 2:i + 6], 16)), i + 6
    if c == "U":
        return chr(int(src[i + 2:i + 10], 16)), i + 10
    if c == "x":
        j = i + 2
        while j < len(src) and j < i + 6 and src[j] in "0123456789abcdefABCDEF":
            j += 1
        return chr(int(src[i + 2:j], 16)), j
    return "\\" + c, i + 2


def parse_literal(src: str, i: int, uses: list[Use], fname: str) -> tuple[str | None, bool, int]:
    """String literal starting at src[i]. Returns (key, interpolated, end index after it).

    For an interpolated string the key is the composite format string FormattableString.Format
    gives: holes numbered {0}, {1}, ... with their alignment and format, braces escaped as {{ }}.
    Calls to L.T / L.F inside the holes are added to uses.
    """
    m = re.match(r'(\$@|@\$|\$|@)?"', src[i:i + 3])
    if not m:
        return None, False, i
    pre = m.group(1) or ""
    interp, verbatim = "$" in pre, "@" in pre
    j = i + len(m.group(0))
    out: list[str] = []
    hole_no = 0
    while j < len(src):
        c = src[j]
        if interp and c == "{":
            if src.startswith("{{", j):
                out.append("{{")
                j += 2
                continue
            j, spec = _hole(src, j + 1, uses, fname)
            out.append("{" + str(hole_no) + spec + "}")
            hole_no += 1
            continue
        if interp and src.startswith("}}", j):
            out.append("}}")
            j += 2
            continue
        if verbatim and src.startswith('""', j):
            out.append('"')
            j += 2
            continue
        if c == "\\" and not verbatim:
            t, j = _escape(src, j)
            out.append(t)
            continue
        if c == '"':
            return "".join(out), interp, j + 1
        out.append(c)
        j += 1
    raise ValueError(f"{fname}: unterminated string at {i}")


def _skip_string_or_char(src: str, j: int, uses: list[Use], fname: str) -> int | None:
    if src[j] == "'":
        k = j + 1
        while src[k] != "'":
            k += 2 if src[k] == "\\" else 1
        return k + 1
    if re.match(r'(\$@|@\$|\$|@)?"', src[j:j + 3]):
        _, _, end = parse_literal(src, j, uses, fname)
        return end
    return None


def _hole(src: str, j: int, uses: list[Use], fname: str) -> tuple[int, str]:
    """Parse an interpolation hole starting after '{'. Returns (index after '}', ',align:format')."""
    depth = 0
    start = j
    align_at = fmt_at = -1
    while True:
        c = src[j]
        end = _skip_string_or_char(src, j, uses, fname)
        if end is not None:
            j = end
            continue
        if c in "([{":
            depth += 1
        elif c in ")]":
            depth -= 1
        elif c == "}":
            if depth == 0:
                break
            depth -= 1
        elif c == "," and depth == 0 and align_at < 0 and fmt_at < 0:
            align_at = j
        elif c == ":" and depth == 0 and fmt_at < 0:
            if src[j + 1] == ":":  # global::
                j += 2
                continue
            fmt_at = j
            j = src.index("}", j)  # a format string runs to the closing brace
            break
        j += 1
    expr_end = min(x for x in (align_at, fmt_at, j) if x >= 0)
    scan_calls(src[start:expr_end], uses, fname, offset_line=src.count("\n", 0, start))
    spec = ""
    if align_at >= 0:
        spec += "," + src[align_at + 1:(fmt_at if fmt_at >= 0 else j)].strip()
    if fmt_at >= 0:
        spec += ":" + src[fmt_at + 1:j]
    return j + 1, spec


def scan_calls(src: str, uses: list[Use], fname: str, offset_line: int = 0) -> None:
    """Find L.T( / L.F( calls in code, skipping comments; strings are parsed (their holes too)."""
    j = 0
    n = len(src)
    while j < n:
        if src.startswith("//", j):
            j = src.find("\n", j)
            j = n if j < 0 else j
            continue
        if src.startswith("/*", j):
            j = src.find("*/", j) + 2
            continue
        m = CALL.match(src, j) if src[j] == "L" else None
        if m and (j == 0 or not (src[j - 1].isalnum() or src[j - 1] in "_.")):
            k = m.end()
            while k < n and src[k] in " \t\r\n":
                k += 1
            line = offset_line + src.count("\n", 0, j) + 1
            where = f"{fname}:{line}"
            # Calls inside the holes are added when the walk reaches the literal itself.
            key, interp, _ = parse_literal(src, k, [], fname) if k < n else (None, False, k)
            if key is None:
                uses.append(Use("dyn", "", where))
            else:
                kind = m.group(1)
                if kind == "F" and not interp:
                    kind = "T"  # L.F("plain") is allowed but behaves like L.T
                if kind == "T" and interp:
                    uses.append(Use("bad", key, where + " (L.T with $\"...\": use L.F)"))
                uses.append(Use(kind, key, where))
            j = m.end()
            continue
        end = _skip_string_or_char(src, j, uses, fname)
        if end is not None:
            j = end
            continue
        j += 1


def code_uses(files: list[str] | None) -> list[Use]:
    uses: list[Use] = []
    paths = sorted(SCRIPTS.rglob("*.cs"))
    if files:
        wanted = {f.replace("\\", "/") for f in files}
        paths = [p for p in paths if p.relative_to(SCRIPTS).as_posix() in wanted]
        missing = wanted - {p.relative_to(SCRIPTS).as_posix() for p in paths}
        if missing:
            sys.exit(f"not found under Scripts/: {sorted(missing)}")
    for p in paths:
        rel = p.relative_to(SCRIPTS).as_posix()
        if any(s in p.name for s in SKIP_FILES) or rel.startswith("Lang/"):
            continue
        scan_calls(p.read_text(encoding="utf-8-sig"), uses, rel)
    return uses


# ---------- scene texts ----------

def scene_texts() -> list[str]:
    import yaml

    raw = SCENE.read_text(encoding="utf-8")
    raw = re.sub(r"^%.*$", "", raw, flags=re.M)
    raw = re.sub(r"^--- !u!\d+ &-?\d+.*$", "---", raw, flags=re.M)
    texts: list[str] = []
    for doc in yaml.safe_load_all(raw):
        if not isinstance(doc, dict):
            continue
        for body in doc.values():
            if isinstance(body, dict) and isinstance(body.get("m_text"), str):
                t = body["m_text"]
                if re.search(r"[A-Za-z]{2,}", re.sub(r"<[^>]+>", "", t)):
                    texts.append(t)
    return sorted(set(texts))


# ---------- tables ----------

def load_tables() -> tuple[dict[str, str], list[str]]:
    table: dict[str, str] = {}
    problems: list[str] = []
    for f in sorted(TABLES.glob("*.json")):
        try:
            items = json.loads(f.read_text(encoding="utf-8"))["items"]
        except (json.JSONDecodeError, KeyError) as e:
            problems.append(f"{f.name}: not a valid table ({e})")
            continue
        for it in items:
            en, ar = it.get("en"), it.get("ar")
            if not en:
                continue
            if en in table and ar and table[en] != ar:
                problems.append(f"{f.name}: two translations for {en!r}: {table[en]!r} / {ar!r}")
            if ar:
                table.setdefault(en, ar)
    return table, problems


def holes(s: str) -> list[str]:
    return sorted(m.group(0) for m in HOLE.finditer(s)) + ["{{"] * s.count("{{") + ["}}"] * s.count("}}")


def tags(s: str) -> list[str]:
    return sorted(TAG.findall(s))


def check(files: list[str] | None, skeleton: Path | None, keys_out: Path | None) -> int:
    uses = code_uses(files)
    table, problems = load_tables()
    scene = [] if files else scene_texts()

    by_key: dict[str, list[Use]] = collections.defaultdict(list)
    for u in uses:
        if u.kind in ("T", "F"):
            by_key[u.key].append(u)
    bad = [u for u in uses if u.kind == "bad"]
    dyn = [u for u in uses if u.kind == "dyn"]

    missing = [k for k in by_key if k not in table] + [t for t in scene if t not in table]
    broken: list[str] = []
    for k, ar in table.items():
        is_format = any(u.kind == "F" for u in by_key.get(k, []))
        if is_format and holes(k) != holes(ar):
            broken.append(f"placeholders differ: {k!r} -> {ar!r}")
        if tags(k) != tags(ar):
            broken.append(f"tags differ: {k!r} -> {ar!r}")
        if ARABIC_INDIC.search(ar):
            broken.append(f"Arabic-Indic digits (use 0-9): {ar!r}")
    warn = [f"diacritics: {ar!r}" for ar in table.values() if TASHKEEL.search(ar)]

    print(f"code: {len(uses)} calls, {len(by_key)} distinct keys"
          f"{'' if files else f'; scene: {len(scene)} texts'}; table: {len(table)} entries")
    for title, rows in (("MISSING", [f"{by_key[k][0].where if k in by_key else 'Main.unity'}  {k!r}" for k in missing]),
                        ("BROKEN", broken), ("BAD CALL", [u.where for u in bad]), ("TABLE", problems),
                        ("DYNAMIC (check by hand)", [u.where for u in dyn]), ("WARN", warn)):
        if rows:
            print(f"\n{title} ({len(rows)}):")
            for r in rows[:400]:
                print("  " + r)

    if skeleton:
        items = [{"en": k, "ar": "", "at": by_key[k][0].where if k in by_key else "Main.unity"} for k in missing]
        skeleton.write_text(json.dumps({"items": items}, ensure_ascii=False, indent=1), encoding="utf-8")
        print(f"\nwrote {len(items)} items to {skeleton}")
    if keys_out:
        rows = [{"en": k, "kind": us[0].kind, "at": [u.where for u in us]} for k, us in by_key.items()]
        keys_out.write_text(json.dumps(rows, ensure_ascii=False, indent=1), encoding="utf-8")

    return 1 if (missing or broken or bad or problems) else 0


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--files", nargs="*", help="only these files (paths under Scripts/)")
    ap.add_argument("--skeleton", type=Path, help="write missing keys as table items")
    ap.add_argument("--keys", type=Path, help="write every key with where it is used")
    a = ap.parse_args()
    sys.exit(check(a.files, a.skeleton, a.keys))


if __name__ == "__main__":
    main()
