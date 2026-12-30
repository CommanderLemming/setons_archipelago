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
-- Buffs: BuffBlueprint registers a definition, and the stand-in for /lua/sim/buff.lua records the
-- buff on the unit (REPLACE: a unit has one buff of each type).
Buffs = {}
function BuffBlueprint(def) Buffs[def.Name] = def return def.Name end
UNITS = { {}, {} }  -- army number -> its units
function make_unit(army, complete, bp)
    local unit = { Army = army, BuffsOf = {}, complete = complete or 1, bp = bp }
    function unit:GetArmy() return self.Army end
    function unit:GetFractionComplete() return self.complete end
    function unit:GetBlueprint() return self.bp end
    -- Weapons like FAF's: damage dealt is blueprint damage + DamageMod.
    unit.weapons = {}
    function unit:GetWeaponCount() return table.getn(self.weapons) end
    function unit:GetWeapon(i) return self.weapons[i] end
    table.insert(UNITS[army], unit)
    return unit
end
function add_weapon(unit, label, bp)
    local wep = { Label = label, bp = bp, DamageMod = 0 }
    function wep:GetBlueprint() return self.bp end
    function wep:AddDamageMod(mod) self.DamageMod = self.DamageMod + mod end
    table.insert(unit.weapons, wep)
    return wep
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
function AddObjective(objType, complete, title, description, image, target)
    local obj = { Title = title, cbs = {} }
    function obj:AddResultCallback(cb) table.insert(self.cbs, cb) end
    function obj:Finish(ok) for _, cb in ipairs(self.cbs) do cb(ok) end end
    -- Like FAF's AddTimer: how the objective ends is read now, not when the time runs out.
    local expireResult = target and target.ExpireResult
    function obj:Expire() self:Finish(expireResult == 'complete') end
    return obj
end
-- Like FAF's, including its bug: ExpireResult is filled in after AddObjective has read it.
function Protect(objType, complete, title, description, target)
    local obj = AddObjective(objType, complete, title, description, 'icon', target)
    if not target.ExpireResult then target.ExpireResult = 'complete' end
    return obj
end
"""
BASE_BUFF = r"""
function ApplyBuff(unit, name)
    local def = Buffs[name]
    unit.BuffsOf[def.BuffType] = def
end
-- Like FAF's: (start + all Adds) * all Mults of one affect across the unit's buffs.
function BuffCalculate(unit, buffName, affectType, initialVal)
    local adds, mults = 0, 1
    for _, v in pairs(unit.Buffs.Affects[affectType] or {}) do
        adds = adds + (v.Add or 0)
        mults = mults * (v.Mult or 1)
    end
    return (initialVal + adds) * mults
end
"""
BASE_UNIT = r"""
function ClassUnit(base) return function(t) return setmetatable(t, { __index = base }) end end
Unit = { OnStopBeingBuilt = function(self, builder, layer) self.built = true end }
"""
BASE_DEFAULTUNITS = r"""
function Class(base) return function(t) return setmetatable(t, { __index = base }) end end
AirUnit = {
    SetSpeedMult = function(self, v) self.speed = v end,
    SetAccMult = function(self, v) self.acc = v end,
    SetTurnMult = function(self, v) self.turn = v end,
    OnGotFuel = function(self) self:SetSpeedMult(1) self:SetAccMult(1) self:SetTurnMult(1) end,
}
"""
BASE_COLLISIONBEAM = r"""
function Class(base) return function(t) return setmetatable(t, { __index = base }) end end
CollisionBeam = {
    -- Like FAF's: the damage comes from the weapon blueprint only.
    SetDamageTable = function(self) self.DamageTable = { DamageAmount = self.Weapon:GetBlueprint().Damage } end,
    -- Like FAF's OnImpact: builds the table when there is none, then hits with it.
    Hit = function(self)
        if not self.DamageTable then self:SetDamageTable() end
        return self.DamageTable.DamageAmount
    end,
}
"""
BASE_UNITVIEWDETAIL = r"""
SHOWN_BPS = {}
function Show(bp, builderUnit, bpID) table.insert(SHOWN_BPS, bp) end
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
# The values before Seq are the defaults: the helpers below override them by repeating a key after them
# (in a Lua table constructor, the last value given for a key wins).
STATE = """State = { UnitCap = 500, ResourceEfficiency = 100, ExtraStorage = { Mass = 0, Energy = 0 },
  CombatUpgrades = { %s },
  Seed = 'S-1', Map = 'scca_coop_r01', Faction = %%d, Difficulty = 3, Seq = 1,
  Units = { 'uaa0102' }, Enhancements = { 'Shield' } }""" % ", ".join(
    stat + " = { T1 = 0, T2 = 0, T3 = 0, EXP = 0 }"
    for stat in ("Health", "Damage", "Regen", "Range", "Vision", "RateOfFire", "Mobility", "BuildRate"))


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


