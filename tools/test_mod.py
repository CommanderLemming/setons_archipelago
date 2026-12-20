"""Offline tests for the SupComAP FAF mod (mod/SupComAP), run in stock Lua 5.1 via lupa.

FA's engine isn't available here, so this fakes the few engine and FAF functions the mod's hooks
touch, appends each hook to a stand-in for the game file it hooks (as the engine does), and
checks the behaviour. It catches syntax errors and logic slips; the real check is still a game.

  pip install lupa
  python tools/test_mod.py
"""
from pathlib import Path

from lupa import lua51

MOD = Path(__file__).resolve().parent.parent / "mod" / "SupComAP"

# Lua code run first in every test: stand-ins for the game's functions and data. Waiting and threads are
# skipped, and anything logged or shown on screen is kept in a table for the tests to look at.
PRELUDE = r"""
LOGS = {}
function LOG(s) table.insert(LOGS, s) end
function WARN(s) table.insert(LOGS, 'WARN ' .. s) end
function SPEW() end
function WaitTicks() end
function WaitSeconds() end
function ForkThread(fn, ...) fn(...) end
SHOWN = {}   -- on-screen text
COLORS = {}  -- and the color of each line
function PrintText(text, size, color, duration, location) table.insert(SHOWN, text) table.insert(COLORS, color) end

-- Category stand-in: a set of blueprint ids; `+` is union.
local CatMT = {}
CatMT.__add = function(a, b)
    local ids = {}
    for k in pairs(a.ids) do ids[k] = true end
    for k in pairs(b.ids) do ids[k] = true end
    return setmetatable({ ids = ids }, CatMT)
end
local function cat(...)
    local ids = {}
    for _, id in ipairs({...}) do ids[id] = true end
    return setmetatable({ ids = ids }, CatMT)
end
categories = { ALLUNITS = cat('ALL') }
for _, id in ipairs({ 'urb1103', 'ueb1103', 'uab1103', 'xsb1103', 'url0001', 'uel0001', 'ual0001',
                      'xsl0001', 'url0301', 'uel0301', 'uaa0102', 'urb0101', 'ueb0101', 'uel0201', 'url0107',
                      'uas0102', 'ues0103', 'urs0103', 'UEF', 'CYBRAN', 'AEON', 'SERAPHIM', 'ENGINEER' }) do
    categories[id] = cat(id)
end

__blueprints = {
    uel0301 = { Enhancements = { Shield = {}, ResourceAllocation = {} } },
}

FILES = {}   -- virtual file system: path -> source
function DiskGetFileInfo(path) return FILES[path] ~= nil end
function doscript(path, env)
    local chunk = assert(loadstring(assert(FILES[path], 'no file ' .. path), path))
    if env then setfenv(chunk, env) end
    chunk()
end
local modules = {}
function import(path)
    path = string.lower(path)
    if modules[path] then return modules[path] end
    local env = setmetatable({}, { __index = _G })
    modules[path] = env
    doscript(path, env)
    return env
end
function reset_modules() modules = {} end

ArmyBrains = { { Name = 'Player1' }, { Name = 'UEF' } }
UNITCAPS = { 500, 500 }  -- army number -> unit cap
function GetArmyUnitCap(army) return UNITCAPS[army] end
function SetArmyUnitCap(army, cap) UNITCAPS[army] = cap end
STORAGE = {}  -- 'Army Mass' / 'Army Energy' -> extra storage given with brain:GiveStorage
for _, b in ipairs(ArmyBrains) do
    function b:GiveStorage(kind, amount)
        local key = self.Name .. ' ' .. kind
        STORAGE[key] = (STORAGE[key] or 0) + amount
    end
end
-- Buffs: BuffBlueprint registers a definition, and the stand-in for /lua/sim/buff.lua records the
-- buff on the unit (REPLACE: a unit has one buff of each type).
Buffs = {}
function BuffBlueprint(def) Buffs[def.Name] = def return def.Name end
UNITS = { {}, {} }  -- army number -> its units
function make_unit(army, complete)
    local unit = { Army = army, BuffsOf = {}, complete = complete or 1 }
    function unit:GetArmy() return self.Army end
    function unit:GetFractionComplete() return self.complete end
    table.insert(UNITS[army], unit)
    return unit
end
for i, b in ipairs(ArmyBrains) do
    function b:GetListOfUnits(cats, needIdle) return UNITS[i] end
end
function GetArmyBrain(name) for i, b in ipairs(ArmyBrains) do if b.Name == name then return { GetArmyIndex = function() return i end } end end end
ScenarioInfo = { Options = { ScenarioFile = '/maps/scca_coop_r01.v0020/scca_coop_r01_scenario.lua', Difficulty = 1 },
                 HumanPlayers = { Player1 = 1 } }
"""

