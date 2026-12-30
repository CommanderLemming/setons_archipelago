-- SupComAP hook (appended to /lua/SimObjectives.lua).
-- Every objective is created through AddObjective; attach a result callback that reports
-- completed objectives by their ScenarioInfo key (M1P2, M3S1, ...), as listed in missions.json.

do
    local AP = import('/mods/supcomap/lua/ap/core.lua')
    local APBaseAddObjective = AddObjective

    -- Objectives only one faction gets have it in their name: M3S1Cybran and M3S1Aeon are different.
    local SUFFIXES = { 'UEF', 'Cybran', 'Aeon' }

    --- Finds the key the map script stored an objective under, e.g. 'M1P2'. Extra text in the name
    --- ('M1P2Objective') is dropped, like norm_key() in tools/extract_faf_data.py does.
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

    --- Writes the APLOG-OBJ line that the client turns into a check.
    local function Report(objective)
        -- An objective can complete while it is being created, before the map script stores
        -- it in ScenarioInfo, so look the key up a tick later.
        WaitTicks(1)
        local key = FindKey(objective)
        local title = string.gsub(tostring(objective.Title or ''), '^<LOC [^>]*>', '')
        AP.Log('OBJ ' .. AP.MapKey() .. ' ' .. (key or '?') .. ' ' .. title)
    end

    --- Creates the objective as usual, then reports it once it is completed. Failing it reports nothing.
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

    -- FAF bug: Protect fills in ExpireResult = 'complete' only after its timer has read it, so the
    -- objective fails when the time runs out even if every unit survived. Vaccine (E04) then restarts its
    -- radar timer forever and can't be won. Fill it in first; losing a unit still fails the objective.
    local APBaseProtect = Protect
    function Protect(objType, complete, title, description, target)
        if AP.Active() and target and target.Timer and not target.ExpireResult then
            target.ExpireResult = 'complete'
        end
        return APBaseProtect(objType, complete, title, description, target)
    end
end
