"""Packages world/supreme-commander into apworld-file/supreme_commander.apworld (stdlib only)."""
import json
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
SRC = REPO / "world" / "supreme-commander"
# Archipelago only finds the world if the file and the folder inside it have the same name.
NAME = "supreme_commander"
OUT = REPO / "apworld-file" / f"{NAME}.apworld"
# Version of Archipelago's package format (container_version in its worlds/Files.py).
CONTAINER_VERSION = 7

with zipfile.ZipFile(OUT, "w", zipfile.ZIP_DEFLATED) as z:
    for f in sorted(SRC.iterdir()):
        if f.name == "archipelago.json":
            manifest = json.loads(f.read_text(encoding="utf-8"))
            manifest["version"] = manifest["compatible_version"] = CONTAINER_VERSION
            z.writestr(f"{NAME}/{f.name}", json.dumps(manifest))
        elif f.is_file() and f.suffix in (".py", ".json"):
            z.write(f, f"{NAME}/{f.name}")
print(f"wrote {OUT}")