# Stand-ins for the game files the mod hooks: each records what reaches the "real" function.
BASE_SF = r"""
CALLS = {}
local function rec(...) table.insert(CALLS, {...}) end
function AddRestriction(army, cats) rec('add', army, cats) end
function RemoveRestriction(army, cats, silent) rec('remove', army, cats) end
function RestrictEnhancements(list) rec('enh', list) end
function PlayUnlockDialogue() rec('dialogue') end
function EndOperation(success) rec('end', success) end
function SpawnCommander(brain, unit, effect, name, pause, death, enh) rec('spawn', brain, unit, enh) end
function RefreshRestrictions(army) rec('refresh', army) end
function GetLeaderAndLocalFactions() return 'lobby', 'lobby' end
function SetSharedUnitCap(number) rec('cap', number) SetArmyUnitCap(1, number) end
"""
BASE_OBJECTIVES = r"""
function AddObjective(objType, complete, title)
    local obj = { Title = title, cbs = {} }
    function obj:AddResultCallback(cb) table.insert(self.cbs, cb) end
    function obj:Finish(ok) for _, cb in ipairs(self.cbs) do cb(ok) end end
    return obj
end
"""
BASE_BUFF = r"""
function ApplyBuff(unit, name)
    local def = Buffs[name]
    unit.BuffsOf[def.BuffType] = def
end
"""
BASE_UNIT = r"""
function ClassUnit(base) return function(t) return setmetatable(t, { __index = base }) end end
Unit = { OnStopBeingBuilt = function(self, builder, layer) self.built = true end }
"""
BASE_INIT = "function SetupSession() end\nfunction BeginSessionMapSetup() end\n"
BASE_ENV = "function OnPopulate() end\nfunction OnStart() end\n"


def read(rel):
    """Text of one of the mod's files."""
    return (MOD / rel).read_text(encoding="utf-8")


def fresh(state):
    """A new game with the mod installed. state is the text of ap_state.lua; None = there is no such file."""
    lua = lua51.LuaRuntime(unpack_returned_tuples=True)
    lua.execute(PRELUDE)
    files = lua.globals().FILES
    for p in (MOD / "lua" / "ap").glob("*.lua"):
        files["/mods/supcomap/lua/ap/" + p.name.lower()] = p.read_text(encoding="utf-8")
    files["/lua/scenarioframework.lua"] = BASE_SF + read("hook/lua/ScenarioFramework.lua")
    files["/lua/simobjectives.lua"] = BASE_OBJECTIVES + read("hook/lua/SimObjectives.lua")
    files["/lua/scenarioenvironment.lua"] = BASE_ENV + read("hook/lua/scenarioEnvironment.lua")
    files["/lua/sim/buff.lua"] = BASE_BUFF
    files["/lua/sim/unit.lua"] = BASE_UNIT + read("hook/lua/sim/Unit.lua")
    if state is not None:
        files["/mods/supcomap/ap_state.lua"] = state
    return lua


def logs(lua):
    """Lines written to the game log so far."""
    return list(lua.globals().LOGS.values())


def shown(lua):
    """Lines shown on screen so far."""
    return list(lua.globals().SHOWN.values())


def calls(lua):
    """Calls that reached the game's own functions, as [name, arguments...] (see BASE_SF)."""
    sf = lua.eval("import('/lua/scenarioframework.lua')")
    return [list(c.values()) for c in sf.CALLS.values()]


# An ap_state.lua like the client writes. Fill in the faction number with STATE % faction.
STATE = """State = { Seed = 'S-1', Map = 'scca_coop_r01', Faction = %d, Difficulty = 3, Seq = 1,
  Units = { 'uaa0102' }, Enhancements = { 'Shield' } }"""


def test_syntax():
    """Every Lua file of the mod parses."""
    lua = lua51.LuaRuntime()
    for p in MOD.rglob("*.lua"):
        if p.name == "ap_state.lua":
            continue
        ok = lua.eval("function(src, name) local f, err = loadstring(src, name); return err end")(
            p.read_text(encoding="utf-8"), str(p.relative_to(MOD)))
        assert ok is None, ok


def test_inactive_without_state():
    """Without a file from the client, the map script's calls go through as normal."""
    lua = fresh(None)
    sf = lua.eval("import('/lua/scenarioframework.lua')")
    sf.AddRestriction(1, lua.eval("categories.ALLUNITS"))
    assert calls(lua)[0][0] == "add", "without a state file the game must be untouched"


