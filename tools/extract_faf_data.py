"""Generate SupComAP data from a local FAF install.

Reads FAF's co-op mission scripts and unit blueprints (never copied into this repo) and writes:
  world/supreme-commander/missions.json      objectives per mission (the AP locations)
  mod/SupComAP/lua/ap/factionmap.lua         unit id -> the other factions' equivalents

Usage (stdlib only):
  python tools/extract_faf_data.py [--maps "C:/Users/you/Game Test/maps"] [--faf C:/ProgramData/FAForever]
"""
import argparse
import json
import re
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
# Cybran, UEF, Aeon, then Forged Alliance. Must cover every map in LEVELS (the apworld's data.py).
MISSIONS = ([f"SCCA_Coop_{c}0{n}" for c in "REA" for n in range(1, 7)]
            + [f"X1CA_Coop_00{n}" for n in range(1, 7)])

# Objectives are stored under keys like M1P2: mission phase 1, primary objective 2. The letter is the kind:
# P primary, S secondary, B bonus, H hidden.
KEY = r"M(\d+)([PSBH])(\d+)\w*"
# An objective being created: ScenarioInfo.M1P2 = Objectives.Build(
OBJ_RE = re.compile(rf"ScenarioInfo\.({KEY})\s*=\s*Objectives\.(\w+)\s*\(")
# A key at the start of a name, and the faction after it if only that faction gets the objective.
KEY_RE = re.compile(r"^(M\d+[PSBH]\d+)(UEF|Cybran|Aeon)?")
# Any mention of an objective, to notice ones that OBJ_RE missed.
REF_RE = re.compile(r"ScenarioInfo\.(M\d+[PSBH]\d+\w*)")

# Objectives only one faction gets that don't say so in their name.
FACTION_ONLY = {
    ("X1CA_Coop_005", "M3S1"): "Aeon",  # Mind Games: "Capture Science Building"
}
# Phases whose number isn't their place in the mission.
PHASES = {
    ("SCCA_Coop_E02", "M15"): "M1.5",  # Snow Blind: between missions 1 and 2
}
# Objectives the scripts mention but never create, so their warning means nothing.
NOT_CREATED = {
    ("SCCA_Coop_R05", "M1S1"),
    ("SCCA_Coop_E02", "M1H1"), ("SCCA_Coop_E02", "M1H2"), ("SCCA_Coop_E02", "M2H1"),
    ("SCCA_Coop_E05", "M3P1"),  # the same objective as M2P1
    ("SCCA_Coop_A01", "M7P1"),
    ("SCCA_Coop_A05", "M1B4"),
    ("X1CA_Coop_002", "M4S1Cybran"),
}


def norm_key(key):
    """'M1P2Obj' / 'M1P2Objective' -> 'M1P2', 'M3S1Cybran' stays (the mod normalizes the same way)."""
    m = KEY_RE.match(key)
    return m.group(1) + (m.group(2) or "") if m else key


def strip_loc(s):
    """Removes the translation tag the game puts in front of a text: "<LOC X_1>Build" -> "Build"."""
    return re.sub(r"^<LOC [^>]*>", "", s).strip()


def strip_comments(text):
    """Blanks out Lua comments, but not a "--" inside a string."""
    # Match comments and strings alike, so that a string is stepped over as a whole.
    token = re.compile(r"""--\[\[.*?\]\]|--[^\n]*|'(?:\\.|[^'\\\n])*'|"(?:\\.|[^"\\\n])*\"""", re.S)
    return token.sub(lambda m: "" if m.group().startswith("--") else m.group(), text)


def call_args(text, start):
    """Split the top-level arguments of the call whose '(' is at text[start-1]."""
    # Walk through the text one character at a time. depth counts open brackets, and quote is the quote
    # mark of the string we are in, if any; only commas at depth 1 outside strings separate arguments.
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
    """Reads a map's texts (NAME = 'text' lines in its _strings.lua file) into a dict."""
    files = [p for p in map_dir.iterdir() if p.name.lower().endswith("_strings.lua")]
    strings = {}
    for f in files:
        for m in re.finditer(r"^(\w+)\s*=\s*(['\"])(.*?)\2\s*(?:--.*)?$", f.read_text(encoding="latin-1"), re.M):
            strings[m.group(1)] = strip_loc(m.group(3)).replace("\\'", "'").replace('\\"', '"')
    return strings


