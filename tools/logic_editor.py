"""Local editor for the world's locations, unit requirements and item classifications (stdlib only).

Usage:
  python tools/logic_editor.py [--port 8765] [--no-browser]

Serves tools/logic_editor.html and loads the real world files on every page load. Save writes:
  requirements.json   unit groups each objective adds (data.py carries them forward), plus "_groups" (group names) and "_note" keys,
                      which the world ignores
  data.py             only the item classifications, EXCLUDED_OBJECTIVES, FILLER_ONLY_OBJECTIVES,
                      UNIT_CAP_REQUIREMENTS and EFFICIENCY_REQUIREMENTS, only where changed
Objective keys and titles come from missions.json (tools/extract_faf_data.py) and are read-only.
"""
import argparse
import ast
import hashlib
import json
import re
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

TOOLS = Path(__file__).resolve().parent
WORLD = TOOLS.parent / "world" / "supreme-commander"
FACTIONS = ["UEF", "Cybran", "Aeon", "Seraphim"]  # data.FACTIONS (this tool only uses the standard library)
# Item classifications: name on the page -> how it is written in data.py.
CLASSES = {
    "progression+useful": "ItemClassification.progression | ItemClassification.useful",
    "progression": "ItemClassification.progression",
    "useful": "ItemClassification.useful",
    "filler": "ItemClassification.filler",
}
# What an objective's drops can be -> the set in data.py that lists those objectives. Others are "normal".
DROP_SETS = {"filler": "FILLER_ONLY_OBJECTIVES", "none": "EXCLUDED_OBJECTIVES"}
# Values a mission needs, raised with progressive items: field on the page -> (table in data.py, which maps
# FAF map key -> value, highest value the logic can ask for, name in messages). The highest values are
# MAX_PROGRESSIVE_CAP and MAX_PROGRESSIVE_EFFICIENCY in data.py.
NEEDED = {
    "unit_cap": ("UNIT_CAP_REQUIREMENTS", 1000, "unit cap"),
    "efficiency": ("EFFICIENCY_REQUIREMENTS", 100, "resource efficiency"),
}
# Starting names for Qsfff's 18 groups, until the file has its own: (first UEF unit, UEF unit count).
DEFAULT_NAMES = {
    ("MA12 Striker (UEF T1 Medium Tank)", 1): "T1 tank",
    ("Scorcher (UEF T1 Attack Bomber)", 1): "T1 bomber",
    ("Cyclone (UEF T1 Interceptor)", 3): "T1 anti-air",
    ("Triad (UEF T2 Point Defense)", 5): "Early naval / T2 PD",
    ("Mongoose (UEF T2 Gatling Bot)", 5): "T2 ground or PD",
    ("Air Cleaner (UEF T2 Anti-Air Flak Artillery)", 2): "T2 flak",
    ("Valiant Class (UEF T2 Destroyer)", 6): "T2 strike",
    ("Valiant Class (UEF T2 Destroyer)", 2): "T2 warship",
    ("Governor Class (UEF T2 Cruiser)", 1): "T2 cruiser",
    ("C14 Star Lifter (UEF T2 Air Transport)", 1): "T2 transport",
    ("Mass Pump 2 (UEF T2 Mass Extractor)", 1): "T2 mass",
    ("EG - 200 Fusion Reactor (UEF T2 Power Generator)", 1): "T2 power",
    ("Wasp (UEF T3 Air Superiority Fighter)", 3): "T3 anti-air",
    ("Titan (UEF T3 Heavy Assault Bot)", 12): "T3 strike (any)",
    ("Titan (UEF T3 Heavy Assault Bot)", 8): "T3 mobile strike",
    ("Mass Pump 3 (UEF T3 Mass Extractor)", 1): "T3 mass",
    ("EG 900 Fusion Reactor (UEF T3 Power Generator)", 1): "T3 power",
    ("QGW R-32 (UEF T3 Quantum Gateway)", 1): "T3 gateway",
}


def read(name):
    """Text of a world file. Reads bytes so that its line endings stay as they are."""
    return (WORLD / name).read_bytes().decode("utf-8")


def write(name, text):
    """Replaces a world file, without changing line endings."""
    (WORLD / name).write_bytes(text.encode("utf-8"))


def version():
    """Fingerprint of the world files, to notice when they change while the page is open."""
    h = hashlib.sha256()
    for name in ("data.py", "requirements.json", "missions.json"):
        h.update((WORLD / name).read_bytes())
    return h.hexdigest()


def assignments(src):
    """Top-level NAME = <expr> nodes of data.py, without importing it (it needs Archipelago)."""
    return {n.targets[0].id: n.value for n in ast.parse(src).body
            if isinstance(n, ast.Assign) and isinstance(n.targets[0], ast.Name)}