def test_restrictions_and_blocking():
    """The mod sets the player's restrictions, and the map script can then only change other armies'."""
    lua = fresh(STATE % 1)
    sf = lua.eval("import('/lua/scenarioframework.lua')")
    lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')").Apply()
    kinds = [c[0] for c in calls(lua)]
    # No "refresh": it would lock HQ factories that are still under construction.
    assert kinds == ["add", "remove", "enh"], kinds
    removed = calls(lua)[1][2]
    assert removed.ids["uaa0102"] and removed.ids["urb0101"], "received + basic units are allowed"
    n = len(calls(lua))
    sf.RemoveRestriction(1, lua.eval("categories.urb1103"))     # map script, human army: ignored
    sf.RemoveRestriction(2, lua.eval("categories.urb1103"))     # map script, enemy army: passes
    sf.RestrictEnhancements(lua.table())                         # map script: ignored
    sf.PlayUnlockDialogue()                                      # ignored
    assert [c[0] for c in calls(lua)[n:]] == ["remove"], calls(lua)[n:]
    assert calls(lua)[n][1] == 2


def on_map(map_key, faction):
    """A game on this map, prepared by the client with this faction (0 UEF, 1 Cybran, 2 Aeon, 3 Seraphim)."""
    lua = fresh((STATE % faction).replace("scca_coop_r01", map_key))
    lua.globals().ScenarioInfo.Options.ScenarioFile = f"/maps/{map_key}.v0030/{map_key}_scenario.lua"
    return lua


def test_remap_uses_the_missions_own_faction():
    """Scripts' unit ids also match the player's faction, but only ids of the faction the campaign is for."""
    env = on_map("scca_coop_e01", 1).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.uel0201.ids.keys()) == {"uel0201", "url0107"}, "Striker also matches Mantis"
    assert set(env.categories.urb1103.ids.keys()) == {"urb1103"}, "the Cybran enemy's ids are unchanged"
    env = on_map("scca_coop_a01", 0).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.uas0102.ids.keys()) == {"uas0102", "ues0103"}, "attack boat also matches a frigate"
    env = on_map("scca_coop_a01", 2).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.uab1103.ids.keys()) == {"uab1103"}, "own faction needs no remap"



def test_remap_own_faction_category():
    """The mission's own faction name also matches the player's faction (Snow Blind's station trigger is
    categories.UEF * categories.ENGINEER); other factions' names and other category names are unchanged."""
    env = on_map("scca_coop_e02", 1).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.UEF.ids.keys()) == {"UEF", "CYBRAN"}
    assert set(env.categories.AEON.ids.keys()) == {"AEON"}, "the Aeon enemy is unchanged"
    assert set(env.categories.ENGINEER.ids.keys()) == {"ENGINEER"}
    env = on_map("scca_coop_e02", 3).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.UEF.ids.keys()) == {"UEF", "SERAPHIM"}
    env = on_map("scca_coop_r06", 2).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.CYBRAN.ids.keys()) == {"CYBRAN", "AEON"}, "R06's gate trigger finds the ACU"
    assert set(env.categories.UEF.ids.keys()) == {"UEF"}
    env = on_map("scca_coop_e02", 0).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.UEF.ids.keys()) == {"UEF"}, "own faction needs no remap"
    env = on_map("x1ca_coop_001", 1).eval("import('/lua/scenarioenvironment.lua')")
    assert set(env.categories.AEON.ids.keys()) == {"AEON"}, "Forged Alliance missions are left alone"

def test_uef_mission_swaps_starting_units():
    """Starting units become the player's faction; civilian units (the truck) stay as they are."""
    lua = on_map("scca_coop_e05", 3)
    lua.execute("""Scenario = { Armies = { Player1 = { Units = { Units = {
        Commander = { type = 'uel0001' }, Shield = { type = 'UEB4301' }, Truck = { type = 'uec0001' } } } } } }""")
    assert lua.eval("import('/mods/supcomap/lua/ap/core.lua')").SwapPlayerSaveUnits() == 2
    units = lua.globals().Scenario.Armies.Player1.Units.Units
    assert (units.Commander.type, units.Shield.type, units.Truck.type) == ("xsl0001", "xsb4301", "uec0001")