def find_map_dir(maps, mission):
    """Folder of the newest version of a mission, e.g. SCCA_Coop_R01.v0020."""
    dirs = sorted(d for d in maps.iterdir() if d.is_dir() and d.name.lower().startswith(mission.lower() + ".v"))
    if not dirs:
        raise SystemExit(f"{mission} not found in {maps}: open it once in the FAF co-op lobby so FAF downloads it")
    return dirs[-1]


def extract_mission(map_dir, mission):
    """Reads one mission's script and returns its entry for missions.json: every objective it creates,
    in the order the location ids rely on, followed by "Mission Complete"."""
    script = next(p for p in map_dir.iterdir() if p.name.lower() == f"{mission.lower()}_script.lua")
    text = strip_comments(script.read_text(encoding="latin-1"))
    strings = load_strings(map_dir)
    objectives, seen = [], set()
    for m in OBJ_RE.finditer(text):
        key = norm_key(m.group(1))
        if key in seen:  # same objective created on alternative code paths
            continue
        seen.add(key)
        # The call is Objectives.<Type>(kind, 'incomplete', title, ...).
        args = call_args(text, m.end())
        kind = args[0].strip("'\"") if args else "primary"
        if m.group(3) == "H":
            kind = "hidden"
        # The title is a text of its own or a name from the strings file. Drop its %s and %d placeholders.
        title_expr = args[2] if len(args) > 2 else ""
        tm = re.match(r"(?:LOCF\(\s*)?OpStrings\.(\w+)", title_expr)
        title = strings.get(tm.group(1), tm.group(1)) if tm else strip_loc(title_expr.strip("'\""))
        title = title.replace("%s ", "").replace("%d ", "")
        phase = "M" + m.group(2)
        objective = {"key": key, "phase": PHASES.get((mission, phase), phase), "kind": kind, "title": title}
        only = KEY_RE.match(key).group(2) or FACTION_ONLY.get((mission, key))
        if only:
            # The scripts have no Seraphim player; the mod tells them it is Aeon.
            objective["factions"] = ["Aeon", "Seraphim"] if only == "Aeon" else [only]
        objectives.append(objective)
    # Catch objectives OBJ_RE can't parse.
    for key in sorted({norm_key(k) for k in REF_RE.findall(text)} - seen):
        if (mission, key) in NOT_CREATED:
            continue
        print(f"WARNING: {mission} mentions {key}, but no objective was extracted for it")
    # Keep script order within a phase, phases in mission order.
    objectives.sort(key=lambda o: float(o["phase"][1:]))
    objectives.append({"key": "WIN", "phase": "WIN", "kind": "complete", "title": "Mission Complete"})
    return {"map": mission.lower(), "version": map_dir.name.split(".v")[-1], "objectives": objectives}


