-- Applies the player's Archipelago unlocks as build restrictions.
-- Based on original work by Qsfff (BuildCategories / UnlockRestriction).
--
-- Everything is restricted, then the basic set and every received unit are allowed again.
-- The map script's own restriction calls on the human army are ignored (see the
-- ScenarioFramework hook), so this is the only place that changes them.

local AP = import('/mods/supcomap/lua/ap/core.lua')
local Messages = import('/mods/supcomap/lua/ap/messages.lua')

--- Adds unit ids to a category set (nil = empty) and returns it. Ids the game doesn't know are skipped.
local function AddIds(cats, ids)
    for _, id in ipairs(ids or {}) do
        local c = categories[string.lower(id)]
        if c then
            cats = cats and (cats + c) or c
        else
            WARN('SupComAP: unknown unit id ' .. tostring(id))
        end
    end
    return cats
end

--- Sets what the player can build to the basic units plus everything received so far.
function Apply()
    local state = AP.GetState()
    if not state then return end

    local SF = import('/lua/scenarioframework.lua')
    local army = AP.PlayerArmy()
    local allowed = AddIds(nil, import('/mods/supcomap/lua/ap/basic_unlocks.lua').Units)
    allowed = AddIds(allowed, state.Units)

    SF.APRestrict(function()
        SF.AddRestriction(army, categories.ALLUNITS)
        if allowed then
            SF.RemoveRestriction(army, allowed, true)
        end
        SF.RestrictEnhancements(state.Enhancements or {})
    end)
    -- Don't call SF.RefreshRestrictions here: it also restricts an HQ factory that is still being
    -- built or upgraded, and FAF never lifts that when the HQ finishes (only for support factories),
    -- so the HQ couldn't build its own tier. FAF keeps support factories up to date itself.
    AP.Log('UNLOCKS ' .. AP.MapKey() .. ' ' .. tostring(state.Seq))
end

--- Length of a list that may be missing.
local function Count(list)
    return table.getn(list or {})
end

--- If the client changed the state file, applies new unlocks and announces what happened.
function CheckForChanges()
    local old = AP.GetState()
    if AP.Refresh() then
        local new = AP.GetState()
        -- Most changes are only announcements; re-applying locks and unlocks the whole build menu.
        if Count(new.Units) ~= Count(old.Units) or Count(new.Enhancements) ~= Count(old.Enhancements) then
            Apply()
        end
        Messages.AnnounceNew(old, new)
    end
end

--- Checks for news from the client every 5 seconds, for as long as the mission runs. Also puts the unit
--- cap back to the multiworld's, whatever changed it (a new item, the mission script or the lobby),
--- gives any new extra storage, and the resource efficiency and combat upgrade buffs to units that don't
--- have them yet.
function RefreshThread()
    local UnitCap = import('/mods/supcomap/lua/ap/unitcap.lua')
    local Storage = import('/mods/supcomap/lua/ap/storage.lua')
    local Efficiency = import('/mods/supcomap/lua/ap/efficiency.lua')
    local Combat = import('/mods/supcomap/lua/ap/combat.lua')
    while true do
        UnitCap.Apply()
        Storage.Apply()
        Efficiency.Apply()
        Combat.Apply()
        WaitSeconds(5)
        CheckForChanges()
    end
end
