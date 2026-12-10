-- Applies the player's Archipelago unlocks as build restrictions.
-- Based on original work by Qsfff (BuildCategories / UnlockRestriction).
--
-- Everything is restricted, then the basic set and every received unit are allowed again.
-- The map script's own restriction calls on the human army are ignored (see the
-- ScenarioFramework hook), so this is the only place that changes them.

local AP = import('/mods/supcomap/lua/ap/core.lua')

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
    SF.RefreshRestrictions(army)
    AP.Log('UNLOCKS ' .. AP.MapKey() .. ' ' .. tostring(state.Seq))
end

--- Re-reads the state file every 30 s and re-applies unlocks when the client changed it.
function RefreshThread()
    while true do
        WaitSeconds(30)
        if AP.Refresh() then
            Apply()
        end
    end
end