def classifications(nodes):
    """{item name: classification}, with the names in CLASSES. Others are kept as written in data.py."""
    by_source = {v: k for k, v in CLASSES.items()}
    node = nodes["DEFAULT_ITEM_CLASSIFICATIONS"]
    return {k.value: by_source.get(ast.unparse(v), ast.unparse(v)) for k, v in zip(node.keys, node.values)}


def load_groups(req, missions):
    """Turns the per-faction lists into shared groups: ([{name, units}], {map: {key: [group index]}})."""
    groups, index, needs = [], {}, {}

    def signature(units):
        """The units in a form that can be a dict key, to recognise a group that is already there."""
        return tuple(tuple(units.get(f, [])) for f in FACTIONS)

    def add(units, name=None):
        """Adds a group and returns its index. Numbers the name if it is taken."""
        units = {f: list(units.get(f, [])) for f in FACTIONS}
        taken = {g["name"] for g in groups}
        base = name or DEFAULT_NAMES.get((next(iter(units["UEF"]), None), len(units["UEF"]))) or "Unnamed group"
        name, n = base, 2
        while name in taken:
            name, n = f"{base} {n}", n + 1
        groups.append({"name": name, "units": units})
        return index.setdefault(signature(units), len(groups) - 1)

    # Start with the groups that are stored by name, then work out which ones each objective uses.
    for name, units in req.get("_groups", {}).items():
        add(units, name)
    named = {g["name"]: i for i, g in enumerate(groups)}
    for mission in missions:
        needs[mission["map"]] = {}
        for obj in mission["objectives"]:
            entry = req.get(mission["map"], {}).get(obj["key"], {})
            ids = [named.get(n) for n in entry.get("_groups", [])]
            # Trust the stored names only while they still match the unit lists (hand edits win).
            if "_groups" not in entry or None in ids or any(
                    [groups[i]["units"][f] for i in ids if groups[i]["units"][f]] != entry.get(f, []) for f in FACTIONS):
                # Rebuild them from the unit lists: the first list of every faction is one group, and so on.
                ids = []
                for i in range(max((len(entry.get(f, [])) for f in FACTIONS), default=0)):
                    units = {f: entry[f][i] for f in FACTIONS if i < len(entry.get(f, []))}
                    found = index.get(signature(units))
                    ids.append(add(units) if found is None else found)
            needs[mission["map"]][obj["key"]] = ids
    if "_groups" not in req:  # first run: show columns in DEFAULT_NAMES (tier) order
        rank = {n: i for i, n in enumerate(DEFAULT_NAMES.values())}
        order = sorted(range(len(groups)), key=lambda i: rank.get(groups[i]["name"], 99))
        new = {old: i for i, old in enumerate(order)}
        groups = [groups[i] for i in order]
        needs = {m: {k: [new[i] for i in ids] for k, ids in objs.items()} for m, objs in needs.items()}
    return groups, needs


def load():
    """Everything the page shows, read from the world files."""
    nodes = assignments(read("data.py"))
    literal = {k: ast.literal_eval(nodes[k]) for k in ("ITEM_NAME_TO_ID", "LEVELS", *DROP_SETS.values(),
                                                    *(table for table, _, _ in NEEDED.values()))}
    faction_of = {n: f for f in FACTIONS for n in ast.literal_eval(nodes[f"{f.lower()}_items"])}
    classes = classifications(nodes)
    missions = json.loads(read("missions.json"))["missions"]
    req = json.loads(read("requirements.json"))
    groups, needs = load_groups(req, missions)
    levels = {m: (name, number, tiers) for name, (number, m, tiers) in literal["LEVELS"].items()}
    return {
        "version": version(),
        "factions": FACTIONS,
        "classes": list(CLASSES),
        "items": [{"name": n, "id": i, "faction": faction_of.get(n, ""), "cls": classes[n]}
                  for n, i in literal["ITEM_NAME_TO_ID"].items()],
        "groups": groups,
        "missions": [{
            "map": m["map"],
            "level": levels[m["map"]][0], "number": levels[m["map"]][1], "tiers": levels[m["map"]][2],
            **{field: literal[table].get(m["map"]) for field, (table, _, _) in NEEDED.items()},
            "objectives": [{**o, "needs": needs[m["map"]][o["key"]],
                            "note": req.get(m["map"], {}).get(o["key"], {}).get("_note", ""),
                            "drops": next((d for d, name in DROP_SETS.items()
                                           if (m["map"], o["key"]) in literal[name]), "normal")}
                           for o in m["objectives"]],
        } for m in missions],
    }