def test_forged_alliance():
    """Forged Alliance missions: only the commander is swapped, and the script is told the faction."""
    for faction, commander, told in ((0, "uel0001", "uef"), (2, "ual0001", "aeon"), (3, "xsl0001", "aeon")):
        lua = on_map("x1ca_coop_005", faction)
        lua.execute("""Scenario = { Armies = { Player1 = { Units = { Units = {
            UEFPlayer = { type = 'uel0001' }, CybranPlayer = { type = 'url0001' }, AeonPlayer = { type = 'ual0001' },
            Rescued_sCDR = { type = 'ual0301' } } } } } }""")
        assert lua.eval("import('/mods/supcomap/lua/ap/core.lua')").SwapPlayerSaveUnits() == 3
        units = lua.globals().Scenario.Armies.Player1.Units.Units
        # Scripts pick the entry by lobby faction in places, so all three have to be right.
        assert {units.UEFPlayer.type, units.CybranPlayer.type, units.AeonPlayer.type} == {commander}
        assert units.Rescued_sCDR.type == "ual0301", "the rescued Aeon sub-commander stays Aeon"
        sf = lua.eval("import('/lua/scenarioframework.lua')")
        assert sf.GetLeaderAndLocalFactions() == (told, told)
        assert lua.globals().ScenarioInfo.LeaderFaction == told
        env = lua.eval("import('/lua/scenarioenvironment.lua')")
        assert set(env.categories.urb1103.ids.keys()) == {"urb1103"}, "no remap"
    sf = on_map("scca_coop_e01", 3).eval("import('/lua/scenarioframework.lua')")
    assert sf.GetLeaderAndLocalFactions() == ("lobby", "lobby"), "older missions are left alone"


def test_objective_keys():
    """Objectives are reported under the keys used in missions.json."""
    lua = on_map("x1ca_coop_004", 2)
    so = lua.eval("import('/lua/simobjectives.lua')")
    info = lua.globals().ScenarioInfo

    def finish(*keys):
        """Completes an objective stored under these names and returns the key that is logged."""
        obj = so.AddObjective("secondary", "incomplete", "T")
        for key in keys:
            info[key] = obj
        obj.Finish(obj, True)
        return logs(lua)[-1].split(" ")[2]

    assert finish("M3S1Aeon") == "M3S1Aeon"
    assert finish("M1P1Objective") == "M1P1"
    assert finish("M15P1") == "M15P1"
    assert finish("M3P1", "M2P1") == "M2P1", "one objective under two names"


def test_objective_added_as_complete():
    """An objective that is complete from the start is reported too."""
    lua = on_map("scca_coop_e02", 1)
    # ForkThread runs at once here, but a tick later in the game, when the script has stored the objective.
    lua.execute("""ForkThread = function(fn, objective) ScenarioInfo.M1S1 = objective; fn(objective) end""")
    lua.eval("import('/lua/simobjectives.lua')").AddObjective("secondary", "complete", "Patrols")
    assert logs(lua)[-1] == "APLOG-OBJ scca_coop_e02 M1S1 Patrols"


def test_win_and_objective_logging():
    """Wins and completed objectives are logged; failed objectives aren't."""
    lua = fresh(STATE % 1)
    sf = lua.eval("import('/lua/scenarioframework.lua')")
    sf.EndOperation(True)
    so = lua.eval("import('/lua/simobjectives.lua')")
    obj = so.AddObjective("primary", "incomplete", "<LOC X_1>Build Three Mass Extractors")
    lua.globals().ScenarioInfo.M1P2Obj = obj
    obj.Finish(obj, True)
    failed = so.AddObjective("primary", "incomplete", "Lose")
    failed.Finish(failed, False)
    lines = [l for l in logs(lua) if l.startswith("APLOG-")]
    assert lines == ["APLOG-WIN scca_coop_r01", "APLOG-OBJ scca_coop_r01 M1P2 Build Three Mass Extractors"], lines


def test_wrong_map_is_inactive():
    """Nothing is reported on a map the client didn't prepare."""
    lua = fresh((STATE % 1).replace("scca_coop_r01", "scca_coop_r02"))
    sf = lua.eval("import('/lua/scenarioframework.lua')")
    sf.EndOperation(True)
    assert not [l for l in logs(lua) if l.startswith("APLOG-")]


def test_faction_remap_uef():
    """A Cybran mission played as UEF: difficulty, unit ids, starting units and commander enhancements."""
    lua = fresh(STATE % 0)
    env = lua.eval("import('/lua/scenarioenvironment.lua')")
    assert lua.globals().ScenarioInfo.Options.Difficulty == 3
    mex = env.categories.urb1103
    assert mex.ids["urb1103"] and mex.ids["ueb1103"] and not mex.ids["uab1103"]
    enemy = env.categories.uaa0102
    assert list(enemy.ids.keys()) == ["uaa0102"], "non-Cybran ids are unchanged"
    assert env.categories.nosuchunit is None

    lua.execute("""Scenario = { Armies = {
        Player1 = { Units = { Units = { INITIAL = { Units = {
            CDR = { type = 'url0001' }, Jericho = { type = 'url0301' }, Mex = { type = 'urb1103' } } } } } },
        UEF = { Units = { Units = { X = { type = 'url0001' } } } } } }""")
    core = lua.eval("import('/mods/supcomap/lua/ap/core.lua')")
    assert core.SwapPlayerSaveUnits() == 3
    sc = lua.globals().Scenario
    assert sc.Armies.Player1.Units.Units.INITIAL.Units.CDR.type == "uel0001"
    assert sc.Armies.UEF.Units.Units.X.type == "url0001", "other armies are untouched"

    sf = lua.eval("import('/lua/scenarioframework.lua')")
    enh = lua.table_from(["ResourceAllocation", "NaniteMissileSystem", "Switchback"])
    sf.SpawnCommander("Player1", "Jericho", None, None, False, None, enh)
    spawn = [c for c in calls(lua) if c[0] == "spawn"][0]
    assert list(spawn[3].values()) == ["ResourceAllocation"], "Cybran-only enhancements are dropped"


