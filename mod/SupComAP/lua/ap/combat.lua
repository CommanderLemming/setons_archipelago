-- Combat upgrades: buffs the max health, health regen, weapon damage, weapon range, vision, rate of fire,
-- speed and build rate of the player's units and structures, by tier, from the combat upgrade items the
-- multiworld gives (State.CombatUpgrades: copies received per stat and tier, counted by the client). A
-- "Combat Upgrade" item counts as one copy of each of health, damage and regen; a piece like
-- "T2 Range Upgrade" as one of its stat; "Build Rate Upgrade" as one copy of build rate at every tier.
--
-- Per copy: health and damage, T1 units and the ACU +150%, T2 +50%, T3 and SACUs +25%, experimentals
-- +20%; regen of 1%, 0.5%, 0.25% and 0.2% of base max health per second; for every tier, range +10%,
-- vision +20%, rate of fire +20%, speed (with acceleration and turning) +10% and build rate +20%.
-- Copies add up (3 copies of T2 health = +150%). Shields have their own health and aren't affected, and
-- range and rate of fire skip commanders and support commanders, whose gun upgrades set those directly.
--
-- It uses FAF's buff system like efficiency.lua: one buff per unit, all of the same BuffType with
-- Stacks = 'REPLACE', so a new level swaps out the old. Regen is a flat amount in FAF's buffs and most
-- units have none to multiply, so it is worked out from the unit's base max health (its blueprint's, not
-- the buffed one), which makes each buff specific to a unit id and level. FAF's RegenPercent affect would
-- avoid that, but it overwrites the regen rate instead of adding to it: it would wipe out (or be wiped out
-- by) the regen from ACU and SACU enhancements and veterancy, which are Regen buffs, and when the Seraphim
-- ACU's Restoration Field (itself a RegenPercent buff) runs out, ours would be gone until the next upgrade.
--
-- Units get the buff when they finish building (the Unit hook calls ApplyToUnit), and Apply() sweeps all
-- of the player's units: at mission start, and every 5 seconds from restrictions.RefreshThread, which
-- picks up new items and units the mission script hands over.

local AP = import('/mods/supcomap/lua/ap/core.lua')

local BUFF_TYPE = 'APCOMBAT'

-- Tier keys, as in State.CombatUpgrades, in the order they are shown.
TIERS = { 'T1', 'T2', 'T3', 'EXP' }
-- Names of the tiers as shown to the player.
TIER_NAMES = { T1 = 'T1 & ACU', T2 = 'T2', T3 = 'T3', EXP = 'Experimental' }
-- Stat keys, as in State.CombatUpgrades, in the order they are shown.
STATS = { 'Health', 'Damage', 'Regen', 'Range', 'Vision', 'RateOfFire', 'Mobility', 'BuildRate' }
-- Health and damage added per copy, as a fraction of normal.
STRENGTH = { T1 = 1.5, T2 = 0.5, T3 = 0.25, EXP = 0.2 }
-- Regen added per copy, as a fraction of the unit's base max health per second.
REGEN = { T1 = 0.01, T2 = 0.005, T3 = 0.0025, EXP = 0.002 }
-- Added per copy, as a fraction of normal, for every tier: weapon range, vision radius, rate of fire,
-- speed (with acceleration and turning) and build rate.
RANGE = 0.1
VISION = 0.2
RATE_OF_FIRE = 0.2
MOBILITY = 0.1
BUILD_RATE = 0.2

--- The tier key of a unit, or nil if it has none (it then gets no buff). The ACU counts as T1 and
--- SACUs as T3.
function TierOf(unit)
    local bp = unit:GetBlueprint()
    local cats = bp and bp.CategoriesHash
    if not cats then
        return nil
    elseif cats.EXPERIMENTAL then
        return 'EXP'
    elseif cats.COMMAND then
        return 'T1'
    elseif cats.SUBCOMMANDER or cats.TECH3 then
        return 'T3'
    elseif cats.TECH2 then
        return 'T2'
    elseif cats.TECH1 then
        return 'T1'
    end
    return nil