def dump_requirements(req):
    """Same layout as the original file: one line per faction, so git diffs stay readable."""
    def line(v):
        """A value as JSON on one line."""
        return json.dumps(v, ensure_ascii=False)

    top = []
    for key, value in req.items():
        if not isinstance(value, dict):
            top.append(f" {line(key)}: {line(value)}")
            continue
        entries = []
        for k, entry in value.items():
            body = ",\n".join(f"   {line(a)}: {line(b)}" for a, b in entry.items())
            entries.append(f"  {line(k)}: {{\n{body}\n  }}")
        top.append(f" {line(key)}: {{\n" + ",\n".join(entries) + "\n }")
    return "{\n" + ",\n".join(top) + "\n}\n"


def new_requirements(data, old):
    """The contents of requirements.json after the page's edits. Raises ValueError on bad group names."""
    groups = data["groups"]
    names = [g["name"].strip() for g in groups]
    if len(set(names)) != len(names) or "" in names:
        raise ValueError("Every unit group needs its own name.")
    out = {"_comment": old.get("_comment", ""),
           "_groups": {n: {f: g["units"][f] for f in FACTIONS} for n, g in zip(names, groups)}}
    for mission in data["missions"]:
        out[mission["map"]] = {}
        for obj in mission["objectives"]:
            entry = dict(old.get(mission["map"], {}).get(obj["key"], {}))
            entry = {"_title": entry.get("_title", obj["title"])}
            if obj["note"].strip():
                entry["_note"] = obj["note"].strip()
            if obj["needs"]:
                entry["_groups"] = [names[i] for i in obj["needs"]]
            for f in FACTIONS:
                # An empty any-of list would break requirement_rule(), so it means "not needed".
                lists = [groups[i]["units"][f] for i in obj["needs"] if groups[i]["units"][f]]
                if lists:
                    entry[f] = lists
            out[mission["map"]][obj["key"]] = entry
    return out


def new_data_py(data, src):
    """The text of data.py after the page's edits. Only changes the lines it has to, so comments and
    everything else in the file stay as they are."""
    nodes = assignments(src)
    old = classifications(nodes)
    eol = "\r\n" if "\r\n" in src else "\n"
    lines = src.split(eol)

    # Item classifications: the table has one '    "name": classification,' line per item.
    table = nodes["DEFAULT_ITEM_CLASSIFICATIONS"]
    rows = range(table.lineno - 1, table.end_lineno)
    for item in data["items"]:
        if item["cls"] != old[item["name"]]:
            key = f"    {json.dumps(item['name'], ensure_ascii=False)}: "
            hits = [row for row in rows if lines[row].startswith(key)]
            if len(hits) != 1:
                raise ValueError(f"Could not update the classification of {item['name']} in data.py.")
            _, _, comment = lines[hits[0]].partition(",  #")
            lines[hits[0]] = f"{key}{CLASSES[item['cls']]}," + (f"  #{comment}" if comment else "")

    # The unit cap and efficiency tables, bottom one first and before the sets above them, so the line
    # numbers of the others stay right.
    for field in sorted(NEEDED, key=lambda f: -nodes[NEEDED[f][0]].lineno):
        lines = new_needed_table(data, nodes, lines, field)

    # The sets of objectives with special drops. Bottom set first, so the line numbers of the other one stay right.
    for drops, name in sorted(DROP_SETS.items(), key=lambda d: -nodes[d[1]].lineno):
        node = nodes[name]
        was = ast.literal_eval(node)
        now = {(m["map"], o["key"]): f'{m["level"]}: "{o["title"]}"'
               for m in data["missions"] for o in m["objectives"] if o["drops"] == drops}
        if set(now) != set(was):
            # Kept entries keep their line, and so their hand-written comment.
            kept = [l for l in lines[node.lineno:node.end_lineno - 1]
                    if not (m := re.match(r'\s*\("([^"]+)", "([^"]+)"\)', l)) or m.groups() in now]
            added = [f'    ("{m}", "{k}"),  # {label}' for (m, k), label in now.items() if (m, k) not in was]
            block = [f"{name} = {{", *kept, *added, "}"] if now else [f"{name} = set()"]
            lines[node.lineno - 1:node.end_lineno] = block
    return eol.join(lines)


def needed_values(data, field):
    """FAF map key -> the value the page gives the mission in this field, for missions that have one."""
    return {m["map"]: m[field] for m in data["missions"] if m[field] is not None}


