-- SupComAP core: state from the client, map identity, faction remapping and logging.
--
-- The client writes /mods/supcomap/ap_state.lua (a Lua file defining `State = { ... }`).
-- The mod talks back by writing "APLOG-..." lines to the game log, which the client tails.

local STATE_FILE = '/mods/supcomap/ap_state.lua'

-- Client faction numbers (match the client and apworld): 0 UEF, 1 Cybran, 2 Aeon, 3 Seraphim.
local FACTION_KEYS = { [0] = 'uef', [1] = 'cybran', [2] = 'aeon', [3] = 'seraphim' }
-- Each faction's name as shown to the player.
FACTION_NAMES = { uef = 'UEF', cybran = 'Cybran', aeon = 'Aeon', seraphim = 'Seraphim' }
-- Each faction's category name, as scripts and blueprints write it: categories.UEF * categories.ENGINEER.
FACTION_CATEGORIES = { uef = 'UEF', cybran = 'CYBRAN', aeon = 'AEON', seraphim = 'SERAPHIM' }

-- Remembered after the first use: the client's state (false = there is none) and this map's key.
local state = nil
local mapKey = nil

--- Writes a line the client looks for in the game log.
function Log(msg)
    LOG('APLOG-' .. msg)
end

--- Map folder without version, e.g. 'scca_coop_r01', from a scenario file path.
function MapKeyOf(file)
    file = string.lower(file or '')
    local folder = string.match(file, '^/maps/([^/]+)/') or file
    return (string.gsub(folder, '%.v%d+$', ''))
end

--- This mission's map folder without version, e.g. 'scca_coop_r01'.
function MapKey()
    if not mapKey then
        mapKey = MapKeyOf(ScenarioInfo.Options.ScenarioFile or ScenarioInfo.file)
    end
    return mapKey
end

--- Reads the state file; returns the State table or nil. Never raises.
function ReadState()
    if not DiskGetFileInfo(STATE_FILE) then
        return nil
    end
    local env = {}
    local ok, err = pcall(doscript, STATE_FILE, env)
    if not ok then
        WARN('SupComAP: could not read ' .. STATE_FILE .. ': ' .. tostring(err))
        return nil
    end
    return env.State
end

--- The state loaded at mission start (cached). Use Refresh() to pick up client changes.
function GetState()
    if state == nil then
        state = ReadState() or false
    end
    return state or nil
end

--- Re-reads the state file. Returns true if it changed (Seq differs).
function Refresh()
    local new = ReadState()
    if new and state and new.Map == state.Map and new.Seq ~= state.Seq then
        state = new
        return true
    end
    return false
end

--- True when the client prepared this exact map: only then does the mod change the game.
function Active()
    local s = GetState()
    return s ~= nil and s.Map == MapKey()
end

--- The faction the player has in this mission: 'uef', 'cybran', 'aeon' or 'seraphim'.
function FactionKey()
    local s = GetState()
    return s and FACTION_KEYS[s.Faction or 1] or 'cybran'
end

--- Forged Alliance missions let the player pick a faction, so they differ from the older ones.
function IsForgedAlliance()
    return string.sub(MapKey(), 1, 5) == 'x1ca_'
end

-- Blueprint id prefixes of each faction's units (support factories start with z).
local PREFIXES = {
    uef = { ue = true, xe = true, de = true, ze = true },
    cybran = { ur = true, xr = true, dr = true, zr = true },
    aeon = { ua = true, xa = true, da = true, za = true },
}
-- Letter in the map name (scca_coop_e01) -> the faction that campaign was written for.
local CAMPAIGNS = { e = 'uef', r = 'cybran', a = 'aeon' }

--- The faction the mission was written for ('uef', 'cybran' or 'aeon'), if the player has another.
--- nil for Forged Alliance missions and when the player has the mission's own faction.
local function SwappedFrom()
    local own = CAMPAIGNS[string.match(MapKey(), '^scca_coop_(%a)%d') or '']
    if own and own ~= FactionKey() then
        return own
    end
    return nil
end

--- The mission's own faction category name (UEF in a UEF mission) -> the chosen faction's (e.g. CYBRAN).
--- Scripts use it to find the player's units, like Snow Blind's "engineer at the station" trigger.
--- Other factions' names are unchanged: those mean enemies or allies.
function SwapFactionCategory(name)
    local own = SwappedFrom()
    if own and name == FACTION_CATEGORIES[own] then
        return FACTION_CATEGORIES[FactionKey()]
    end
    return nil
