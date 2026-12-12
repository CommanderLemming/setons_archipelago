"""Options players set in their YAML: difficulty, number of checks, factions and missions.

The docstring of each option class is shown to players, in the template YAML and on the website's
options page. Based on original work by Qsfff.
"""
from dataclasses import dataclass

from Options import Choice, OptionGroup, OptionList, PerGameCommonOptions, Range, StartInventoryPool, Toggle

# Names players can use in the "faction" option. data.FACTION_OPTION maps them to the names used in the logic.
factions = ["uef", "cybran", "aeon", "sera"]
class Difficulty(Range):
    """
    Campaign difficulty the missions are played on. Does not change which units the logic requires.
    1 = easy
    2 = medium
    3 = hard
    """

    display_name = "Difficulty"

    range_start = 1
    range_end = 3
    default = 2
 
class LocAmount(Range):
    """
    Number of checks each objective gives. The 6 missions have 67 objectives in total.
    1 leaves some units out of the seed, because there are fewer checks than units.
    2 is enough to fit every unit when playing one faction, or when level selection is "all".
    Playing each mission once with all 4 factions needs 6 to fit every unit of every faction.
    Spare checks are filled with "Nothing".
    """

    display_name = "Amount of Locations"

    range_start = 1
    range_end = 16
    default = 2
 
class RandFacs(Toggle):
    """
    If on, missions are played as the factions chosen in the "faction" option
    If off, every mission is played once as Cybran, and "faction" and "mapset" are ignored
    """
    display_name = "Randomised factions"
    default = True
   
class Faction(OptionList):
    """
    Factions to play as. Only used if randomised factions is on.
    Available options: uef, cybran, aeon, sera
    """
    display_name = "Faction"

    valid_keys = factions

    default = ["cybran"]
    
 
class Mapset(Choice):
    """
    Unique: each mission appears once, with a random faction from your "faction" list
    All: each mission appears once for every faction in your "faction" list
    """
    display_name = "Level selection"

    option_unique = 0
    option_all = 1

    default = option_unique


# The field names here are the option names in the YAML.
@dataclass
class SupComOptions(PerGameCommonOptions):
    difficulty: Difficulty
    locamount: LocAmount
    randfacs: RandFacs
    faction: Faction
    mapset: Mapset
    start_inventory_from_pool: StartInventoryPool  # like start_inventory, but takes the items out of the pool


# Headings the options are grouped under on the website.
option_groups = [
    OptionGroup(
        "Difficulty options",
        [Difficulty , LocAmount],
    ),
    OptionGroup(
        "Faction options",
        [RandFacs, Faction, Mapset],
    ),
]

# Ready-made settings players can pick on the website.
option_presets = {
    "basic": {
        "difficulty": 1,
        "locamount": 2,
        "randfacs": False,
        "mapset": Mapset.option_unique,
        "faction": ["cybran"],
    },
    "large": {
        "difficulty": 3,
        "locamount": 3,
        "randfacs": True,
        "mapset": Mapset.option_all,
        "faction": ["uef", "cybran", "aeon", "sera"],
    },
}