# The message colors in messages.lua: items for us, sent by us, and between other players.
GREEN, BLUE, GREY = "ff50ff00", "ff60b0ff", "ffc0c0c0"


def shown_colors(lua):
    """(line, color) of everything shown on screen so far."""
    return list(zip(shown(lua), lua.globals().COLORS.values()))


def with_received(lines, seq=1, feed=()):
    """A state file with these (Lua-quoted) Received lines and (id, kind, text) Feed events."""
    events = ", ".join("{ Id = '%s', Kind = '%s', Text = '%s' }" % e for e in feed)
    return (STATE % 2).replace("Seq = 1", "Seq = %d, Unlocks = %d, Received = { %s }, Feed = { %s }"
                               % (seq, len(lines), ", ".join(lines), events))


def update(lua, state):
    """Replaces ap_state.lua like the client does, and lets the mod notice."""
    lua.globals().FILES["/mods/supcomap/ap_state.lua"] = state
    lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')").CheckForChanges()


def test_new_unlocks_are_announced():
    """A new item is shown once, and its unit can be built right away."""
    lua = fresh(with_received(["'Old'"]))
    restrictions = lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')")
    restrictions.CheckForChanges()
    assert not shown(lua) and not calls(lua), "nothing changed"

    files = lua.globals().FILES
    # Quoted the way the client writes it (LuaString in GameFeed.cs).
    files["/mods/supcomap/ap_state.lua"] = with_received(
        ["'Old'", r"'Unlocked: The \'Billy\''"], 2).replace("'uaa0102'", "'uaa0102', 'urb1103'")
    restrictions.CheckForChanges()
    assert shown(lua) == ["Unlocked: The 'Billy'"], shown(lua)
    assert "add" in [c[0] for c in calls(lua)], "the unlocks are applied too"
    restrictions.CheckForChanges()
    assert len(shown(lua)) == 1, "announced only once"


def test_many_unlocks_are_capped():
    """Only the first few of many new items are shown; the rest are counted."""
    lua = fresh(STATE % 2)  # no Received list at all
    restrictions = lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')")
    restrictions.CheckForChanges()
    lua.globals().FILES["/mods/supcomap/ap_state.lua"] = with_received(["'U%d'" % i for i in range(9)], 2)
    restrictions.CheckForChanges()
    assert shown(lua) == ["U%d" % i for i in range(6)] + ["...and 3 more"], shown(lua)


def test_feed_colors():
    """Each kind of event has its own color, and ours come first."""
    old = ("1-1", "other", "before")
    lua = fresh(with_received([], 1, [old]))
    lua.eval("import('/mods/supcomap/lua/ap/core.lua')").GetState()  # loaded at mission start
    feed = [old, ("1-2", "other", "Bob sent Bow to Alice"), ("1-3", "sent", "Sent: Hookshot to Alice")]
    update(lua, with_received(["'Unlocked: A'"], 2, feed))
    expected = [("Unlocked: A", GREEN), ("Sent: Hookshot to Alice", BLUE), ("Bob sent Bow to Alice", GREY)]
    assert shown_colors(lua) == expected, shown_colors(lua)
    assert not calls(lua), "no new units, so restrictions stay as they are"
    update(lua, with_received(["'Unlocked: A'"], 3, feed[1:]))
    assert len(shown(lua)) == 3, "shown only once"


def test_feed_cap_keeps_our_items():
    """Our own item is still shown when many other events arrive at the same time."""
    lua = fresh(with_received([]))
    lua.eval("import('/mods/supcomap/lua/ap/core.lua')").GetState()
    update(lua, with_received(["'Unlocked: A'"], 2, [("1-%d" % i, "other", "O%d" % i) for i in range(20)]))
    expected = [("Unlocked: A", GREEN)] + [("O%d" % i, GREY) for i in range(5)] + [("...and 15 more", GREY)]
    assert shown_colors(lua) == expected, shown_colors(lua)


