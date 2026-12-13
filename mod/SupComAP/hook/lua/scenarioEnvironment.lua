-- SupComAP hook (appended to /lua/scenarioEnvironment.lua).
-- The map's save and script files are loaded into this module, so anything defined here is
-- in place before the map script runs.

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')

    if AP.Active() then
        local state = AP.GetState()

        -- Difficulty from the multiworld; set before the script reads it at load time.
        if state.Difficulty then
            ScenarioInfo.Options.Difficulty = state.Difficulty
        end

        -- Faction remap: each SCCA mission is written for one faction, so objectives and triggers
        -- name that faction's units (e.g. categories.urb1103 = Cybran mass extractor). The map script
        -- sees a `categories` table where each of those ids also matches the chosen faction's
        -- equivalent. Every other id (enemies, allies, CATEGORY names) is unchanged, and so is
        -- everything in Forged Alliance missions, which work for any faction.
        -- `categories` holds the game's unit sets; adding two gives a set that matches either. Each id
        -- is worked out the first time the script asks for it, then remembered in `cache`.
        local realCategories = categories
        local cache = {}
        categories = setmetatable({}, {
            __index = function(_, key)
                local cat = cache[key]
                if cat == nil then
                    cat = realCategories[key]
                    local alt = cat and AP.SwapId(key)
                    if alt and realCategories[alt] then
                        cat = cat + realCategories[alt]
                    end
                    cache[key] = cat or false
                end
                return cat or nil
            end,
        })
    end
end