end

--- The copies the player has, per tier and stat, e.g. { T1 = { Health = 2, Damage = 2, Regen = 2,
--- Range = 0, Vision = 1 }, ... }, or nil if the client doesn't send them in this shape (older clients)
--- or the mod is off.
function Desired()
    if not AP.Active() then
        return nil
    end
    local state = AP.GetState()
    local upgrades = state and state.CombatUpgrades
    if type(upgrades) ~= 'table' then
        return nil
    end
    local copies = {}
    for _, tier in ipairs(TIERS) do
        copies[tier] = {}
        for _, stat in ipairs(STATS) do
            local counts = upgrades[stat]
            if type(counts) ~= 'table' then
                return nil
            end
            copies[tier][stat] = math.max(0, math.floor(tonumber(counts[tier]) or 0))
        end
    end
    return copies
end

--- One tier's copies as a key, e.g. "2_2_2_0_1_0_0_1" (in STATS order), or nil if all are 0.
function LevelKey(counts)
    local parts, any = {}, false
    for _, stat in ipairs(STATS) do
        any = any or counts[stat] > 0
        table.insert(parts, tostring(counts[stat]))
    end
    return any and table.concat(parts, '_') or nil
end

--- Name of the buff for this unit blueprint, tier and copies, defining it the first time. Only stats with
--- copies are in it: FAF resets range and rate of fire to the weapon blueprint's whenever a buff touches
--- them, which would undo other changes for nothing. Buffs can be defined at any time; a saved game keeps them.
function BuffName(bp, tier, counts)
    local name = 'APCombat_' .. tostring(bp.BlueprintId) .. '_' .. tier .. '_' .. LevelKey(counts)
    if not Buffs[name] then
        local maxHealth = (bp.Defense and bp.Defense.MaxHealth) or 0
        local cats = bp.CategoriesHash or {}
        -- Commanders' gun upgrades set their weapons' range and rate of fire directly, and FAF works these
        -- buffs out from the weapon blueprint, so the two would undo each other. Commanders skip them.
        local commander = cats.COMMAND or cats.SUBCOMMANDER
        local affects = {}
        local function add(stat, affect, value)
            if counts[stat] > 0 then
                affects[affect] = value
            end
        end
        add('Health', 'MaxHealth', { Add = 0, Mult = 1 + STRENGTH[tier] * counts.Health })
        add('Damage', 'Damage', { Add = 0, Mult = 1 + STRENGTH[tier] * counts.Damage })
        add('Regen', 'Regen', { Add = maxHealth * REGEN[tier] * counts.Regen, Mult = 1 })
        add('Vision', 'VisionRadius', { Add = 0, Mult = 1 + VISION * counts.Vision })
        add('Mobility', 'MoveMult', { Add = 0, Mult = 1 + MOBILITY * counts.Mobility })
        add('BuildRate', 'BuildRate', { Add = 0, Mult = 1 + BUILD_RATE * counts.BuildRate })
        if not commander then
            add('Range', 'MaxRadius', { Add = 0, Mult = 1 + RANGE * counts.Range })
            -- FAF multiplies the delay between shots by this, so a smaller value fires faster.
            add('RateOfFire', 'RateOfFire', { Add = 0, Mult = 1 / (1 + RATE_OF_FIRE * counts.RateOfFire) })
        end
        BuffBlueprint {
            Name = name,
            DisplayName = name,
            BuffType = BUFF_TYPE,
            Stacks = 'REPLACE',
            Duration = -1,
            Affects = affects,
        }
    end
    return name
end

--- Gives a finished unit of the player's the buff for its tier, unless it already has it.
function ApplyToUnit(unit, copies)
    if unit.Dead or (unit.Army or unit:GetArmy()) ~= AP.PlayerArmy() or unit:GetFractionComplete() < 1 then
        return
    end
    copies = copies or Desired()
    local tier = copies and TierOf(unit)
    local key = tier and LevelKey(copies[tier])
    -- A unit only ever gains copies, so with none there is nothing to do.
    if not key or unit.APCombat == key then
        return
    end
    import('/lua/sim/buff.lua').ApplyBuff(unit, BuffName(unit:GetBlueprint(), tier, copies[tier]))
    unit.APCombat = key