def protect_expires(lua, target):
    """Whether a Protect objective succeeds when its time runs out."""
    lua.globals().ScenarioInfo.M3P2 = lua.eval(
        "import('/lua/simobjectives.lua').Protect('primary', 'incomplete', 'Protect', '', " + target + ")")
    return lua.eval("""(function()
        local result
        ScenarioInfo.M3P2:AddResultCallback(function(ok) result = ok end)
        ScenarioInfo.M3P2:Expire()
        return result
    end)()""")


def test_protect_succeeds_when_time_runs_out():
    """Vaccine's radars: surviving the timer completes the objective (FAF fails it)."""
    lua = on_map("scca_coop_e04", 1)
    assert protect_expires(lua, "{ Units = {}, Timer = 90 }") is True
    assert logs(lua)[-1] == "APLOG-OBJ scca_coop_e04 M3P2 Protect"
    # A script that asks for a failure still gets it.
    assert protect_expires(lua, "{ Units = {}, Timer = 90, ExpireResult = 'failed' }") is False
    # When the mod is off, the game is left as it is.
    assert protect_expires(fresh(None), "{ Units = {}, Timer = 90 }") is False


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
    assert len(active) == 8, active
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
                          "Unlocked upgrades: ACU: 2, SACU: 1",
                          "Unit cap: 500", "Resource efficiency: 100%"], summary(0)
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


def test_unit_cap_when_inactive():
    """Inactive games keep the script's cap."""
    for state in (None, (STATE % 1).replace("scca_coop_r01", "scca_coop_r02") + "\nState.UnitCap = 400"):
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
    assert "Unit cap: 350" in lines, lines


def with_storage(state, mass, energy):
    """A state file with this ExtraStorage."""
    return state.replace("Seq = ", "ExtraStorage = { Mass = %d, Energy = %d }, Seq = " % (mass, energy), 1)


def load_blueprints(state):
    """Runs the Blueprints.lua hook's ModBlueprints on a few unit blueprints; returns (lua, units)."""
    lua = fresh(state)
    lua.execute(read("hook/lua/system/Blueprints.lua").replace("local APBaseModBlueprints = ModBlueprints",
                "local APBaseModBlueprints = function() end"))
    units = lua.eval("""{
        uel0001 = { Categories = { 'UEF', 'COMMAND' }, Economy = { StorageMass = 650, StorageEnergy = 3900 } },
        xsl0001 = { Categories = { 'SERAPHIM', 'COMMAND' }, Economy = { StorageMass = 650, StorageEnergy = 3900 } },
        uel0301 = { Categories = { 'UEF', 'SUBCOMMANDER' }, Economy = { StorageMass = 275, StorageEnergy = 500 } },
        ueb0101 = { Categories = { 'UEF', 'FACTORY' }, Economy = { StorageMass = 80 } },
    }""")
    lua.globals().ModBlueprints(lua.eval("function(u) return { Unit = u } end")(units))
    return lua, units


def bp_storage(units, unit_id):
    economy = units[unit_id].Economy
    return (economy.StorageMass or 0, economy.StorageEnergy or 0)


