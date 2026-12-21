-- SupComAP hook (appended to /lua/ui/game/unitviewdetail.lua).
-- The detailed unit tooltip (shown when hovering a unit in the build menu) prints health, regen, speed,
-- vision, build rate and weapon stats straight from the blueprint, so it never showed the combat
-- upgrades (lua/ap/combat.lua). This
-- shows it a copy of the blueprint with the player's upgrades for that unit's tier worked in.
--
-- The UI runs in its own Lua state, apart from the sim, so it reads the client's state file itself. It
-- does so on every hover (the file is small), so upgrades received mid-mission show at once. The build
-- menu only ever lists the player's own units, which are the ones that get the upgrades.

do
    local APBaseShow = Show
    local APLoggedMap = false

    --- The blueprint to show: bp boosted by the player's upgrades, or bp itself when nothing applies.
    local function APBoosted(bp)
        local core = import('/mods/supcomap/lua/ap/core.lua')
        local combat = import('/mods/supcomap/lua/ap/combat.lua')
        local state = core.ReadState()
        if not bp or not state or not state.CombatUpgrades then
            return bp
        end
        -- The scenario path is in the game options, as in the sim (core.MapKey).
        local info = SessionGetScenarioInfo() or {}
        local map = core.MapKeyOf((info.Options and info.Options.ScenarioFile) or info.file)
        if not APLoggedMap then
            APLoggedMap = true
            LOG('SupComAP: tooltip upgrades ' .. (state.Map == map and 'on' or 'off') .. ' (map ' .. tostring(map)
                .. ', client prepared ' .. tostring(state.Map) .. ')')
        end
        if state.Map ~= map then
            return bp
        end
        local tier = combat.TierOfBlueprint(bp)
        if not tier then
            return bp
        end
        local counts = combat.TierCounts(state.CombatUpgrades, tier)
        if not combat.LevelKey(counts) then
            return bp
        end
        return combat.BoostedBlueprint(bp, tier, counts)
    end

    function Show(bp, builderUnit, bpID)
        local ok, boosted = pcall(APBoosted, bp)
        if not ok then
            WARN('SupComAP: could not show the combat upgrades in the tooltip: ' .. tostring(boosted))
            boosted = bp
        end
        return APBaseShow(boosted, builderUnit, bpID)
    end
end