def test_client_restart_repeats_nothing():
    """A restarted client lists fewer items at first; those aren't announced again."""
    lua = fresh(with_received(["'A'", "'B'"]))
    lua.eval("import('/mods/supcomap/lua/ap/core.lua')").GetState()
    update(lua, with_received([], 2))
    update(lua, with_received(["'A'"], 3))
    assert not shown(lua), shown(lua)
    update(lua, with_received(["'A'", "'B'", "'C'"], 4))
    assert shown(lua) == ["C"], shown(lua)


def start_mission(state):
    """Starts a mission with this state file and returns the lines shown on screen."""
    lua = fresh(state)
    # The refresh loop never ends, so don't run it here.
    lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')").RefreshThread = lua.eval("function() end")
    lua.globals().FILES["/lua/siminit.lua"] = BASE_INIT + read("hook/lua/simInit.lua")
    lua.execute("ScenarioInfo.OpEnded = true")  # a cinematic that never ends must not block the message
    lua.eval("import('/lua/siminit.lua')").BeginSessionMapSetup()
    return shown(lua)


def test_start_messages():
    """The first message says whether the mod is active, and if not, why."""
    active = start_mission(with_received(["'A'", "'B'"]))
    assert active[0] == "Archipelago active: playing as Aeon, 2 unlocks received for all factions", active
    assert len(active) == 6, active
    none = start_mission(None)
    assert none[0] == "Archipelago inactive" and "no state from the client" in none[1], none
    other = start_mission((STATE % 1).replace("scca_coop_r01", "scca_coop_r02"))
    assert other[0] == "Archipelago inactive" and "scca_coop_r02" in other[1], other


def test_unlock_summary():
    """The summary counts the played faction's units by kind and tier."""
    units = {"uel0101": "UEF LAND TECH1", "uel0202": "UEF LAND TECH2", "uel0203": "UEF LAND TECH2",
             "uel0401": "UEF LAND EXPERIMENTAL", "url0101": "CYBRAN LAND TECH1", "uea0102": "UEF AIR TECH1",
             "ues0305": "UEF NAVAL TECH3", "xeb2402": "UEF AIR STRUCTURE EXPERIMENTAL",
             "xsb3202": "SERAPHIM NAVAL TECH2"}

    def summary(faction):
        """Summary lines for this faction when every unit above is unlocked."""
        ids = ", ".join(f"'{u.upper()}'" for u in [*units, "nosuchunit"])
        lua = fresh((STATE % faction).replace("'uaa0102'", ids).replace("Seq = 1", "Seq = 1, AcuUpgrades = 2, SacuUpgrades = 1"))
        for unit, cats in units.items():
            lua.globals().__blueprints[unit] = lua.table(CategoriesHash=lua.table_from({c: True for c in cats.split()}))
        state = lua.eval("import('/mods/supcomap/lua/ap/core.lua')").GetState()
        return list(lua.eval("import('/mods/supcomap/lua/ap/messages.lua')").UnlockSummary(state).values())

    assert summary(0) == ["Unlocked land units: T1: 1, T2: 2, T3: 0, T4: 1",
                          "Unlocked navy units: T1: 0, T2: 0, T3: 1",
                          "Unlocked air units: T1: 1, T2: 0, T3: 0",
                          "Unlocked structures: T1: 0, T2: 0, T3: 0, T4: 1",
                          "Unlocked upgrades: ACU: 2, SACU: 1"], summary(0)
    assert summary(3)[1:4:2] == ["Unlocked navy units: T1: 0, T2: 0, T3: 0",
                                 "Unlocked structures: T1: 0, T2: 1, T3: 0"], summary(3)


def unit_caps(lua):
    """Unit cap of the player's army and the enemy's."""
    return list(lua.globals().UNITCAPS.values())


def test_unit_cap_overrides_the_script():
    """The player keeps the multiworld's unit cap when the script sets its own; other armies are untouched."""
    lua = fresh((STATE % 1).replace("Seq = 1", "Seq = 1, UnitCap = 400"))
    sf = lua.eval("import('/lua/scenarioframework.lua')")
    sf.SetSharedUnitCap(660)
    assert unit_caps(lua) == [400, 500], unit_caps(lua)
    assert "cap" not in [c[0] for c in calls(lua)], "the script's cap never reaches the game"
    assert "APLOG-UNITCAP scca_coop_r01 400" in logs(lua), logs(lua)
    lua.globals().SetArmyUnitCap(2, 900)  # the script's caps for AI armies stay
    lua.globals().SetArmyUnitCap(1, 2000)  # something else changes the player's: put back on the next check
    lua.eval("import('/mods/supcomap/lua/ap/unitcap.lua')").Apply()
    assert unit_caps(lua) == [400, 900], unit_caps(lua)


