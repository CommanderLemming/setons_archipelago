-- SupComAP hook (appended to /lua/simInit.lua, after the FAF co-op hook).
-- Runs while the mission loads: swaps the player's units, applies the unlocks, unit cap, resource
-- efficiency and combat upgrades, and shows the first messages. Extra storage is added to the
-- commander blueprints before this (hook/lua/system/Blueprints.lua).

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')

    -- The save data is loaded here, before any unit exists: swap the player's units
    -- (commander, starting base) to the chosen faction.
    local APBaseSetupSession = SetupSession
    function SetupSession()
        APBaseSetupSession()
        if AP.Active() then
            local swapped = AP.SwapPlayerSaveUnits()
            LOG('SupComAP: ' .. AP.MapKey() .. ' as ' .. AP.FactionKey() .. ', swapped ' .. swapped .. ' player units')
        end
    end

    -- Runs just before the map script sets up the mission. If the client prepared this map, the mod
    -- switches itself on; otherwise the mission plays as normal and a message says why.
    local APBaseBeginSessionMapSetup = BeginSessionMapSetup
    function BeginSessionMapSetup()
        local state = AP.GetState()
        local Messages = import('/mods/supcomap/lua/ap/messages.lua')
        if AP.Active() then
            -- The client only counts checks that follow a START line carrying its seed tag.
            AP.Log('START ' .. AP.MapKey() .. ' ' .. tostring(state.Faction) .. ' ' .. tostring(state.Seed))
            -- Apply unlocks before OnPopulate so the script's own restriction setup is moot.
            local Restrictions = import('/mods/supcomap/lua/ap/restrictions.lua')
            Restrictions.Apply()
            APBaseBeginSessionMapSetup()
            import('/mods/supcomap/lua/ap/unitcap.lua').Apply()
            import('/mods/supcomap/lua/ap/efficiency.lua').Apply()
            import('/mods/supcomap/lua/ap/combat.lua').Apply()
            ForkThread(Restrictions.RefreshThread)
            Messages.AnnounceActive()
        else
            local reason = state and ('the client prepared ' .. tostring(state.Map) .. ', not this map')
                or 'no state from the client (connect the SupComAP client and pick this mission first)'
            WARN('SupComAP: inactive for ' .. AP.MapKey() .. ': ' .. reason)
            AP.Log('INACTIVE ' .. AP.MapKey())
            APBaseBeginSessionMapSetup()
            Messages.AnnounceInactive(reason)
        end
    end
end