# The rest of this file works out which units of different factions are equivalent.
FACTIONS = ("uef", "cybran", "aeon", "seraphim")
# Id prefix -> (faction, family). Families: u = the original game, x = Forged Alliance, d = patch units,
# z = support factories. Seraphim only exists from Forged Alliance on.
PREFIXES = {
    "ue": ("uef", "u"), "ur": ("cybran", "u"), "ua": ("aeon", "u"), "xs": ("seraphim", "x"),
    "xe": ("uef", "x"), "xr": ("cybran", "x"), "xa": ("aeon", "x"),
    "de": ("uef", "d"), "dr": ("cybran", "d"), "da": ("aeon", "d"), "ds": ("seraphim", "d"),
    "ze": ("uef", "z"), "zr": ("cybran", "z"), "za": ("aeon", "z"), "zs": ("seraphim", "z"),
}
# (unit's family, other faction) -> prefixes to look for the same number in, in order of preference.
# x ids are FA-expansion units; their numbers only line up with other x ids (xrb0304 is a Hive,
# ueb0304 a Quantum Gate), so they never fall back to u/d prefixes.
CANDIDATES = {
    "u": {"uef": ["ue", "xe", "de"], "cybran": ["ur", "xr", "dr"], "aeon": ["ua", "xa", "da"], "seraphim": ["xs"]},
    "x": {"uef": ["xe"], "cybran": ["xr"], "aeon": ["xa"], "seraphim": ["xs"]},
    "d": {"uef": ["de", "xe", "ue"], "cybran": ["dr", "xr", "ur"], "aeon": ["da", "xa", "ua"], "seraphim": ["ds", "xs"]},
    "z": {"uef": ["ze"], "cybran": ["zr"], "aeon": ["za"], "seraphim": ["zs"]},
}
# Hand-checked fixes where the numbering doesn't line up; None = no equivalent (keep the unit).
OVERRIDES = {
    ("xrb0304", "seraphim"): None,  # Hive T3 vs Seraphim Quantum Gate
    # T1 tanks: Cybran's is an assault bot with its own number
    ("uel0201", "cybran"): "url0107",
    ("ual0201", "cybran"): "url0107",
    # T3 shields: Cybran's is the ED4, the fourth of its five shield steps
    ("ueb4301", "cybran"): "urb4206",
    ("uab4301", "cybran"): "urb4206",
    # Mobile shields: Cybran's counterpart is the stealth field
    ("uel0307", "cybran"): "url0306",
    ("ual0307", "cybran"): "url0306",
    # Aeon attack boat: nobody else has a T1 anti-air boat, so use the frigate
    ("uas0102", "uef"): "ues0103",
    ("uas0102", "cybran"): "urs0103",
    ("uas0102", "seraphim"): "xss0103",
}


def unit_ids(faf):
    """Every unit id in FAF's unit archive, which is a zip with one blueprint (.bp) file per unit."""
    ids = set()
    with zipfile.ZipFile(faf / "gamedata" / "units.nx2") as z:
        for n in z.namelist():
            m = re.match(r"units/([a-z0-9]+)/\1_unit\.bp$", n.lower())
            if m:
                ids.add(m.group(1))
    return ids


def faction_map(ids):
    """Unit id -> {other faction: equivalent id}."""
    out = {}
    for uid in sorted(ids):
        prefix, rest = uid[:2], uid[2:]
        # Only playable units and structures: skip civilians (c), ops/objects and odd ids. Seraphim
        # needs no rows, because no campaign gives the player Seraphim units.
        if prefix not in PREFIXES or not re.fullmatch(r"[albs]\d{4}", rest):
            continue
        own, family = PREFIXES[prefix]
        if own == "seraphim":
            continue
        # Equivalent units mostly share their number: uel0101 and url0101 are both T1 land scouts.
        row = {}
        for fac in FACTIONS:
            if fac == own:
                continue
            if (uid, fac) in OVERRIDES:
                hit = OVERRIDES[(uid, fac)]
            else:
                hit = next((c + rest for c in CANDIDATES[family][fac] if c + rest in ids), None)
            if hit:
                assert hit in ids, f"{uid}: {hit} doesn't exist"
                row[fac] = hit
        if row:
            out[uid] = row
    return out


def write_factionmap(fmap, path):
    """Writes the result of faction_map() as the Lua table the mod imports."""
    lines = [
        "-- GENERATED by tools/extract_faf_data.py from FAF units.nx2. Do not edit by hand.",
        "-- Blueprint id -> equivalent id for each other faction (missing = keep the unit).",
        "Map = {",
    ]
    for uid, row in fmap.items():
        parts = ", ".join(f"{f} = '{row[f]}'" for f in FACTIONS if f in row)
        lines.append(f"    {uid} = {{ {parts} }},")
    lines.append("}")
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main():
    """Reads the FAF install and writes both files."""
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
    print(f"factionmap: {len(fmap)} units mapped")


if __name__ == "__main__":
    main()