def test_unit_cap_without_state_value():
    """Seeds without unit cap items (no UnitCap) and inactive games keep the script's cap."""
    for state in (STATE % 1, None, (STATE % 1).replace("scca_coop_r01", "scca_coop_r02") + "\nState.UnitCap = 400"):
        lua = fresh(state)
        lua.eval("import('/lua/scenarioframework.lua')").SetSharedUnitCap(660)
        assert unit_caps(lua) == [660, 500], (state, unit_caps(lua))


def test_unit_cap_item_received():
    """A higher unit cap from the client is set and announced at the next check."""
    lua = fresh(with_received([]).replace("Seq = 1", "Seq = 1, UnitCap = 300"))
    lua.eval("import('/lua/scenarioframework.lua')").SetSharedUnitCap(480)
    update(lua, with_received(["'Unlocked: Progressive Unit Cap from Bob'"], 2).replace("Seq = 2", "Seq = 2, UnitCap = 400"))
    lua.eval("import('/mods/supcomap/lua/ap/unitcap.lua')").Apply()  # RefreshThread does this every 5 seconds
    assert unit_caps(lua)[0] == 400, unit_caps(lua)
    assert shown(lua) == ["Unlocked: Progressive Unit Cap from Bob", "Unit cap is now 400"], shown(lua)


def test_unit_cap_at_mission_start():
    """The cap is set when the mission starts, and the summary mentions it."""
    lines = start_mission(with_received([]).replace("Seq = 1", "Seq = 1, UnitCap = 350"))
    assert lines[-1] == "Unit cap: 350", lines


def storage(lua):
    """Extra storage given so far, as {'Army Kind': amount}."""
    return dict(lua.globals().STORAGE.items())


def with_storage(state, mass, energy):
    """A state file with this ExtraStorage."""
    return state.replace("Seq = ", "ExtraStorage = { Mass = %d, Energy = %d }, Seq = " % (mass, energy), 1)


def test_storage_at_mission_start():
    """The extra storage is given to the player when the mission starts, and the summary mentions it."""
    lua = fresh(with_storage(with_received([]), 1000, 20000))
    lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')").RefreshThread = lua.eval("function() end")
    lua.globals().FILES["/lua/siminit.lua"] = BASE_INIT + read("hook/lua/simInit.lua")
    lua.execute("ScenarioInfo.OpEnded = true")
    lua.eval("import('/lua/siminit.lua')").BeginSessionMapSetup()
    assert storage(lua) == {"Player1 Mass": 1000, "Player1 Energy": 20000}, storage(lua)
    assert shown(lua)[-1] == "Extra storage: +1000 mass, +20000 energy", shown(lua)
    assert "APLOG-STORAGE scca_coop_r01 1000 20000" in logs(lua), logs(lua)


def test_storage_given_once():
    """Applying again gives nothing more; a new boost gives only the difference, and is announced."""
    lua = fresh(with_storage(with_received([]), 500, 10000))
    apply = lua.eval("import('/mods/supcomap/lua/ap/storage.lua')").Apply
    assert apply()
    assert not apply(), "nothing new to give"
    assert storage(lua) == {"Player1 Mass": 500, "Player1 Energy": 10000}, storage(lua)
    update(lua, with_storage(with_received(["'Unlocked: Storage Boost from Bob'"], 2), 1000, 20000))
    apply()  # RefreshThread does this every 5 seconds
    assert storage(lua) == {"Player1 Mass": 1000, "Player1 Energy": 20000}, storage(lua)
    assert shown(lua) == ["Unlocked: Storage Boost from Bob", "Extra storage is now +1000 mass, +20000 energy"], shown(lua)


def test_storage_without_state_value():
    """Older clients (no ExtraStorage), no boosts and inactive games give no storage and say nothing."""
    for state in (STATE % 1, None, with_storage(STATE % 1, 0, 0),
                  with_storage((STATE % 1).replace("scca_coop_r01", "scca_coop_r02"), 500, 10000)):
        lua = fresh(state)
        lua.eval("import('/mods/supcomap/lua/ap/storage.lua')").Apply()
        assert storage(lua) == {}, (state, storage(lua))
    lines = start_mission(with_storage(with_received([]), 0, 0))
    assert not any("storage" in line for line in lines), lines


def with_efficiency(state, pct):
    """A state file with this ResourceEfficiency."""
    return state.replace("Seq = ", "ResourceEfficiency = %d, Seq = " % pct, 1)


