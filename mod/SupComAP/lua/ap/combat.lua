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
-- Damage is the exception: it is added to each weapon's DamageMod (see ApplyDamage), since FAF's Damage
-- buff affect has no effect on hits; collision beams get it through the CollisionBeam hook (BoostBeam).
-- Always-on beams get their rate of fire upgrade as damage, since rate of fire doesn't apply to them.
-- The unit tooltip reads the blueprint in the UI's own Lua state, so the unitviewdetail hook shows it a
-- boosted copy (BoostedBlueprint) with every upgraded stat it prints.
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

--- A blueprint's categories as a set, e.g. { LAND = true, TECH1 = true }. FAF builds CategoriesHash
--- while loading blueprints; the Categories list is the fallback.
local function CategorySet(bp)
    if not bp then
        return nil
    elseif bp.CategoriesHash then
        return bp.CategoriesHash
    elseif bp.Categories then
        local set = {}
        for _, cat in pairs(bp.Categories) do
            set[cat] = true
        end
        return set
    end
    return nil
end

--- True for commanders and support commanders, whose gun upgrades set range and rate of fire directly.
--- FAF works the range and rate of fire buffs out from the weapon blueprint, so the two would undo each
--- other: commanders skip those.
function IsCommander(bp)
    local cats = CategorySet(bp) or {}
    return (cats.COMMAND or cats.SUBCOMMANDER) and true or false
end

--- The tier key of a unit, or nil if it has none (it then gets no buff). The ACU counts as T1 and
--- SACUs as T3.
function TierOf(unit)
    return TierOfBlueprint(unit:GetBlueprint())
end

--- The tier key of a unit blueprint, or nil (see TierOf).
function TierOfBlueprint(bp)
    local cats = CategorySet(bp)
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

--- One tier's copies from a State.CombatUpgrades table, e.g. { Health = 2, Damage = 2, Regen = 2,
--- Range = 0, Vision = 1, ... }.
function TierCounts(upgrades, tier)
    local counts = {}
    for _, stat in ipairs(STATS) do
        counts[stat] = math.max(0, math.floor(tonumber(upgrades[stat][tier]) or 0))
    end
    return counts
end

--- The copies the player has, per tier and stat, e.g. { T1 = { Health = 2, ... }, T2 = { ... }, ... },
--- or nil if the mod is off.
function Desired()
    if not AP.Active() then
        return nil
    end
    local upgrades = AP.GetState().CombatUpgrades
    local copies = {}
    for _, tier in ipairs(TIERS) do
        copies[tier] = TierCounts(upgrades, tier)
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
        local commander = IsCommander(bp)
        local affects = {}
        local function add(stat, affect, value)
            if counts[stat] > 0 then
                affects[affect] = value
            end
        end
        add('Health', 'MaxHealth', { Add = 0, Mult = 1 + STRENGTH[tier] * counts.Health })
        -- No Damage affect: FAF's only passes it to the engine's ChangeDamage, which hits don't use (see
        -- ApplyDamage).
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

--- True for a weapon blueprint the damage upgrade leaves alone: death weapons, and nukes, whose
--- DamageMod is added to the ring damage.
local function SkipsDamage(label, wbp)
    return label == 'DeathWeapon' or label == 'DeathImpact' or wbp.NukeInnerRingDamage ~= nil
end

--- True for an always-on beam: it stays on and hits every BeamCollisionDelay, so rate of fire changes
--- nothing for it. Its rate of fire upgrade is given as damage instead.
local function IsAlwaysOnBeam(wbp)
    return wbp.BeamLifetime == 0
end

--- Raises the damage of a unit's weapons for its tier's copies. FAF's Damage buff affect doesn't do
--- this: it calls the engine's ChangeDamage, but projectiles take their damage from the weapon's Lua
--- damage table (blueprint damage + DamageMod). So this adds to DamageMod, the way ACU gun enhancements
--- do, keeping track of its own share (weapon.APDamageMod) so it can be raised later without touching
--- theirs.
--- Collision beams build their damage from the blueprint and ignore DamageMod: the CollisionBeam hook
--- adds APDamageMod through BoostBeam, and for always-on beams multiplies by weapon.APRateOfFire too.
--- Existing beams cache their damage table, so it is cleared here to be rebuilt on the next hit.
function ApplyDamage(unit, tier, counts)
    if not unit.GetWeaponCount then
        return
    end
    local fraction = STRENGTH[tier] * counts.Damage
    local rateOfFire = IsCommander(unit:GetBlueprint()) and 1 or 1 + RATE_OF_FIRE * counts.RateOfFire
    for i = 1, unit:GetWeaponCount() do
        local wep = unit:GetWeapon(i)
        local wbp = wep and wep:GetBlueprint()
        if wbp and not SkipsDamage(wep.Label, wbp) then
            local mod = (wbp.Damage or 0) * fraction
            if wep.AddDamageMod then
                wep:AddDamageMod(mod - (wep.APDamageMod or 0))
            end
            wep.APDamageMod = mod
            wep.APRateOfFire = rateOfFire
            for _, info in pairs(wep.Beams or {}) do
                if info.Beam then
                    info.Beam.DamageTable = nil
                end
            end
        end
    end
