-- SupComAP hook (appended to /lua/ScenarioFramework.lua, after the FAF co-op hook).
-- Takes over the human army's unit/enhancement restrictions and reports mission victory.

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')

    local APBaseAddRestriction = AddRestriction
    local APBaseRemoveRestriction = RemoveRestriction
    local APBaseRestrictEnhancements = RestrictEnhancements
    local APBasePlayUnlockDialogue = PlayUnlockDialogue
    local APBaseEndOperation = EndOperation
    local apApplying = false

    --- Runs fn with the mod's own restriction changes allowed through.
    function APRestrict(fn)
        apApplying = true
        local ok, err = pcall(fn)
        apApplying = false
        if not ok then
            WARN('SupComAP: applying restrictions failed: ' .. tostring(err))
        end
    end

    local function Blocked(army)
        return not apApplying and AP.Active() and AP.IsHuman(army)
    end

    function AddRestriction(army, cats)
        if Blocked(army) then return end
        return APBaseAddRestriction(army, cats)
    end

    function RemoveRestriction(army, cats, isSilent)
        if Blocked(army) then return end
        return APBaseRemoveRestriction(army, cats, isSilent)
    end

    -- Enhancement restrictions are global; only the player can choose enhancements.
    function RestrictEnhancements(enhancements)
        if not apApplying and AP.Active() then return end
        return APBaseRestrictEnhancements(enhancements)
    end

    -- "New units available" would be misleading: unlocks come from the multiworld.
    function PlayUnlockDialogue()
        if AP.Active() then return end
        return APBasePlayUnlockDialogue()
    end

    -- Forged Alliance scripts spawn the commander and pick dialogue and objectives by faction. Give them
    -- the multiworld's faction, whatever the lobby says. They have no Seraphim player (no commander would
    -- spawn), so they are told it is Cybran; the commander itself is swapped in the save data.
    local APBaseGetLeaderAndLocalFactions = GetLeaderAndLocalFactions
    function GetLeaderAndLocalFactions()
        if AP.Active() and AP.IsForgedAlliance() then
            local faction = AP.FactionKey()
            if faction == 'sera' then faction = 'cybran' end
            ScenarioInfo.LeaderFaction = faction
            ScenarioInfo.LocalFaction = faction
            return faction, faction
        end
        return APBaseGetLeaderAndLocalFactions()
    end

    -- Player units are swapped to the chosen faction (see simInit hook), so preset
    -- enhancements from the Cybran original (e.g. R06's Jericho) may not exist on them.
    local APBaseSpawnCommander = SpawnCommander
    function SpawnCommander(brain, unit, effect, name, pauseAtDeath, deathTrigger, enhancements)
        if enhancements and AP.Active() and AP.IsHuman(brain) then
            local bpId = AP.SaveUnitType(brain, unit)
            local bp = bpId and __blueprints[bpId]
            if bp then
                local kept = {}
                for _, enh in ipairs(enhancements) do
                    if bp.Enhancements and bp.Enhancements[enh] then
                        table.insert(kept, enh)
                    end
                end
                enhancements = kept
            end
        end
        return APBaseSpawnCommander(brain, unit, effect, name, pauseAtDeath, deathTrigger, enhancements)
    end

    function EndOperation(success, allPrimary, allSecondary, allBonus)
        if success and AP.Active() then
            AP.Log('WIN ' .. AP.MapKey())
        end
        return APBaseEndOperation(success, allPrimary, allSecondary, allBonus)
    end
end
