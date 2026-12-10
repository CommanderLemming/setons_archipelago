-- SupComAP hook (appended to /lua/SimObjectives.lua).
-- Every objective is created through AddObjective; attach a result callback that reports
-- completed objectives by their ScenarioInfo key (M1P2, M3S1, ...), as listed in missions.json.

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')
    local APBaseAddObjective = AddObjective

    local function FindKey(objective)
        for k, v in pairs(ScenarioInfo) do
            if v == objective and type(k) == 'string' then
                local key = string.match(k, '^(M%d+[PSBH]%d+)')
                if key then return key end
            end
        end
        return nil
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
        end
        return objective
    end
end