def test_storage_added_to_commanders():
    """The extra storage goes on every commander blueprint, and nothing else."""
    lua, units = load_blueprints(with_storage(with_received([]), 1000, 20000))
    assert bp_storage(units, "uel0001") == (1650, 23900), bp_storage(units, "uel0001")
    assert bp_storage(units, "xsl0001") == (1650, 23900), bp_storage(units, "xsl0001")
    assert bp_storage(units, "uel0301") == (275, 500), "support commanders are unchanged"
    assert bp_storage(units, "ueb0101") == (80, 0), "factories are unchanged"
    assert "SupComAP: added 1000 mass and 20000 energy storage to 2 commanders" in logs(lua), logs(lua)


def test_no_storage_without_boosts():
    """No boosts or no state file: the blueprints are unchanged, and the mission start says nothing."""
    for state in (STATE % 1, None):
        lua, units = load_blueprints(state)
        assert bp_storage(units, "uel0001") == (650, 3900), (state, bp_storage(units, "uel0001"))
        assert not any("storage" in line for line in logs(lua)), logs(lua)
    lines = start_mission(with_received([]))
    assert not any("storage" in line for line in lines), lines


def test_storage_announced():
    """The mission start mentions the extra storage; a new boost says it counts from the next mission."""
    lines = start_mission(with_storage(with_received([]), 1000, 20000))
    assert "Extra storage: +1000 mass, +20000 energy" in lines, lines
    lua = fresh(with_storage(with_received([]), 500, 10000))
    lua.eval("import('/mods/supcomap/lua/ap/core.lua')").GetState()  # the state at mission start
    update(lua, with_storage(with_received(["'Unlocked: Storage Boost from Bob'"], 2), 1000, 20000))
    assert shown(lua) == ["Unlocked: Storage Boost from Bob",
                          "Extra storage is now +1000 mass, +20000 energy (from the next mission)"], shown(lua)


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


def test_efficiency_when_inactive():
    """Inactive games leave production alone."""
    for state in (None, with_efficiency((STATE % 1).replace("scca_coop_r01", "scca_coop_r02"), 80)):
        lua = fresh(state)
        unit = lua.globals().make_unit(1)
        assert not lua.eval("import('/mods/supcomap/lua/ap/efficiency.lua')").Apply()
        assert production(unit) is None, state


COMBAT_STATS = ("Health", "Damage", "Regen", "Range", "Vision", "RateOfFire", "Mobility", "BuildRate")


def with_stats(state, **stats):
    """A state file with CombatUpgrades counts per stat, each a (T1, T2, T3, EXP) tuple; missing stats are 0."""
    tables = ", ".join("%s = { T1 = %d, T2 = %d, T3 = %d, EXP = %d }" % (stat, *stats.get(stat, (0, 0, 0, 0)))
                       for stat in COMBAT_STATS)
    return state.replace("Seq = ", "CombatUpgrades = { %s }, Seq = " % tables, 1)


def with_combat(state, t1=0, t2=0, t3=0, exp=0):
    """A state file with these combined "Combat Upgrade" counts: health, damage and regen alike."""
    counts = (t1, t2, t3, exp)
    return with_stats(state, Health=counts, Damage=counts, Regen=counts)


def combat_unit(lua, army, cats, health=100, complete=1, bp_id="xxx0000"):
    """A unit with a blueprint of these categories and max health."""
    bp = lua.table(BlueprintId=bp_id, CategoriesHash=lua.table_from({c: True for c in cats.split()}),
                   Defense=lua.table(MaxHealth=health))
    unit = lua.globals().make_unit(army, complete, bp)
    lua.globals().add_weapon(unit, "MainGun", lua.table(Damage=10))
    return unit


def damage(unit, i=1):
    """A weapon's damage as a multiple of its blueprint's."""
    wep = unit.GetWeapon(unit, i)
    return round((wep.bp.Damage + wep.DamageMod) / wep.bp.Damage, 6)


def combat(unit):
    """The (health mult, damage mult, regen add) of a unit's combat upgrade buff, or None."""
    buff = unit.BuffsOf["APCOMBAT"]
    if not buff:
        return None
    assert not buff.Affects.Damage, "FAF's Damage affect doesn't change hits"
    return affect(unit, "MaxHealth", "Mult"), damage(unit), affect(unit, "Regen", "Add")