end

--- Adds a weapon's damage upgrade to a collision beam's damage table, just after FAF builds it from the
--- blueprint (called from the CollisionBeam hook). See ApplyDamage.
function BoostBeam(beam)
    local wep, data = beam.Weapon, beam.DamageTable
    if not wep or not data or not wep.APDamageMod then
        return
    end
    local amount = (data.DamageAmount or 0) + wep.APDamageMod
    local wbp = wep:GetBlueprint()
    if wbp and IsAlwaysOnBeam(wbp) then
        amount = amount * (wep.APRateOfFire or 1)
    end
    data.DamageAmount = amount
end

--- A copy of a unit blueprint with the numbers the unit tooltip shows raised by its tier's copies: max
--- health, regen, speed (land, naval and air, with acceleration and turning), vision, build rate, and each
--- weapon's damage, rate of fire and range, worked out like the upgrades in the sim
--- (commanders keep their range and rate of fire, always-on beams get rate of fire as damage). The
--- original isn't changed. Only for the tooltip (the unitviewdetail hook); the sim never uses it.
function BoostedBlueprint(bp, tier, counts)
    local function copy(t)
        local c = {}
        for k, v in pairs(t or {}) do
            c[k] = v
        end
        return c
    end
    local out = copy(bp)
    local commander = IsCommander(bp)
    --- Multiplies the listed fields of out[section] (a copy of bp's) that exist.
    local function scale(section, fields, mult)
        if not bp[section] or mult == 1 then
            return
        end
        out[section] = copy(bp[section])
        for _, field in ipairs(fields) do
            if type(bp[section][field]) == 'number' then
                out[section][field] = bp[section][field] * mult
            end
        end
    end
    if bp.Defense then
        out.Defense = copy(bp.Defense)
        local maxHealth = bp.Defense.MaxHealth
        if maxHealth then
            out.Defense.MaxHealth = maxHealth * (1 + STRENGTH[tier] * counts.Health)
            -- From the base max health, as in BuffName.
            if counts.Regen > 0 then
                out.Defense.RegenRate = (bp.Defense.RegenRate or 0) + maxHealth * REGEN[tier] * counts.Regen
            end
        end
    end
    local mobility = 1 + MOBILITY * counts.Mobility
    scale('Physics', { 'MaxSpeed', 'MaxSpeedReverse', 'MaxAcceleration', 'TurnRate' }, mobility)
    scale('Air', { 'MaxAirspeed', 'TurnSpeed' }, mobility)
    -- FAF's VisionRadius affect leaves underwater vision alone.
    scale('Intel', { 'VisionRadius' }, 1 + VISION * counts.Vision)
    scale('Economy', { 'BuildRate' }, 1 + BUILD_RATE * counts.BuildRate)
    if bp.Weapon then
        local rateOfFire = commander and 1 or 1 + RATE_OF_FIRE * counts.RateOfFire
        local range = commander and 1 or 1 + RANGE * counts.Range
        out.Weapon = {}
        for i, wbp in pairs(bp.Weapon) do
            local w = copy(wbp)
            if w.Damage and not SkipsDamage(w.Label, w) then
                w.Damage = w.Damage * (1 + STRENGTH[tier] * counts.Damage)
                if IsAlwaysOnBeam(w) then
                    w.Damage = w.Damage * rateOfFire
                end
            end
            if w.RateOfFire and not IsAlwaysOnBeam(w) then
                w.RateOfFire = w.RateOfFire * rateOfFire
            end
            if w.MaxRadius then
                w.MaxRadius = w.MaxRadius * range
            end
            out.Weapon[i] = w
        end
    end
    return out
end

--- Gives a finished unit of the player's the buff and weapon damage for its tier, unless it already has them.
function ApplyToUnit(unit, copies)
    if not AP.IsFinishedPlayerUnit(unit) then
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
    ApplyDamage(unit, tier, copies[tier])
    unit.APCombat = key
end

--- Gives every finished unit of the player's the buff for its tier. Returns true if the mod sets the
--- player's combat upgrades.
function Apply()
    local copies = Desired()
    if not copies then
        return false
    end
    local brain, units = AP.PlayerUnits()
    for _, unit in ipairs(units) do
        ApplyToUnit(unit, copies)
    end
    -- Log the copies once per change, e.g. "T1=2/2/2/0/1/0/0/1 T2=...", in STATS order.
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

--- Build rate copies from a State.CombatUpgrades table (the same at every tier).
function BuildRateCopies(upgrades)
    return TierCounts(upgrades, 'T1').BuildRate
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
