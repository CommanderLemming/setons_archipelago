-- SupComAP hook (appended to /lua/SimObjectives.lua).
-- Every objective is created through AddObjective; attach a result callback that reports
-- completed objectives by their ScenarioInfo key (M1P2, M3S1, ...), as listed in missions.json.

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')
    local APBaseAddObjective = AddObjective

    -- Objectives only one faction gets have it in their name: M3S1Cybran and M3S1Aeon are different.
    local SUFFIXES = { 'UEF', 'Cybran', 'Aeon' }

    local function FindKey(objective)
        local found = nil
        for k, v in pairs(ScenarioInfo) do
            if v == objective and type(k) == 'string' then
                local _, last, key = string.find(k, '^(M%d+[PSBH]%d+)')
                if key then
                    for _, suffix in ipairs(SUFFIXES) do
                        if string.sub(k, last + 1, last + string.len(suffix)) == suffix then
                            key = key .. suffix
                        end
                    end
                    -- Forge stores one objective as both M2P1 and M3P1; missions.json has the first.
                    if not found or key < found then found = key end
                end
            end
        end
        return found
    end

    local function Report(objective)
        -- An objective can complete while it is being created, before the map script stores
        -- it in ScenarioInfo, so look the key up a tick later.
        WaitTicks(1)
        local key = FindKey(objective)
        local title = string.gsub(tostring(objective.Title or ''), '^<LOC [^>]*>', '')
        AP.Log('OBJ ' .. AP.MapKey() .. ' ' .. (key or '?') .. ' ' .. title)
    end

    function AddObjective(objType, complete, title, description, actionImage, target, isLoading, loadedTag)
        local objective = APBaseAddObjective(objType, complete, title, description, actionImage, target, isLoading, loadedTag)
        if objective and objective.AddResultCallback and AP.Active() then
            objective:AddResultCallback(function(success)
                if success then
                    ForkThread(Report, objective)
                end
            end)
            -- Some are added as already complete (Forge M3B2, Snow Blind M1S1); no callback comes then.
            if complete == 'complete' then
                ForkThread(Report, objective)
            end
        end
        return objective
    end
end
