-- SupComAP hook (appended to /lua/system/Blueprints.lua).
-- Gives the "Storage Boost" items' extra storage (State.ExtraStorage) by adding it to every commander's
-- (ACU's) built-in mass and energy storage while the blueprints load, before the mission starts.
--
-- Why not brain:GiveStorage in the sim: the army holds only one storage amount, for whichever kind was
-- given last, so giving mass storage wipes the energy storage and the other way round.
--
-- Blueprints load in their own Lua state before the sim exists: there is no import() and no map
-- name yet, so this reads the client's state file itself and can't check it was made for this map.
-- Boosts received during a mission count from the next mission. The commander also starts with its
-- storage full, so the boost is extra starting mass and energy too. Enemy commanders get it as well.

do
    local APBaseModBlueprints = ModBlueprints

    --- True for a commander (ACU) blueprint. Support commanders have SUBCOMMANDER instead.
    local function IsCommander(bp)
        for _, category in pairs(bp.Categories or {}) do
            if category == 'COMMAND' then
                return true
            end
        end
        return false
    end

    --- Adds the extra storage from the client's state file to the commander blueprints.
    local function AddCommanderStorage(all_bps)
        local file = '/mods/supcomap/ap_state.lua'
        if not DiskGetFileInfo(file) then
            return
        end
        local env = {}
        doscript(file, env)
        local extra = env.State and env.State.ExtraStorage
        local mass, energy = extra and extra.Mass or 0, extra and extra.Energy or 0
        if mass <= 0 and energy <= 0 then
            return
        end
        local count = 0
        for _, bp in pairs(all_bps.Unit or {}) do
            if IsCommander(bp) then
                bp.Economy = bp.Economy or {}
                bp.Economy.StorageMass = (bp.Economy.StorageMass or 0) + mass
                bp.Economy.StorageEnergy = (bp.Economy.StorageEnergy or 0) + energy
                count = count + 1
            end
        end
        LOG('SupComAP: added ' .. mass .. ' mass and ' .. energy .. ' energy storage to ' .. count .. ' commanders')
    end

    function ModBlueprints(all_bps)
        APBaseModBlueprints(all_bps)
        local ok, err = pcall(AddCommanderStorage, all_bps)
        if not ok then
            WARN('SupComAP: could not add the extra storage: ' .. tostring(err))
        end
    end
end
