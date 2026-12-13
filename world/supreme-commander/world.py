"""The World class: what the Archipelago generator calls to build a Supreme Commander seed.

The work happens in data.py; this class connects it to the steps Archipelago expects.
Based on original work by Qsfff.
"""
from collections.abc import Mapping
from typing import Any

# Archipelago's own modules are imported absolutely, this world's files relatively.
from worlds.AutoWorld import World

from . import data, web_world
from . import options as SupCom_options  # renamed because World already has an "options" attribute


# Archipelago shows this docstring to players as the game's description.
class SupComWorld(World):
    """
    Supreme Commander: Forged Alliance is a real-time strategy game about building huge robot armies.
    Play the Supreme Commander 1 and Forged Alliance campaigns through FAF, with your units and commander upgrades shuffled into the multiworld.
    """
    # Mission grid as [column][row] of names like "Liberation (Cybran)" ("" = blank), filled in by data.makeEverything().
    THE_GRID = []

    # Must match archipelago.json, the client and players' YAMLs.
    game = "Supreme Commander"

    # How the game looks on the Archipelago website, and the options players can set.
    web = web_world.SupComWebWorld()
    options_dataclass = SupCom_options.SupComOptions
    options: SupCom_options.SupComOptions  # type annotation only; Archipelago fills in the player's choices

    # Every item and location that can exist, whatever the options. The client uses the same ids.
    location_name_to_id = data.LOCATION_NAME_TO_ID
    item_name_to_id = data.ITEM_NAME_TO_ID

    # Archipelago calls create_regions, create_items and set_rules in that order. The item pool depends
    # on which missions were picked, so makeEverything() does all three jobs in the first step.
    def create_regions(self) -> None:
        """Builds the whole seed, not just the regions (see above)."""
        data.makeEverything(self)

    def set_rules(self) -> None:
        """Nothing to do: data.makeEverything() already set the rules."""

    def create_items(self) -> None:
        """Nothing to do: data.makeEverything() already filled the item pool."""

    def create_item(self, name: str) -> data.SupComItem:
        """Creates one item by name. Archipelago also calls this, e.g. for start_inventory."""
        return data.create_item_with_correct_classification(self, name)

    def get_filler_item_name(self) -> str:
        """Item Archipelago uses when it needs an extra filler, e.g. to replace start_inventory_from_pool items."""
        return self.random.choice(data.filler_items)

    def fill_slot_data(self) -> Mapping[str, Any]:
        """Data sent to the client when it connects (ReadSlotData in client/MainWindow.Connection.cs):
        the chosen options, plus the mission grid it draws on the Mission Select tab."""
        DictToReturn = self.options.as_dict("difficulty", "sc1_campaigns", "sc1_missions", "fa_missions", "faction",
                                            "sc1_play_as", "fa_play_as", "seraphim_missions")
        DictToReturn["GRID"] = self.THE_GRID
        return DictToReturn
