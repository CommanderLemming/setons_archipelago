-- Raises the player's max mass and energy storage by what the multiworld gives (State.ExtraStorage,
-- worked out by the client from the "Storage Boost" items received).
--
-- brain:GiveStorage adds to the army's storage rather than setting it, so the amount already given is
-- kept on the brain and only the difference is given. Being on the brain, it is saved with the game,
-- so loading a save doesn't give it twice. restrictions.RefreshThread calls Apply() every 5 seconds.

local AP = import('/mods/supcomap/lua/ap/core.lua')

local TYPES = { 'Mass', 'Energy' }

--- The extra storage the player should have, as { Mass = n, Energy = n }, or nil if the client doesn't
--- send it (older clients).
function Desired()
    local state = AP.GetState()
    return state and state.ExtraStorage
end

--- Gives the player any extra storage they should have but don't yet. Returns true if it gave some.
function Apply()
    local wanted = Desired()
    if not wanted or not AP.Active() then
        return false
    end
    local brain = ArmyBrains[AP.PlayerArmy()]
    brain.APStorageGiven = brain.APStorageGiven or { Mass = 0, Energy = 0 }
    local given = brain.APStorageGiven
    local changed = false
    for _, kind in ipairs(TYPES) do
        local more = (wanted[kind] or 0) - given[kind]
        if more > 0 then
            brain:GiveStorage(kind, more)
            given[kind] = given[kind] + more
            changed = true
        end
    end
    if changed then
        AP.Log('STORAGE ' .. AP.MapKey() .. ' ' .. tostring(given.Mass) .. ' ' .. tostring(given.Energy))
    end
    return changed
end