def affect(unit, name, field):
    """One value of a unit's combat upgrade buff, rounded; an affect the buff doesn't have counts as normal."""
    a = unit.BuffsOf["APCOMBAT"].Affects[name]
    return round(a[field], 6) if a else (1.0 if field == "Mult" else 0.0)


def reach(unit):
    """The (range mult, vision mult) of a unit's combat upgrade buff, or None."""
    return (affect(unit, "MaxRadius", "Mult"), affect(unit, "VisionRadius", "Mult")) if unit.BuffsOf["APCOMBAT"] else None


def test_combat_tiers():
    """Each unit gets its tier's buff: ACU as T1, SACU as T3; copies add up; untiered units get none."""
    lua = fresh(with_combat(STATE % 1, 2, 1, 3, 1))
    units = {name: combat_unit(lua, 1, cats, health, bp_id=name) for name, cats, health in [
        ("t1", "LAND TECH1", 200), ("acu", "LAND COMMAND", 10000), ("t2", "LAND TECH2", 1000),
        ("sacu", "LAND SUBCOMMANDER", 4000), ("t3", "NAVAL TECH3", 8000), ("exp", "LAND EXPERIMENTAL TECH3", 50000),
        ("none", "WALL", 100)]}
    enemy = combat_unit(lua, 2, "LAND TECH1")
    building = combat_unit(lua, 1, "LAND TECH1", complete=0.5)
    assert lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
    got = {name: combat(u) for name, u in units.items()}
    assert got == {"t1": (4.0, 4.0, 4.0), "acu": (4.0, 4.0, 200.0), "t2": (1.5, 1.5, 5.0),
                   "sacu": (1.75, 1.75, 30.0), "t3": (1.75, 1.75, 60.0), "exp": (1.2, 1.2, 100.0),
                   "none": None}, got
    assert combat(enemy) is None and combat(building) is None
    assert reach(units["t1"]) == (1.0, 1.0), reach(units["t1"])
    assert ("APLOG-COMBAT scca_coop_r01 T1=2/2/2/0/0/0/0/0 T2=1/1/1/0/0/0/0/0 T3=3/3/3/0/0/0/0/0 "
            "EXP=1/1/1/0/0/0/0/0" in logs(lua)), logs(lua)
    assert units["t1"].BuffsOf["APCOMBAT"].Affects.MaxRadius is None, "stats without copies aren't in the buff"


def test_combat_item_received():
    """More copies replace the buff at the next check, and are announced."""
    lua = fresh(with_combat(with_received([]), 1))
    unit = combat_unit(lua, 1, "LAND TECH2", 1000)
    t1 = combat_unit(lua, 1, "LAND TECH1", 100)
    mod = lua.eval("import('/mods/supcomap/lua/ap/combat.lua')")
    mod.Apply()
    assert combat(unit) is None, "no T2 copies yet"
    update(lua, with_combat(with_received(["'Unlocked: T2 Combat Upgrade from Bob'"], 2), 1, 2))
    mod.Apply()
    assert combat(unit) == (2.0, 2.0, 10.0), combat(unit)
    assert combat(t1) == (2.5, 2.5, 1.0), combat(t1)
    assert shown(lua) == ["Unlocked: T2 Combat Upgrade from Bob",
                          "T2 combat upgrades are now +100% health, +100% damage, +1% regen/s"], shown(lua)


def test_combat_damage_on_weapons():
    """Damage goes on each weapon's DamageMod, on top of what enhancements add; more copies raise only
    our share; death weapons and nukes are left alone."""
    lua = fresh(with_stats(with_received([]), Damage=(1, 0, 0, 0)))
    acu = combat_unit(lua, 1, "LAND COMMAND", bp_id="acu")
    add_weapon = lua.globals().add_weapon
    death = add_weapon(acu, "DeathWeapon", lua.table(Damage=1000))
    nuke = add_weapon(acu, "Nuke", lua.table(Damage=50, NukeInnerRingDamage=7000))
    acu.GetWeapon(acu, 1).AddDamageMod(acu.GetWeapon(acu, 1), 20)  # a gun enhancement: +20
    mod = lua.eval("import('/mods/supcomap/lua/ap/combat.lua')")
    mod.Apply()
    assert acu.GetWeapon(acu, 1).DamageMod == 35, "10 * 150% + 20"
    assert death.DamageMod == 0 and nuke.DamageMod == 0
    update(lua, with_stats(with_received(["'Unlocked: T1 Damage Upgrade from Bob'"], 2), Damage=(2, 0, 0, 0)))
    mod.Apply()
    assert acu.GetWeapon(acu, 1).DamageMod == 50, "10 * 300% + 20"


