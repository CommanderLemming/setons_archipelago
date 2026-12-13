"""How Supreme Commander appears on the Archipelago website: theme, option groups and presets.

There is no setup guide yet. To add one, put a Markdown file in a docs/ folder here and list a
Tutorial for it in SupComWebWorld.tutorials. Based on original work by Qsfff.
"""
from BaseClasses import Tutorial
from worlds.AutoWorld import WebWorld

from .options import option_groups, option_presets


class SupComWebWorld(WebWorld):
    """Settings the Archipelago website reads to build this game's pages."""
    game = "Supreme Commander"  # must match SupComWorld.game

    # Page background. Archipelago offers dirt, grass, grassFlowers, ice, jungle, ocean, partyTime and stone.
    theme = "ocean"

    # Both are defined in options.py.
    option_groups = option_groups
    options_presets = option_presets
