-- SupComAP core: state from the client, map identity, faction remapping and logging.
--
-- The client writes /mods/supcomap/ap_state.lua (a Lua file defining `State = { ... }`).
-- The mod talks back by writing "APLOG-..." lines to the game log, which the client tails.

local STATE_FILE = '/mods/supcomap/ap_state.lua'

-- Client faction numbers (match the client and apworld): 0 UEF, 1 Cybran, 2 Aeon, 3 Seraphim.
local FACTION_KEYS = { [0] = 'uef', [1] = 'cybran', [2] = 'aeon', [3] = 'sera' }

local state = nil
local mapKey = nil

function Log(msg)
    LOG('APLOG-' .. msg)
end

--- Map folder without version, e.g. 'scca_coop_r01'.
function MapKey()
    if not mapKey then
        local file = string.lower(ScenarioInfo.Options.ScenarioFile or ScenarioInfo.file or '')
        local folder = string.match(file, '^/maps/([^/]+)/') or file
        mapKey = string.gsub(folder, '%.v%d+$', '')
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

function FactionKey()
    local s = GetState()
    return s and FACTION_KEYS[s.Faction or 1] or 'cybran'
end

local factionMap = nil
--- Cybran blueprint id -> the chosen faction's equivalent (or nil if none / playing Cybran).
function SwapId(id)
    local fac = FactionKey()
    if fac == 'cybran' or type(id) ~= 'string' then
        return nil
    end
    if not factionMap then
        factionMap = import('/mods/supcomap/lua/ap/factionmap.lua').Map
    end
    local row = factionMap[string.lower(id)]
    return row and row[fac]
end

--- Is `army` (index or name) the human player's army?
function IsHuman(army)
    if type(army) == 'string' then
        return string.sub(army, 1, 6) == 'Player'
    end
    local brain = ArmyBrains[army]
    return brain ~= nil and brain.Name ~= nil and string.sub(brain.Name, 1, 6) == 'Player'
end

--- Calls fn(entry) for every unit entry (not group) in a save-file unit tree.
function ForEachSaveUnit(node, fn)
    if type(node) ~= 'table' then return end
    if node.Units then
        for _, child in pairs(node.Units) do
            ForEachSaveUnit(child, fn)
        end
    elseif node.type and node.type ~= 'GROUP' then
        fn(node)
    end
end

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

--- Rewrites every unit of the player's army in the save data to the chosen faction.
--- Returns how many units were swapped.
function SwapPlayerSaveUnits()
    local armyData = Scenario and Scenario.Armies and Scenario.Armies.Player1
    local swapped = 0
    if armyData then
        ForEachSaveUnit(armyData.Units, function(entry)
            local new = SwapId(entry.type)
            if new then
                entry.type = new
                swapped = swapped + 1
            end
        end)
    end
    return swapped
end

function PlayerArmy()
    if ScenarioInfo.HumanPlayers and ScenarioInfo.HumanPlayers.Player1 then
        return ScenarioInfo.HumanPlayers.Player1
    end
    return GetArmyBrain('Player1'):GetArmyIndex()
end