def test_combat_damage_on_beams():
    """Beams get the damage upgrade through the CollisionBeam hook; always-on beams also get rate of fire
    as damage; a received upgrade makes existing beams rebuild their damage."""
    lua = fresh(with_stats(with_received([]), Damage=(1, 0, 0, 0), RateOfFire=(1, 0, 0, 0)))
    lua.globals().FILES["/lua/sim/collisionbeam.lua"] = BASE_COLLISIONBEAM + read("hook/lua/sim/CollisionBeam.lua")
    beam_class = lua.eval("import('/lua/sim/collisionbeam.lua')").CollisionBeam
    unit = combat_unit(lua, 1, "LAND TECH1")
    add_weapon = lua.globals().add_weapon
    beams = {}
    for label, lifetime in (("Pulsed", 1), ("AlwaysOn", 0)):
        wep = add_weapon(unit, label, lua.table(Damage=10, BeamLifetime=lifetime))
        beam = lua.globals().setmetatable(lua.table(Weapon=wep), lua.table(__index=beam_class))
        wep.Beams = lua.table(lua.table(Beam=beam))
        beams[label] = beam
    mod = lua.eval("import('/mods/supcomap/lua/ap/combat.lua')")
    mod.Apply()
    hits = {k: round(b.Hit(b), 6) for k, b in beams.items()}
    assert hits == {"Pulsed": 25, "AlwaysOn": 30}, "10 + 150%, then x1.2 rate of fire if always on: %s" % hits
    update(lua, with_stats(with_received(["'Unlocked: T1 Damage Upgrade from Bob'"], 2),
                           Damage=(2, 0, 0, 0), RateOfFire=(1, 0, 0, 0)))
    mod.Apply()
    hits = {k: round(b.Hit(b), 6) for k, b in beams.items()}
    assert hits == {"Pulsed": 40, "AlwaysOn": 48}, hits


def tooltip_bp(lua, cats):
    """A unit blueprint like the tooltip gets: a gun, an always-on beam and a death weapon."""
    t = lua.table
    return t(BlueprintId="xxx0001", CategoriesHash=lua.table_from({c: True for c in cats.split()}),
             Defense=t(MaxHealth=100, RegenRate=1),
             Physics=t(MaxSpeed=2, MaxSpeedReverse=1, MaxAcceleration=2, TurnRate=90),
             Air=t(MaxAirspeed=10, TurnSpeed=1), Intel=t(VisionRadius=20, WaterVisionRadius=10),
             Economy=t(BuildRate=10), Weapon=t(
                 t(Label="Gun", Damage=10, RateOfFire=1, MaxRadius=20),
                 t(Label="Beam", Damage=10, RateOfFire=1, MaxRadius=20, BeamLifetime=0),
                 t(Label="DeathWeapon", Damage=100)))


def weapon_stats(bp):
    return [(round(w.Damage, 6), w.RateOfFire and round(w.RateOfFire, 6), w.MaxRadius and round(w.MaxRadius, 6))
            for w in bp.Weapon.values()]


