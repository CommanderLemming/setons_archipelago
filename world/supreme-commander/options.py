"""Options players set in their YAML: difficulty, campaigns, number of missions, factions, unit cap,
resource efficiency, combat upgrades and where rewards go.

The docstring of each option class is shown to players, in the template YAML and on the website's
options page. Based on original work by Qsfff.
"""
from dataclasses import dataclass

from Options import Choice, DefaultOnToggle, OptionGroup, OptionList, PerGameCommonOptions, Range, StartInventoryPool

# Names players can use in the "faction" option. data.FACTION_OPTION maps them to the names used in the logic.
factions = ["uef", "cybran", "aeon", "sera"]
# Names players can use in the "sc1_campaigns" option; the keys of data.SC1_CAMPAIGNS.
campaigns = ["cybran", "uef", "aeon"]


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


class Sc1Campaigns(OptionList):
    """
    Campaigns the Supreme Commander 1 missions are picked from. Each has 6 missions.
    If sc1_play_as is canon_faction, campaigns of factions that aren't in your "faction" list are left out.
    Available options: cybran, uef, aeon
    """
    display_name = "Supreme Commander 1 campaigns"

    valid_keys = campaigns

    default = campaigns


class Sc1Missions(Range):
    """
    Number of Supreme Commander 1 missions. 0 = none.
    They always range from easy to hard: 3 missions gives an early, a middle and a late one.
    Each campaign in sc1_campaigns has 6 missions. Asking for more than you can get gives you all of them,
    and how many you can get depends on sc1_play_as:
    Canon Faction: 6 per campaign whose faction is in your "faction" list (plus up to 6 Seraphim extras)
    Random Faction Per Mission: 6 per campaign, as each mission is used once (3 campaigns = 18 at most)
    Random Combos: 6 per campaign for each faction in your "faction" list (3 campaigns, 4 factions = 72)
    Every Faction: 6 per campaign, then each one is played once per faction, so the total is this number
    times the factions in your "faction" list
    """
    display_name = "Supreme Commander 1 missions"

    range_start = 0
    range_end = 72
    default = 18


class FaMissions(Range):
    """
    Number of Forged Alliance missions. 0 = none.
    These are harder than any Supreme Commander 1 mission, so most are near the end. If there are any,
    the goal is to beat Overlord. There are 6 Forged Alliance missions. Asking for more than you can get
    gives you all of them, and how many you can get depends on fa_play_as:
    Random Faction Per Mission: 6, as each mission is used once
    Random Combos: 6 for each faction in your "faction" list (4 factions = 24); with single_overlord on,
    5 for each faction plus one Overlord (4 factions = 21)
    Every Faction: 6, then each one is played once per faction, so the total is this number times
    the factions in your "faction" list (with single_overlord on, Overlord is only played once)
    With no Supreme Commander 1 missions you need units from the very start, so generation can fail unless
    you add some to start_inventory.
    """
    display_name = "Forged Alliance missions"

    range_start = 0
    range_end = 24
    default = 6


class Faction(OptionList):
    """
    Factions to play as.
    If sc1_play_as is canon_faction, this also limits the Supreme Commander 1 missions to the campaigns of
    these factions: only uef gives only UEF campaign missions. sera has no campaign, so it adds extra
    missions instead (see seraphim_missions).
    Available options: uef, cybran, aeon, sera
    """
    display_name = "Faction"

    valid_keys = factions

    default = ["uef", "cybran", "aeon"]


class Sc1PlayAs(Choice):
    """
    Which faction you play as in Supreme Commander 1 missions.
    Canon Faction: each mission once, as its original faction (UEF in the UEF campaign). Only missions of
    the factions in your "faction" list are used
    Random Faction Per Mission: each mission once. Every mission rolls its own faction from your "faction" list,
    so one seed can mix several factions
    Random Combos: a random mix of missions and factions. A mission can come back as another faction, or not show up
    Every Faction: each mission once for every faction in your "faction" list, so 3 missions and 2 factions gives 6
    """
    display_name = "Supreme Commander 1: play as"

    option_canon_faction = 0
    option_random_faction_per_mission = 1
    option_random_combos = 2
    option_every_faction = 3

    default = option_canon_faction


class FaPlayAs(Choice):
    """
    Which faction you play as in Forged Alliance missions.
    Random Faction Per Mission: each mission once. Every mission rolls its own faction from your "faction" list,
    so one seed can mix several factions
    Random Combos: a random mix of missions and factions. A mission can come back as another faction, or not show up
    Every Faction: each mission once for every faction in your "faction" list, so 3 missions and 2 factions gives 6
    """
    display_name = "Forged Alliance: play as"

    option_random_faction_per_mission = 1
    option_random_combos = 2
    option_every_faction = 3

    default = option_random_faction_per_mission


class SingleOverlord(DefaultOnToggle):
    """
    Overlord shows up only once on the grid, as the goal, even with fa_play_as every_faction or random_combos.
    Off: those modes can add more Overlords as other factions, and only the one in the goal corner is the goal.
    No effect with random_faction_per_mission (Overlord is already there once) or with fa_missions 0.
    """
    display_name = "Single Overlord"