def new_needed_table(data, nodes, lines, field):
    """data.py's lines with the field's table (e.g. UNIT_CAP_REQUIREMENTS) updated. Kept entries keep
    their line and comment, unless their value changed."""
    name = NEEDED[field][0]
    node = nodes[name]
    if node.lineno < max(nodes[n].lineno for n in DROP_SETS.values()):
        raise ValueError(f"{name} must come after the objective sets in data.py.")
    was = ast.literal_eval(node)
    now = needed_values(data, field)
    if now == was:
        return lines
    label = {m["map"]: m["level"] for m in data["missions"]}
    block = []
    for line in lines[node.lineno:node.end_lineno - 1]:
        m = re.match(r'\s*"([^"]+)":\s*(\d+)', line)
        if not m:
            block.append(line)  # a comment or blank line
        elif m.group(1) in now:
            key = m.group(1)
            block.append(line if now[key] == was[key] else f'    "{key}": {now[key]},  # {label.get(key, "")}')
    block += [f'    "{k}": {value},  # {label.get(k, "")}' for k, value in now.items() if k not in was]
    return lines[:node.lineno - 1] + ([f"{name} = {{", *block, "}"] if now else [f"{name} = {{}}"]) \
        + lines[node.end_lineno:]


def save(data):
    """Writes the page's edits to the world files. Raises ValueError, without saving, if they don't add up."""
    if data["version"] != version():
        raise ValueError("The world files changed on disk since this page loaded. Reload the page, then redo your edits.")
    # The generator only counts progression items, so anything an objective needs has to be one.
    classes = {i["name"]: i["cls"] for i in data["items"]}
    for mission in data["missions"]:
        for obj in mission["objectives"]:
            for i in obj["needs"]:
                for unit in sum(data["groups"][i]["units"].values(), []):
                    if not classes[unit].startswith("progression"):
                        raise ValueError(f"{unit} is required by an objective, so it must be progression.")
    for mission in data["missions"]:
        for field, (_, top, label) in NEEDED.items():
            value = mission[field]
            if value is not None and (type(value) is not int or not 0 <= value <= top):
                raise ValueError(f"{mission['level']}: the {label} must be empty or a whole number from 0 to {top}.")
    src = read("data.py")
    requirements = dump_requirements(new_requirements(data, json.loads(read("requirements.json"))))
    data_py = new_data_py(data, src)
    reparsed = assignments(data_py)  # never write a data.py that doesn't say what was asked for
    if classifications(reparsed) != classes:
        raise ValueError("data.py would not parse back to the same classifications; nothing was saved.")
    for field, (table, _, label) in NEEDED.items():
        if ast.literal_eval(reparsed[table]) != needed_values(data, field):
            raise ValueError(f"data.py would not parse back to the same {label} values; nothing was saved.")
    write("requirements.json", requirements)
    if data_py != src:
        write("data.py", data_py)


class Handler(BaseHTTPRequestHandler):
    """The web server behind the page: / is the page, /data the world files, /save writes them."""

    def reply(self, status, body, kind="application/json"):
        """Sends a response: bytes as they are, anything else as JSON."""
        raw = body if isinstance(body, bytes) else json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", f"{kind}; charset=utf-8")
        self.send_header("Content-Length", str(len(raw)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(raw)

    def local(self):
        """Only this machine's own page may talk to the server, not other sites open in the browser."""
        port = self.server.server_address[1]
        hosts = (f"127.0.0.1:{port}", f"localhost:{port}")
        origin = self.headers.get("Origin")
        return self.headers.get("Host") in hosts and (origin is None or origin in [f"http://{h}" for h in hosts])

    def do_GET(self):
        """Serves the page and its data."""
        if not self.local():
            return self.reply(403, {"error": "Local use only."})
        if self.path == "/":
            return self.reply(200, (TOOLS / "logic_editor.html").read_bytes(), "text/html")
        if self.path == "/data":
            return self.reply(200, load())
        self.reply(404, {"error": "Not found."})

    def do_POST(self):
        """Saves the page's edits and sends back the new state of the files, or what was wrong."""
        if not self.local() or self.path != "/save":
            return self.reply(403, {"error": "Local use only."})
        try:
            save(json.loads(self.rfile.read(int(self.headers["Content-Length"]))))
            self.reply(200, load())
        except (ValueError, KeyError, IndexError, OSError) as e:
            self.reply(400, {"error": str(e) if isinstance(e, (ValueError, OSError)) else f"Bad data: {e!r}"})

    def log_message(self, *args):
        """Keeps the console quiet; by default every request is printed."""


def main():
    """Starts the server, for this computer only, and opens the page in the browser."""
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8765)
    ap.add_argument("--no-browser", action="store_true")
    a = ap.parse_args()
    server = ThreadingHTTPServer(("127.0.0.1", a.port), Handler)
    url = f"http://127.0.0.1:{a.port}/"
    print(f"Logic editor: {url}  (Ctrl+C to stop)", flush=True)
    if not a.no_browser:
        webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
