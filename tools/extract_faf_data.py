"""Generate SupComAP data from a local FAF install.

Reads FAF's co-op mission scripts and unit blueprints (never copied into this repo) and writes:
  world/supreme-commander/missions.json      objectives per mission (the AP locations)
  mod/SupComAP/lua/ap/factionmap.lua         Cybran unit id -> UEF/Aeon/Seraphim equivalent

Usage (stdlib only):
  python tools/extract_faf_data.py [--maps "C:/Users/you/Game Test/maps"] [--faf C:/ProgramData/FAForever]
"""
import argparse
import json
import re
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
MISSIONS = ["SCCA_Coop_R01", "SCCA_Coop_R02", "SCCA_Coop_R03", "SCCA_Coop_R04", "SCCA_Coop_R05", "SCCA_Coop_R06"]

OBJ_RE = re.compile(r"ScenarioInfo\.(M(\d+)([PSBH])(\d+)\w*)\s*=\s*Objectives\.(\w+)\s*\(")
KEY_RE = re.compile(r"^(M\d+[PSBH]\d+)")
REF_RE = re.compile(r"ScenarioInfo\.(M\d+[PSBH]\d+\w*)")


def norm_key(key):
    """'M1P2Obj' / 'M1P2Objective' -> 'M1P2' (the mod normalizes the same way)."""
    m = KEY_RE.match(key)
    return m.group(1) if m else key


def strip_loc(s):
    return re.sub(r"^<LOC [^>]*>", "", s).strip()


def call_args(text, start):
    """Split the top-level arguments of the call whose '(' is at text[start-1]."""
    depth, args, cur, i, quote = 1, [], [], start, None
    while i < len(text) and depth:
        c = text[i]
        if quote:
            cur.append(c)
            if c == quote and text[i - 1] != "\\":
                quote = None
        elif c in "'\"":
            quote = c
            cur.append(c)
        elif c == "-" and text.startswith("--", i):
            while i < len(text) and text[i] != "\n":
                i += 1
            continue
        elif c in "({[":
            depth += 1
            cur.append(c)
        elif c in ")}]":
            depth -= 1
            if depth:
                cur.append(c)
        elif c == "," and depth == 1:
            args.append("".join(cur).strip())
            cur = []
        else:
            cur.append(c)
        i += 1
    args.append("".join(cur).strip())
    return args


def load_strings(map_dir):
    files = [p for p in map_dir.iterdir() if p.name.lower().endswith("_strings.lua")]
    strings = {}
    for f in files:
        for m in re.finditer(r"^(\w+)\s*=\s*(['\"])(.*?)\2\s*$", f.read_text(encoding="latin-1"), re.M):
            strings[m.group(1)] = strip_loc(m.group(3)).replace("\\'", "'").replace('\\"', '"')
    return strings


def find_map_dir(maps, mission):
    dirs = sorted(d for d in maps.iterdir() if d.is_dir() and d.name.lower().startswith(mission.lower() + ".v"))
    if not dirs:
        raise SystemExit(f"{mission} not found in {maps}: open it once in the FAF co-op lobby so FAF downloads it")
    return dirs[-1]


def extract_mission(map_dir, mission):
    script = next(p for p in map_dir.iterdir() if p.name.lower() == f"{mission.lower()}_script.lua")
    text = script.read_text(encoding="latin-1")
    strings = load_strings(map_dir)
    objectives, seen = [], set()
    for m in OBJ_RE.finditer(text):
        key = norm_key(m.group(1))
        if key in seen:  # same objective created on alternative code paths
            continue
        seen.add(key)
        args = call_args(text, m.end())
        kind = args[0].strip("'\"") if args else "primary"
        if m.group(3) == "H":
            kind = "hidden"
        title_expr = args[2] if len(args) > 2 else ""
        tm = re.match(r"(?:LOCF\(\s*)?OpStrings\.(\w+)", title_expr)
        title = strings.get(tm.group(1), tm.group(1)) if tm else strip_loc(title_expr.strip("'\""))
        title = title.replace("%s ", "").replace("%d ", "")
        objectives.append({"key": key, "phase": "M" + m.group(2), "kind": kind, "title": title})
    # Catch objectives OBJ_RE can't parse. Expected: R05 M1S1, which the script mentions but never creates.
    for key in sorted({norm_key(k) for k in REF_RE.findall(text)} - seen):
        print(f"WARNING: {mission} mentions {key}, but no objective was extracted for it")
    # Keep script order within a phase, phases in mission order.
    objectives.sort(key=lambda o: int(o["phase"][1:]))
    objectives.append({"key": "WIN", "phase": "WIN", "kind": "complete", "title": "Mission Complete"})
    return {"map": mission.lower(), "version": map_dir.name.split(".v")[-1], "objectives": objectives}


