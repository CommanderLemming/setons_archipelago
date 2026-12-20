"""The World class: what the Archipelago generator calls to build a Supreme Commander seed.

The work happens in data.py; this class connects it to the steps Archipelago expects.
Based on original work by Qsfff.
"""
from collections.abc import Mapping
from typing import Any

# Archipelago's own modules are imported absolutely, this world's files relatively.
from BaseClasses import Item, Location
from worlds.AutoWorld import World

from . import data, web_world
from . import options as SupCom_options  # renamed because World already has an "options" attribute


# Archipelago shows this docstring to players as the game's description.
class SupComWorld(World):
    """
    Supreme Commander: Forged Alliance is a real-time strategy game about building huge robot armies.
    Play the Supreme Commander 1 and Forged Alliance campaigns through FAF, with your units and commander upgrades shuffled into the multiworld.
    """
    # Must match archipelago.json, the client and players' YAMLs.
    game = "Supreme Commander"

    # How the game looks on the Archipelago website, and the options players can set.
    web = web_world.SupComWebWorld()
    options_dataclass = SupCom_options.SupComOptions
    options: SupCom_options.SupComOptions  # type annotation only; Archipelago fills in the player's choices

    # Every item and location that can exist, whatever the options. The client uses the same ids.
    location_name_to_id = data.LOCATION_NAME_TO_ID
    item_name_to_id = data.ITEM_NAME_TO_ID

    # What this player's seed looks like, decided in generate_early() and used by every later step.
    plan: data.SeedPlan

    # Archipelago calls the next four methods in this order.
    def generate_early(self) -> None:
        """Decides everything the other steps need to know: missions, grid, drops and units."""
        self.plan = data.plan_seed(self)

    def create_regions(self) -> None:
        """Creates the missions and objectives, and connects them."""
        data.create_regions(self, self.plan)

    def create_items(self) -> None:
        """Puts one item per location in the item pool."""
        data.fill_item_pool(self, self.plan)

    def set_rules(self) -> None:
        """Sets the units each objective needs, and the goal."""
        data.set_rules(self, self.plan)

    def fill_hook(self, progitempool: list[Item], usefulitempool: list[Item], filleritempool: list[Item],
                  fill_locations: list[Location]) -> None:
        """With split_rewards on, units can only go to main objectives and buffs to side ones, but storage
        boosts can go to either. Archipelago places filler from the end of the list, so moving this player's
        storage boosts to the front places them last, in whatever drops the units and buffs leave."""
        if self.options.split_rewards:
            filleritempool.sort(key=lambda item: not (item.player == self.player and item.name == data.STORAGE_ITEM))

    def create_item(self, name: str) -> data.SupComItem:
        """Creates one item by name. Archipelago also calls this, e.g. for start_inventory."""
        return data.create_item_with_correct_classification(self, name)

    def get_filler_item_name(self) -> str:
        """Item Archipelago uses when it needs an extra filler, e.g. to replace start_inventory_from_pool items."""
        return self.random.choice(data.filler_items)

    def fill_slot_data(self) -> Mapping[str, Any]:
        """Data sent to the client when it connects (ReadSlotData in client/MainWindow.Connection.cs):
        the chosen options, plus the mission grid and the filler-only objectives it shows on the Mission Select tab."""
        DictToReturn = self.options.as_dict("difficulty", "sc1_campaigns", "sc1_missions", "fa_missions", "faction",
                                            "sc1_play_as", "fa_play_as", "single_overlord", "seraphim_missions",
                                            "starting_unit_cap", "starting_resource_efficiency",
                                            "combat_upgrades_per_tier", "range_upgrades_per_tier",
                                            "vision_upgrades_per_tier", "rate_of_fire_upgrades_per_tier",
                                            "mobility_upgrades_per_tier", "build_rate_upgrades", "split_rewards")
        # Grid as [column][row] of names like "Liberation (Cybran)"; "" = blank.
        DictToReturn["GRID"] = [[data.level_label(*cell) if cell else "" for cell in column]
                                for column in self.plan.grid]
        # Mission name as in GRID -> keys of its objectives that only give filler, e.g. ["M1B1", "M6B1"].
        filler_only: dict[str, list[str]] = {}
        for level, fac, key in sorted(self.plan.filler_only):
            filler_only.setdefault(data.level_label(level, fac), []).append(key)
        DictToReturn["FILLER_ONLY"] = filler_only
        return DictToReturn