class SeraphimMissions(Choice):
    """
    Seraphim has no campaign of its own. If sc1_play_as is canon_faction and "faction" includes sera, you get
    up to 6 extra missions as Seraphim, but never more than sc1_missions. This picks where they come from.
    Any Campaign: a mix from your sc1_campaigns
    Cybran, Uef, Aeon: that campaign, even if it isn't in sc1_campaigns
    """
    display_name = "Seraphim missions"

    # Not called "random": Archipelago reserves that for picking one of the values at random.
    option_any_campaign = 0
    option_cybran = 1
    option_uef = 2
    option_aeon = 3

    default = option_any_campaign


class StartingUnitCap(Range):
    """
    Unit cap you start with. The mission scripts' own unit caps are ignored: yours comes from the multiworld.
    The pool has enough "Progressive Unit Cap" items to raise it to 1000, each adding 100 (the last one only
    adds what is left). Later missions need more of them: 200 for each campaign's first mission, then 300,
    400, 600, 800 and 1000 for its sixth. 10 "Unit Cap +50" filler items can take it past 1000.
    If your first mission needs more than this, you get enough "Progressive Unit Cap" at the start.
    """
    display_name = "Starting unit cap"

    range_start = 100
    range_end = 1000
    default = 300


class StartingResourceEfficiency(Range):
    """
    Mass and energy production you start with, in percent of normal. It applies to all your units'
    production (extractors, generators, fabricators, commanders), not to reclaim or build costs.
    The pool has enough "Progressive Resource Efficiency" items to raise it to 100, each adding 5 (the last
    one only adds what is left). Each campaign's third and fourth missions need 90, its fifth and sixth
    and all Forged Alliance missions need 100. 10 "Resource Efficiency +10%" filler items can take it past 100.
    If your first mission needs more than this, you get enough "Progressive Resource Efficiency" at the start.
    """
    display_name = "Starting resource efficiency"

    range_start = 50
    range_end = 100
    default = 80


class CombatUpgradesPerTier(Range):
    """
    Copies of each combat upgrade item in the pool. Each copy makes your units and structures of one tier
    stronger, in every mission. Copies add up, and 0 leaves them all out.
    With split_rewards off, each tier has one "Combat Upgrade" that raises max health, health regen and
    weapon damage together. With split_rewards on, these come as separate "Health", "Regen" and "Damage"
    upgrades instead (e.g. "T2 Health Upgrade"), so side objectives have more to give.
    Per copy, for health and damage, then regen:
    "T1 & ACU": Tech 1 and your commander, +150%, +1% of base max health per second.
    "T2": Tech 2, +50%, +0.5%.
    "T3": Tech 3 and support commanders, +25%, +0.25%.
    "Experimental": experimentals, +20%, +0.2%.
    Shields aren't affected. Range, vision, rate of fire, mobility and build rate have their own options.
    """
    display_name = "Combat upgrades per tier"

    range_start = 0
    range_end = 10
    default = 3


class UpgradeCopies(Range):
    """Base for the per-type upgrade options below: copies in the pool, 0 to 10, default 3."""
    range_start = 0
    range_end = 10
    default = 3


class RangeUpgradesPerTier(UpgradeCopies):
    """
    Copies of each tier's "Range Upgrade" in the pool ("T1 & ACU", "T2", "T3", "Experimental"), so 3 gives
    12 items. Each copy adds 10% weapon range to your units and structures of that tier. 0 leaves them out.
    Commanders and support commanders don't get it, because their gun upgrades set range directly.
    """
    display_name = "Range upgrades per tier"


class VisionUpgradesPerTier(UpgradeCopies):
    """
    Copies of each tier's "Vision Upgrade" in the pool ("T1 & ACU", "T2", "T3", "Experimental"), so 3 gives
    12 items. Each copy adds 20% vision radius to your units and structures of that tier. 0 leaves them out.
    """
    display_name = "Vision upgrades per tier"


class RateOfFireUpgradesPerTier(UpgradeCopies):
    """
    Copies of each tier's "Rate of Fire Upgrade" in the pool ("T1 & ACU", "T2", "T3", "Experimental"), so 3
    gives 12 items. Each copy adds 20% fire rate to your units and structures of that tier. 0 leaves them out.
    Commanders and support commanders don't get it, because their gun upgrades set fire rate directly.
    """
    display_name = "Rate of fire upgrades per tier"


class MobilityUpgradesPerTier(UpgradeCopies):
    """
    Copies of each tier's "Mobility Upgrade" in the pool ("T1 & ACU", "T2", "T3", "Experimental"), so 3 gives
    12 items. Each copy adds 10% speed, acceleration and turning to your units of that tier. 0 leaves them out.
    """
    display_name = "Mobility upgrades per tier"


class BuildRateUpgrades(UpgradeCopies):
    """
    Copies of "Build Rate Upgrade" in the pool. It isn't per tier: each copy adds 20% build rate to all your
    engineers, factories and commanders, which also speeds up repair, reclaim and capture. 0 leaves them out.
    """
    display_name = "Build rate upgrades"