# Cybran prefix -> candidate prefixes per faction, in order of preference.
PREFIXES = {
    "ur": {"uef": ["ue", "xe", "de"], "aeon": ["ua", "xa", "da"], "sera": ["xs"]},
    # xr ids are FA-expansion units; their numbers only line up with other x ids (xrb0304 is a
    # Hive, ueb0304 a Quantum Gate), so never fall back to u/d prefixes here.
    "xr": {"uef": ["xe"], "aeon": ["xa"], "sera": ["xs"]},
    "dr": {"uef": ["de", "xe", "ue"], "aeon": ["da", "xa", "ua"], "sera": ["ds", "xs"]},
    "zr": {"uef": ["ze"], "aeon": ["za"], "sera": ["zs"]},
}
# Hand-checked fixes where the numbering doesn't line up; None = no equivalent (keep the Cybran unit).
OVERRIDES = {
    ("xrb0304", "sera"): None,  # Hive T3 vs Seraphim Quantum Gate
}


def unit_ids(faf):
    ids = set()
    with zipfile.ZipFile(faf / "gamedata" / "units.nx2") as z:
        for n in z.namelist():
            m = re.match(r"units/([a-z0-9]+)/\1_unit\.bp$", n.lower())
            if m:
                ids.add(m.group(1))
    return ids


def faction_map(ids):
    out = {}
    for cid in sorted(ids):
        prefix, rest = cid[:2], cid[2:]
        # Only playable units and structures: skip civilians (c), ops/objects and odd ids.
        if prefix not in PREFIXES or not re.fullmatch(r"[albs]\d{4}", rest):
            continue
        row = {}
        for fac, cands in PREFIXES[prefix].items():
            if (cid, fac) in OVERRIDES:
                hit = OVERRIDES[(cid, fac)]
            else:
                hit = next((c + rest for c in cands if c + rest in ids), None)
            if hit:
                row[fac] = hit
        if row:
            out[cid] = row
    return out


def write_factionmap(fmap, path):
    lines = [
        "-- GENERATED by tools/extract_faf_data.py from FAF units.nx2. Do not edit by hand.",
        "-- Cybran blueprint id -> equivalent id for each other faction (missing = keep the Cybran unit).",
        "Map = {",
    ]
    for cid, row in fmap.items():
        parts = ", ".join(f"{f} = '{row[f]}'" for f in ("uef", "aeon", "sera") if f in row)
        lines.append(f"    {cid} = {{ {parts} }},")
    lines.append("}")
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--maps", default=str(Path.home() / "Game Test" / "maps"))
    ap.add_argument("--faf", default="C:/ProgramData/FAForever")
    a = ap.parse_args()
    maps, faf = Path(a.maps), Path(a.faf)

    missions = [extract_mission(find_map_dir(maps, m), m) for m in MISSIONS]
    out = REPO / "world" / "supreme-commander" / "missions.json"
    out.write_text(json.dumps({"missions": missions}, indent=2) + "\n", encoding="utf-8")
    for m in missions:
        print(f"{m['map']} v{m['version']}: {len(m['objectives'])} locations")

    fmap = faction_map(unit_ids(faf))
    write_factionmap(fmap, REPO / "mod" / "SupComAP" / "lua" / "ap" / "factionmap.lua")
    print(f"factionmap: {len(fmap)} Cybran units mapped")


if __name__ == "__main__":
    main()
