-- SupComAP: Archipelago multiworld support for the FAF co-op campaign.
-- Based on original work by Qsfff.
-- FAF reads this file to list the mod in the lobby's Mods window.
name = "SupComAP (Archipelago)"
-- Identifies the mod to FAF. No two mods may share one.
uid = "ce168367-d45a-4012-ae74-9f4036555270"
version = 0.7
copyright = ""
description = "Archipelago randomizer: unit unlocks come from the multiworld and mission objectives send checks. Use with the SupComAP client. Solo co-op only."
-- Keep the trailing comma: FAF's mod list cuts names of 20+ characters at the first comma, or else
-- at the first space (which would leave just "Cmdr").
author = "Cmdr Lemming & Qsfff,"
icon = "/mods/SupComAP/mod_icon.png"
url = ""
-- Players switch it on themselves. It isn't UI only, because it has to run inside the game simulation.
selectable = true
enabled = true
exclusive = false
ui_only = false
-- Other mods this one needs, clashes with or must load around: none.
requires = { }
requiresNames = { }
conflicts = { }
before = { }
after = { }