def test_boosted_blueprint():
    """The tooltip's copy has the tier's health, damage, rate of fire and range; commanders keep range and
    rate of fire; the original blueprint is unchanged."""
    lua = fresh(STATE % 1)
    mod = lua.eval("import('/mods/supcomap/lua/ap/combat.lua')")
    counts = lua.table(Health=1, Damage=1, Regen=0, Range=1, Vision=0, RateOfFire=1, Mobility=0, BuildRate=0)
    bp = tooltip_bp(lua, "LAND TECH1")
    out = mod.BoostedBlueprint(bp, "T1", counts)
    assert out.Defense.MaxHealth == 250, out.Defense.MaxHealth
    assert weapon_stats(out) == [(25, 1.2, 22), (30, 1, 22), (100, None, None)], weapon_stats(out)
    assert bp.Defense.MaxHealth == 100 and weapon_stats(bp) == [(10, 1, 20), (10, 1, 20), (100, None, None)]
    acu = mod.BoostedBlueprint(tooltip_bp(lua, "LAND COMMAND"), "T1", counts)
    assert weapon_stats(acu) == [(25, 1, 20), (25, 1, 20), (100, None, None)], weapon_stats(acu)
    # Nothing else was upgraded, so the other stats are the blueprint's.
    assert (out.Defense.RegenRate, out.Physics.MaxSpeed, out.Intel.VisionRadius, out.Economy.BuildRate) == (1, 2, 20, 10)


def other_stats(bp):
    return [round(v, 6) for v in (
        bp.Defense.MaxHealth, bp.Defense.RegenRate, bp.Physics.MaxSpeed, bp.Physics.MaxSpeedReverse,
        bp.Physics.MaxAcceleration, bp.Physics.TurnRate, bp.Air.MaxAirspeed, bp.Air.TurnSpeed,
        bp.Intel.VisionRadius, bp.Intel.WaterVisionRadius, bp.Economy.BuildRate)]


def test_boosted_blueprint_other_stats():
    """The tooltip's copy also has regen (from base max health), speed with acceleration and turning (land
    and air, commanders too), vision (not underwater) and build rate; the original is unchanged."""
    lua = fresh(STATE % 1)
    mod = lua.eval("import('/mods/supcomap/lua/ap/combat.lua')")
    counts = lua.table(Health=1, Damage=0, Regen=1, Range=0, Vision=1, RateOfFire=0, Mobility=1, BuildRate=1)
    boosted = [250, 2, 2.2, 1.1, 2.2, 99, 11, 1.1, 24, 10, 12]
    for cats in ("LAND TECH1", "LAND COMMAND"):
        bp = tooltip_bp(lua, cats)
        out = mod.BoostedBlueprint(bp, "T1", counts)
        assert other_stats(out) == boosted, (cats, other_stats(out))
        assert other_stats(bp) == [100, 1, 2, 1, 2, 90, 10, 1, 20, 10, 10], other_stats(bp)


def test_tooltip_hook():
    """The tooltip shows the boosted blueprint on this mission's map, and the plain one elsewhere."""
    for map_file, boosted in (("/maps/scca_coop_r01.v0020/scca_coop_r01_scenario.lua", True),
                              ("/maps/scca_coop_r02.v0020/scca_coop_r02_scenario.lua", False)):
        lua = fresh(with_stats(STATE % 1, Health=(1, 0, 0, 0)))
        lua.globals().SCENARIO_FILE = map_file
        # Like FAF's UI: the scenario path is in the game options (there is no .file).
        lua.execute("function SessionGetScenarioInfo() return { Options = { ScenarioFile = SCENARIO_FILE } } end")
        lua.globals().FILES["/lua/ui/game/unitviewdetail.lua"] = (BASE_UNITVIEWDETAIL
                                                                  + read("hook/lua/ui/game/unitviewdetail.lua"))
        uvd = lua.eval("import('/lua/ui/game/unitviewdetail.lua')")
        t1, t2 = tooltip_bp(lua, "LAND TECH1"), tooltip_bp(lua, "LAND TECH2")
        uvd.Show(t1, None, "xxx0001")
        uvd.Show(t2, None, "xxx0002")
        got = [bp.Defense.MaxHealth for bp in uvd.SHOWN_BPS.values()]
        assert got == ([250, 100] if boosted else [100, 100]), (map_file, got)
        assert not any(line.startswith("WARN") for line in logs(lua)), logs(lua)
        assert logs(lua).count("SupComAP: tooltip upgrades %s (map %s, client prepared scca_coop_r01)"
                               % ("on" if boosted else "off", map_file[6:19])) == 1, logs(lua)