class SplitRewards(DefaultOnToggle):
    """
    Main objectives give units, side objectives give buffs.
    Main: primary objectives and "Mission Complete". They give your units, buildings and upgrades.
    Side: secondary, bonus and hidden objectives. They give the combat upgrades, split into separate
    health, regen and damage pieces (see combat_upgrades_per_tier), the range, vision, rate of fire,
    mobility and build rate upgrades (see their options), "Unit Cap +50" and "Resource Efficiency +10%".
    If you have more Supreme Commander 1 missions than Forged Alliance ones, every objective of a Forged
    Alliance mission counts as side, primaries and "Mission Complete" included.
    "Progressive Unit Cap", "Progressive Resource Efficiency" and "Storage Boost" can be anywhere.
    This only places your own items: other players' items can still be on any objective.
    """
    display_name = "Split rewards"


class StartingUnits(StartInventoryPool):
    """
    Items you start with, taken out of the item pool. Names must match exactly.
    By default these are the Tech 1 bomber, tank, attack boat and submarine of every faction, which the
    first mission of each Supreme Commander 1 campaign needs early on. Set it to {} to start with nothing.
    """
    default = {
        "Scorcher (UEF T1 Attack Bomber)": 1,
        "MA12 Striker (UEF T1 Medium Tank)": 1,
        "Thunderhead Class (UEF T1 Frigate)": 1,
        "Tigershark (UEF T1 Attack Submarine)": 1,
        "Zeus (Cybran T1 Attack Bomber)": 1,
        "Mantis (Cybran T1 Assault Bot)": 1,
        "Trident Class (Cybran T1 Frigate)": 1,
        "Sliver (Cybran T1 Attack Submarine)": 1,
        "Shimmer (Aeon T1 Attack Bomber)": 1,
        "Aurora (Aeon T1 Light Tank)": 1,
        "Shard (Aeon T1 Air Attack Boat)": 1,
        "Sylph (Aeon T1 Attack Submarine)": 1,
        "Sinnve (Seraphim T1 Attack Bomber)": 1,
        "Thaam (Seraphim T1 Medium Tank)": 1,
        "Hau-esel (Seraphim T1 Frigate)": 1,
        "Sou-istle (Seraphim T1 Attack Submarine)": 1,
    }


# The field names here are the option names in the YAML.
@dataclass
class SupComOptions(PerGameCommonOptions):
    """All options of this game. Archipelago adds the ones every game has, like exclude_locations."""
    difficulty: Difficulty
    sc1_campaigns: Sc1Campaigns
    sc1_missions: Sc1Missions
    fa_missions: FaMissions
    faction: Faction
    sc1_play_as: Sc1PlayAs
    fa_play_as: FaPlayAs
    single_overlord: SingleOverlord
    seraphim_missions: SeraphimMissions
    starting_unit_cap: StartingUnitCap
    starting_resource_efficiency: StartingResourceEfficiency
    combat_upgrades_per_tier: CombatUpgradesPerTier
    range_upgrades_per_tier: RangeUpgradesPerTier
    vision_upgrades_per_tier: VisionUpgradesPerTier
    rate_of_fire_upgrades_per_tier: RateOfFireUpgradesPerTier
    mobility_upgrades_per_tier: MobilityUpgradesPerTier
    build_rate_upgrades: BuildRateUpgrades
    split_rewards: SplitRewards
    start_inventory_from_pool: StartingUnits  # like start_inventory, but takes the items out of the pool


# Headings the options are grouped under on the website.
option_groups = [
    OptionGroup(
        "Mission options",
        [Difficulty, Sc1Campaigns, Sc1Missions, FaMissions],
    ),
    OptionGroup(
        "Faction options",
        [Faction, Sc1PlayAs, FaPlayAs, SingleOverlord, SeraphimMissions],
    ),
    OptionGroup(
        "Unit cap, economy and combat",
        [StartingUnitCap, StartingResourceEfficiency, CombatUpgradesPerTier, RangeUpgradesPerTier,
         VisionUpgradesPerTier, RateOfFireUpgradesPerTier, MobilityUpgradesPerTier, BuildRateUpgrades,
         SplitRewards],
    ),
]

# Ready-made settings players can pick on the website.
option_presets = {
    "short": {
        "difficulty": 1,
        "sc1_missions": 3,
        "fa_missions": 3,
        "faction": ["uef"],
        "sc1_play_as": "random_faction_per_mission",
        "fa_play_as": "random_faction_per_mission",
    },
    "cybran campaign": {
        "sc1_campaigns": ["cybran"],
        "sc1_missions": 6,
        "fa_missions": 0,
        "faction": ["cybran"],
        "sc1_play_as": "canon_faction",
    },
    "everything": {
        "difficulty": 3,
        "sc1_missions": 72,
        "fa_missions": 24,
        "faction": ["uef", "cybran", "aeon", "sera"],
        "sc1_play_as": "every_faction",
        "fa_play_as": "every_faction",
    },
}