def production(unit):
    """The (mass, energy) production multiplier of a unit's resource efficiency buff, or None."""
    buff = unit.BuffsOf["APEFFICIENCY"]
    return buff and (buff.Affects.MassProduction.Mult, buff.Affects.EnergyProduction.Mult)


def test_efficiency_at_mission_start():
    """The player's finished units get the start percentage; the summary mentions it."""
    lua = fresh(with_efficiency(with_received([]), 80))
    acu, building, enemy = lua.globals().make_unit(1), lua.globals().make_unit(1, 0.5), lua.globals().make_unit(2)
    lua.eval("import('/mods/supcomap/lua/ap/restrictions.lua')").RefreshThread = lua.eval("function() end")
    lua.globals().FILES["/lua/siminit.lua"] = BASE_INIT + read("hook/lua/simInit.lua")
    lua.execute("ScenarioInfo.OpEnded = true")
    lua.eval("import('/lua/siminit.lua')").BeginSessionMapSetup()
    assert production(acu) == (0.8, 0.8), production(acu)
    assert production(building) is None, "unfinished units wait until they are built"
    assert production(enemy) is None, "other armies are untouched"
    assert "APLOG-EFFICIENCY scca_coop_r01 80" in logs(lua), logs(lua)
    assert "Resource efficiency: 80%" in shown(lua), shown(lua)


def test_efficiency_item_received():
    """A higher percentage replaces every unit's buff at the next check, and is announced."""
    lua = fresh(with_efficiency(with_received([]), 80))
    units = [lua.globals().make_unit(1) for _ in range(3)]
    efficiency = lua.eval("import('/mods/supcomap/lua/ap/efficiency.lua')")
    assert efficiency.Apply()
    update(lua, with_efficiency(with_received(["'Unlocked: Progressive Resource Efficiency from Bob'"], 2), 85))
    efficiency.Apply()  # RefreshThread does this every 5 seconds
    assert [production(u) for u in units] == [(0.85, 0.85)] * 3, [production(u) for u in units]
    assert shown(lua) == ["Unlocked: Progressive Resource Efficiency from Bob", "Resource efficiency is now 85%"], shown(lua)
    assert "APLOG-EFFICIENCY scca_coop_r01 85" in logs(lua), logs(lua)


def test_efficiency_on_new_units():
    """Units get the buff as soon as they finish building; the enemy's don't."""
    lua = fresh(with_efficiency(STATE % 1, 150))
    unit_class = lua.eval("import('/lua/sim/unit.lua')").Unit
    mine, theirs = lua.globals().make_unit(1, 0), lua.globals().make_unit(2)
    for unit in (mine, theirs):
        lua.globals().setmetatable(unit, lua.table(__index=unit_class))
        unit.complete = 1
        unit.OnStopBeingBuilt(unit, None, "Land")
        assert unit.built, "the game's own OnStopBeingBuilt still runs"
    assert production(mine) == (1.5, 1.5), production(mine)
    assert production(theirs) is None


def test_efficiency_without_state_value():
    """Older seeds (no ResourceEfficiency) and inactive games leave production alone and say nothing."""
    for state in (STATE % 1, None, with_efficiency((STATE % 1).replace("scca_coop_r01", "scca_coop_r02"), 80)):
        lua = fresh(state)
        unit = lua.globals().make_unit(1)
        assert not lua.eval("import('/mods/supcomap/lua/ap/efficiency.lua')").Apply()
        assert production(unit) is None, state
    lines = start_mission(with_received([]))
    assert not any("efficiency" in line for line in lines), lines


def test_mod_info():
    """FAF's mod list shows both authors, and the icon file exists."""
    lua = lua51.LuaRuntime()
    lua.execute(read("mod_info.lua"))
    author, icon = lua.globals().author, lua.globals().icon
    # FAF's GetModAuthor (ModsManager.lua)
    if len(author) >= 20:
        author = author.split("," if "," in author else " ")[0]
    assert author == "Cmdr Lemming & Qsfff", author
    assert icon.startswith("/mods/SupComAP/") and (MOD / icon.removeprefix("/mods/SupComAP/")).is_file(), icon


def test_cybran_needs_no_remap():
    """A Cybran mission played as Cybran keeps its unit ids."""
    lua = fresh(STATE % 1)
    env = lua.eval("import('/lua/scenarioenvironment.lua')")
    assert list(env.categories.urb1103.ids.keys()) == ["urb1103"]


# Runs every function whose name starts with test_, in alphabetical order.
if __name__ == "__main__":
    tests = [v for k, v in sorted(globals().items()) if k.startswith("test_")]
    for t in tests:
        t()
        print("ok  ", t.__name__)
    print(f"{len(tests)} tests passed")