def test_combat_on_new_units():
    """Units get the buff as soon as they finish building."""
    lua = fresh(with_combat(STATE % 1, 1))
    unit_class = lua.eval("import('/lua/sim/unit.lua')").Unit
    unit = combat_unit(lua, 1, "AIR TECH1", 300, complete=0)
    lua.globals().setmetatable(unit, lua.table(__index=unit_class))
    unit.complete = 1
    unit.OnStopBeingBuilt(unit, None, "Air")
    assert combat(unit) == (2.5, 2.5, 3.0), combat(unit)


def test_combat_pieces():
    """Each piece raises only its own stat: range and vision by 10% and 20% per copy, at every tier."""
    lua = fresh(with_stats(STATE % 1, Health=(1, 0, 0, 0), Range=(2, 0, 0, 1), Vision=(0, 3, 0, 1)))
    t1 = combat_unit(lua, 1, "LAND TECH1", 100, bp_id="t1")
    t2 = combat_unit(lua, 1, "LAND TECH2", 100, bp_id="t2")
    exp = combat_unit(lua, 1, "LAND EXPERIMENTAL", 100, bp_id="exp")
    t3 = combat_unit(lua, 1, "LAND TECH3", 100, bp_id="t3")
    lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
    assert combat(t1) == (2.5, 1.0, 0.0) and reach(t1) == (1.2, 1.0), (combat(t1), reach(t1))
    assert combat(t2) == (1.0, 1.0, 0.0) and reach(t2) == (1.0, 1.6), (combat(t2), reach(t2))
    assert reach(exp) == (1.1, 1.2), reach(exp)
    assert combat(t3) is None, "no T3 copies"


def test_combat_piece_received():
    """A new piece replaces the buff with one that adds it, and the message lists every stat of the tier."""
    lua = fresh(with_stats(with_received([]), Damage=(0, 1, 0, 0)))
    unit = combat_unit(lua, 1, "LAND TECH2", 1000)
    mod = lua.eval("import('/mods/supcomap/lua/ap/combat.lua')")
    mod.Apply()
    assert combat(unit) == (1.0, 1.5, 0.0) and reach(unit) == (1.0, 1.0)
    update(lua, with_stats(with_received(["'Unlocked: T2 Range Upgrade from Bob'"], 2),
                           Damage=(0, 1, 0, 0), Range=(0, 1, 0, 0)))
    mod.Apply()
    assert combat(unit) == (1.0, 1.5, 0.0) and reach(unit) == (1.1, 1.0), (combat(unit), reach(unit))
    assert shown(lua) == ["Unlocked: T2 Range Upgrade from Bob",
                          "T2 combat upgrades are now +50% damage, +10% range"], shown(lua)


def test_combat_rate_of_fire_and_mobility():
    """Rate of fire shortens the delay between shots by 1/(1 + 20% per copy), mobility adds 10% per copy;
    commanders keep their speed bonus but skip range and rate of fire."""
    lua = fresh(with_stats(STATE % 1, RateOfFire=(1, 2, 0, 0), Mobility=(3, 0, 0, 1), Range=(1, 0, 0, 0)))
    t1 = combat_unit(lua, 1, "LAND TECH1", bp_id="t1")
    t2 = combat_unit(lua, 1, "LAND TECH2", bp_id="t2")
    exp = combat_unit(lua, 1, "LAND EXPERIMENTAL", bp_id="exp")
    acu = combat_unit(lua, 1, "LAND COMMAND", bp_id="acu")
    lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
    assert affect(t1, "RateOfFire", "Mult") == round(1 / 1.2, 6) and affect(t1, "MoveMult", "Mult") == 1.3
    assert affect(t1, "MaxRadius", "Mult") == 1.1
    assert affect(t2, "RateOfFire", "Mult") == round(1 / 1.4, 6) and affect(t2, "MoveMult", "Mult") == 1.0
    assert affect(exp, "MoveMult", "Mult") == 1.1 and affect(exp, "RateOfFire", "Mult") == 1.0
    assert affect(acu, "MoveMult", "Mult") == 1.3
    assert acu.BuffsOf["APCOMBAT"].Affects.RateOfFire is None and acu.BuffsOf["APCOMBAT"].Affects.MaxRadius is None