end

--- Gives every finished unit of the player's the buff for its tier. Returns true if the mod sets the
--- player's combat upgrades.
function Apply()
    local copies = Desired()
    if not copies then
        return false
    end
    local brain = ArmyBrains[AP.PlayerArmy()]
    for _, unit in ipairs(brain:GetListOfUnits(categories.ALLUNITS, false) or {}) do
        ApplyToUnit(unit, copies)
    end
    local parts = {}
    for _, tier in ipairs(TIERS) do
        local counts = {}
        for _, stat in ipairs(STATS) do
            table.insert(counts, tostring(copies[tier][stat]))
        end
        table.insert(parts, tier .. '=' .. table.concat(counts, '/'))
    end
    local key = table.concat(parts, ' ')
    if brain.APCombat ~= key then
        brain.APCombat = key
        AP.Log('COMBAT ' .. AP.MapKey() .. ' ' .. key)
    end
    return true
end

--- What one tier's copies add, as text, e.g. "+300% health, +300% damage, +2% regen/s, +10% range", or
--- nil if they add nothing. Build rate isn't per tier, so it is left out (see BuildRateText).
function BonusText(tier, counts)
    local parts = {}
    local function add(n, text)
        if n > 0 then
            table.insert(parts, text)
        end
    end
    add(counts.Health, string.format('+%d%% health', math.floor(STRENGTH[tier] * counts.Health * 100 + 0.5)))
    add(counts.Damage, string.format('+%d%% damage', math.floor(STRENGTH[tier] * counts.Damage * 100 + 0.5)))
    add(counts.Regen, string.format('+%g%% regen/s', REGEN[tier] * counts.Regen * 100))
    add(counts.Range, string.format('+%d%% range', math.floor(RANGE * counts.Range * 100 + 0.5)))
    add(counts.Vision, string.format('+%d%% vision', math.floor(VISION * counts.Vision * 100 + 0.5)))
    add(counts.RateOfFire, string.format('+%d%% rate of fire', math.floor(RATE_OF_FIRE * counts.RateOfFire * 100 + 0.5)))
    add(counts.Mobility, string.format('+%d%% speed', math.floor(MOBILITY * counts.Mobility * 100 + 0.5)))
    return parts[1] and table.concat(parts, ', ') or nil
end

--- One tier's copies from a State.CombatUpgrades table, or nil if it isn't in the per-stat shape.
function TierCounts(upgrades, tier)
    if type(upgrades) ~= 'table' then
        return nil
    end
    local counts = {}
    for _, stat in ipairs(STATS) do
        if type(upgrades[stat]) ~= 'table' then
            return nil
        end
        counts[stat] = math.max(0, math.floor(tonumber(upgrades[stat][tier]) or 0))
    end
    return counts
end

--- Build rate copies from a State.CombatUpgrades table (the same at every tier), or 0.
function BuildRateCopies(upgrades)
    local counts = TierCounts(upgrades, 'T1')
    return counts and counts.BuildRate or 0
end

--- What the build rate upgrades add, as text, e.g. "+40% build rate", or nil if there are none.
function BuildRateText(upgrades)
    local n = BuildRateCopies(upgrades)
    return n > 0 and string.format('+%d%% build rate', math.floor(BUILD_RATE * n * 100 + 0.5)) or nil
end

--- Gives an aircraft back its speed upgrade after refuelling, which resets its speed to normal. Called
--- from the defaultunits.lua hook.
function ReapplyMobility(unit)
    if unit.APCombat and unit.Buffs and unit.Buffs.Affects and unit.Buffs.Affects.MoveMult then
        local val = import('/lua/sim/buff.lua').BuffCalculate(unit, nil, 'MoveMult', 1)
        unit:SetSpeedMult(val)
        unit:SetAccMult(val)
        unit:SetTurnMult(val)
    end
end
