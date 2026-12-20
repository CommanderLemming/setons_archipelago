-- Sets the player's unit cap to the one the multiworld gives (State.UnitCap, worked out by the client).
--
-- Mission scripts set their own caps as the mission goes on (ScenarioFramework.SetSharedUnitCap). The
-- ScenarioFramework hook sends those here instead, and restrictions.RefreshThread calls Apply() every
-- 5 seconds, which also puts the cap back if anything else changed it.

local AP = import('/mods/supcomap/lua/ap/core.lua')

--- The unit cap the player should have, or nil if the client doesn't set one (older seeds).
function Desired()
    local state = AP.GetState()
    return state and state.UnitCap
end

--- Sets the player's unit cap if it isn't what the multiworld says. Returns true if the mod sets the cap.
function Apply()
    local cap = Desired()
    if not cap or not AP.Active() then
        return false
    end
    local army = AP.PlayerArmy()
    if GetArmyUnitCap(army) ~= cap then
        SetArmyUnitCap(army, cap)
        AP.Log('UNITCAP ' .. AP.MapKey() .. ' ' .. tostring(cap))
    end
    return true
end