def test_combat_build_rate():
    """Build rate is the same at every tier; the summary and the message show it once, not per tier."""
    lua = fresh(with_stats(STATE % 1, BuildRate=(2, 2, 2, 2)))
    units = [combat_unit(lua, 1, cats, bp_id=cats) for cats in
             ("LAND TECH1", "LAND TECH2", "STRUCTURE TECH3", "LAND EXPERIMENTAL", "LAND COMMAND", "LAND SUBCOMMANDER")]
    lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
    assert [affect(u, "BuildRate", "Mult") for u in units] == [1.4] * 6
    lines = start_mission(with_stats(with_received([]), BuildRate=(2, 2, 2, 2), Health=(1, 0, 0, 0)))
    assert "T1 & ACU combat upgrades: +150% health" in lines and "Builders have +40% build rate" in lines, lines
    lua = fresh(with_stats(with_received([]), BuildRate=(1, 1, 1, 1)))
    lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
    update(lua, with_stats(with_received(["'Unlocked: Build Rate Upgrade from Bob'"], 2), BuildRate=(2, 2, 2, 2)))
    assert shown(lua) == ["Unlocked: Build Rate Upgrade from Bob", "Builders now have +40% build rate"], shown(lua)


def test_long_lines_wrap():
    """A tier with every stat is split into lines that fit on screen, indented after the first."""
    lines = start_mission(with_stats(with_received([]), Health=(1, 0, 0, 0), Damage=(1, 0, 0, 0), Regen=(1, 0, 0, 0),
                                     Range=(1, 0, 0, 0), Vision=(1, 0, 0, 0), RateOfFire=(1, 0, 0, 0),
                                     Mobility=(1, 0, 0, 0)))
    assert all(len(line) <= 72 for line in lines), lines
    at = next(i for i, line in enumerate(lines) if line.startswith("T1 & ACU combat upgrades:"))
    rest = lines[at + 1:]
    assert len(rest) >= 1 and rest[0].startswith("  +"), lines
    assert lines[at].endswith(",") and rest[-1].endswith("speed"), lines


def test_refuel_keeps_mobility():
    """Refuelling resets an aircraft's speed, and the defaultunits hook gives the upgrade back."""
    lua = fresh(with_stats(STATE % 1, Mobility=(2, 0, 0, 0)))
    lua.globals().FILES["/lua/defaultunits.lua"] = BASE_DEFAULTUNITS + read("hook/lua/defaultunits.lua")
    air = lua.eval("import('/lua/defaultunits.lua')").AirUnit
    unit = combat_unit(lua, 1, "AIR TECH1")
    lua.globals().setmetatable(unit, lua.table(__index=air))
    lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
    unit.Buffs = lua.table(Affects=lua.table(MoveMult=lua.table(x=unit.BuffsOf["APCOMBAT"].Affects.MoveMult)))
    unit.OnGotFuel(unit)
    assert unit.speed == 1.2 and unit.acc == 1.2 and unit.turn == 1.2, (unit.speed, unit.acc, unit.turn)


def test_combat_summary_and_without_copies():
    """The summary lists what each tier adds; with no copies, or in an inactive game, nothing happens."""
    lines = start_mission(with_combat(with_received([]), 1, 0, 2))
    at = lines.index("T1 & ACU combat upgrades: +150% health, +150% damage, +1% regen/s")
    assert lines[at + 1] == "T3 combat upgrades: +50% health, +50% damage, +0.5% regen/s", lines
    for state in (STATE % 1, with_combat((STATE % 1).replace("scca_coop_r01", "scca_coop_r02"), 1, 1, 1, 1)):
        lua = fresh(state)
        unit = combat_unit(lua, 1, "LAND TECH1")
        lua.eval("import('/mods/supcomap/lua/ap/combat.lua')").Apply()
        assert combat(unit) is None, state
    lines = start_mission(with_combat(with_received([])))
    assert not any("Combat" in line for line in lines), lines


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
