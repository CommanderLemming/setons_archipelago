-- SupComAP hook (appended to /lua/ScenarioFramework.lua, after the FAF co-op hook).
-- Takes over the human army's unit/enhancement restrictions and unit cap, and reports mission victory.
--
-- How hooks work: the game adds this file to the end of its own file of the same name. Each function here
-- keeps the game's version in an APBase... variable, replaces it, and calls the original when needed.

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')

    -- The game's own versions of the functions replaced below.
    local APBaseAddRestriction = AddRestriction
    local APBaseRemoveRestriction = RemoveRestriction
    local APBaseRestrictEnhancements = RestrictEnhancements
    local APBasePlayUnlockDialogue = PlayUnlockDialogue
    local APBaseEndOperation = EndOperation
    -- True while the mod itself is changing restrictions.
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

    --- True if a restriction change comes from the map script and targets the player. The multiworld
    --- decides what the player can build, so those are ignored.
    local function Blocked(army)
        return not apApplying and AP.Active() and AP.IsHuman(army)
    end

    -- Forbids units for an army. Other armies than the player's keep what the map script asks for.
    function AddRestriction(army, cats)
        if Blocked(army) then return end
        return APBaseAddRestriction(army, cats)
    end

    -- Allows units again. Map scripts do this as the mission goes on.
    function RemoveRestriction(army, cats, isSilent)
        if Blocked(army) then return end
        return APBaseRemoveRestriction(army, cats, isSilent)
    end

    -- Enhancement restrictions are global; only the player can choose enhancements.
    function RestrictEnhancements(enhancements)
        if not apApplying and AP.Active() then return end
        return APBaseRestrictEnhancements(enhancements)
    end

    -- Mission scripts raise the unit cap as the mission goes on. The multiworld decides the player's cap,
    -- so theirs is ignored and the multiworld's is set again. Without a cap from the client (older seeds),
    -- the script's cap is used.
    local APBaseSetSharedUnitCap = SetSharedUnitCap
    function SetSharedUnitCap(number)
        if import('/mods/supcomap/lua/ap/unitcap.lua').Apply() then return end
        return APBaseSetSharedUnitCap(number)
    end

    -- "New units available" would be misleading: unlocks come from the multiworld.
    function PlayUnlockDialogue()
        if AP.Active() then return end
        return APBasePlayUnlockDialogue()
    end

    -- Forged Alliance scripts spawn the commander and pick dialogue and objectives by faction. Give them
    -- the multiworld's faction, whatever the lobby says. They have no Seraphim player (no commander would
    -- spawn), so they are told it is Aeon; the commander itself is swapped in the save data.
    local APBaseGetLeaderAndLocalFactions = GetLeaderAndLocalFactions
    function GetLeaderAndLocalFactions()
        if AP.Active() and AP.IsForgedAlliance() then
            local faction = AP.FactionKey()
            if faction == 'sera' then faction = 'aeon' end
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
            -- Look up the unit that will really spawn, and keep only the enhancements it has.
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

    -- Runs when the mission ends. A win is the "Mission Complete" check and unlocks the next missions.
    function EndOperation(success, allPrimary, allSecondary, allBonus)
        if success and AP.Active() then
            AP.Log('WIN ' .. AP.MapKey())
        end
        return APBaseEndOperation(success, allPrimary, allSecondary, allBonus)
    end
end
