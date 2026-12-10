-- SupComAP hook (appended to /lua/simInit.lua, after the FAF co-op hook).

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

    local APBaseBeginSessionMapSetup = BeginSessionMapSetup
    function BeginSessionMapSetup()
        local state = AP.GetState()
        if AP.Active() then
            -- The client only counts checks that follow a START line carrying its seed tag.
            AP.Log('START ' .. AP.MapKey() .. ' ' .. tostring(state.Faction) .. ' ' .. tostring(state.Seed))
            local army = AP.PlayerArmy()
            if state.Color then
                SetArmyColor(army, state.Color[1], state.Color[2], state.Color[3])
            end
            -- Apply unlocks before OnPopulate so the script's own restriction setup is moot.
            local Restrictions = import('/mods/supcomap/lua/ap/restrictions.lua')
            Restrictions.Apply()
            APBaseBeginSessionMapSetup()
            ForkThread(Restrictions.RefreshThread)
        else
            local reason = state and ('the client prepared ' .. tostring(state.Map) .. ', not this map')
                or 'no state from the client (connect the SupComAP client and pick this mission first)'
            WARN('SupComAP: inactive for ' .. AP.MapKey() .. ': ' .. reason)
            AP.Log('INACTIVE ' .. AP.MapKey())
            APBaseBeginSessionMapSetup()
            ForkThread(function()
                WaitSeconds(5)
                import('/lua/scenarioframework.lua').SimAnnouncement('Archipelago inactive', reason)
            end)
        end
    end
end