end

-- The table in factionmap.lua, loaded when it is first needed.
local factionMap = nil
--- Blueprint id of the mission's own faction -> the chosen faction's equivalent. nil if there is none,
--- if the unit is another faction's (enemies and allies keep theirs) or if nothing needs swapping.
function SwapId(id)
    local own = SwappedFrom()
    local fac = FactionKey()
    if not own or type(id) ~= 'string' then
        return nil
    end
    id = string.lower(id)
    if not PREFIXES[own][string.sub(id, 1, 2)] then
        return nil
    end
    if not factionMap then
        factionMap = import('/mods/supcomap/lua/ap/factionmap.lua').Map
    end
    local row = factionMap[id]
    return row and row[fac]
end

-- Each faction's commander (ACU), the unit the player starts with.
local COMMANDERS = { uef = 'uel0001', cybran = 'url0001', aeon = 'ual0001', seraphim = 'xsl0001' }
-- The save of a Forged Alliance mission has one commander per faction; the script spawns one of them.
local PLAYER_COMMANDERS = { UEFPlayer = true, CybranPlayer = true, AeonPlayer = true }

--- Is `army` (index or name) the human player's army?
function IsHuman(army)
    if type(army) == 'string' then
        return string.sub(army, 1, 6) == 'Player'
    end
    local brain = ArmyBrains[army]
    return brain ~= nil and brain.Name ~= nil and string.sub(brain.Name, 1, 6) == 'Player'
end

-- A map's save file lists each army's starting units as a tree: groups hold other groups and units.

--- Calls fn(entry, name) for every unit entry (not group) in a save-file unit tree.
function ForEachSaveUnit(node, fn, name)
    if type(node) ~= 'table' then return end
    if node.Units then
        for childName, child in pairs(node.Units) do
            ForEachSaveUnit(child, fn, childName)
        end
    elseif node.type and node.type ~= 'GROUP' then
        fn(node, name)
    end
end

--- Searches a save-file unit tree for the unit with this name. Returns its entry or nil.
local function FindSaveUnit(node, name)
    if type(node) ~= 'table' or not node.Units then return nil end
    for childName, child in pairs(node.Units) do
        if childName == name and not child.Units then
            return child
        end
        local found = FindSaveUnit(child, name)
        if found then return found end
    end
    return nil
end

--- Blueprint id of a named unit in an army's save data, e.g. ('Player1', 'Jericho').
function SaveUnitType(army, name)
    local armyData = Scenario and Scenario.Armies and Scenario.Armies[army]
    local entry = armyData and FindSaveUnit(armyData.Units, name)
    return entry and string.lower(entry.type)
end

--- Rewrites the player's units in the save data to the chosen faction. In Forged Alliance missions that
--- is only the commander: whichever one the script spawns, it is the chosen faction's.
--- Returns how many units were swapped.
function SwapPlayerSaveUnits()
    local armyData = Scenario and Scenario.Armies and Scenario.Armies.Player1
    local swapped = 0
    if armyData then
        ForEachSaveUnit(armyData.Units, function(entry, name)
            local new
            if IsForgedAlliance() then
                new = PLAYER_COMMANDERS[name] and COMMANDERS[FactionKey()]
            else
                new = SwapId(entry.type)
            end
            if new then
                entry.type = new
                swapped = swapped + 1
            end
        end)
    end
    return swapped
end

--- Army number of the human player. Only solo play is supported, so that is always Player1 (FAF's
--- co-op lobby fills in HumanPlayers; GetArmyBrain covers games without it).
function PlayerArmy()
    if ScenarioInfo.HumanPlayers and ScenarioInfo.HumanPlayers.Player1 then
        return ScenarioInfo.HumanPlayers.Player1
    end
    return GetArmyBrain('Player1'):GetArmyIndex()
end

--- True for a living unit of the player's that is fully built: the only ones the mod's buffs go on.
function IsFinishedPlayerUnit(unit)
    return not unit.Dead and (unit.Army or unit:GetArmy()) == PlayerArmy() and unit:GetFractionComplete() >= 1
end

--- The player's army brain and every unit it has, finished or not.
function PlayerUnits()
    local brain = ArmyBrains[PlayerArmy()]
    return brain, brain:GetListOfUnits(categories.ALLUNITS, false) or {}
end
