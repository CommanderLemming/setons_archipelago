-- Scales the player's mass and energy production to the resource efficiency the multiworld gives
-- (State.ResourceEfficiency, a percentage worked out by the client from the resource efficiency items).
--
-- It uses FAF's buff system, as the AI's cheat income does: a buff's MassProduction/EnergyProduction Mult
-- multiplies what Unit:UpdateProductionValues() gives. There is one buff per percentage, all of the same
-- BuffType with Stacks = 'REPLACE', so applying a new one swaps out the old. The buffs are our own, not
-- the AI's CheatIncome, whose values the mission AIs change for everyone.
--
-- Units get the buff when they finish building (the Unit hook calls ApplyToUnit), and Apply() sweeps all
-- of the player's units: at mission start, whenever the percentage changes, and every 5 seconds from
-- restrictions.RefreshThread, which catches units the mission script hands over.

local AP = import('/mods/supcomap/lua/ap/core.lua')

local BUFF_TYPE = 'APEFFICIENCY'

--- The resource efficiency the player should have, in percent, or nil if the client doesn't set one
--- (older seeds) or the mod is off.
function Desired()
    if not AP.Active() then
        return nil
    end
    local state = AP.GetState()
    local pct = state and tonumber(state.ResourceEfficiency)
    if not pct or pct <= 0 then
        return nil
    end
    return math.floor(pct)
end

--- Name of the buff for this percentage, defining it the first time. Buffs can be defined at any time;
--- a saved game keeps them.
function BuffName(pct)
    local name = 'APEfficiency' .. pct
    if not Buffs[name] then
        BuffBlueprint {
            Name = name,
            DisplayName = name,
            BuffType = BUFF_TYPE,
            Stacks = 'REPLACE',
            Duration = -1,
            Affects = {
                EnergyProduction = { Add = 0, Mult = pct / 100 },
                MassProduction = { Add = 0, Mult = pct / 100 },
            },
        }
    end
    return name
end

--- Gives a finished unit of the player's the buff for the current percentage, unless it already has it.
function ApplyToUnit(unit, pct)
    if unit.Dead or (unit.Army or unit:GetArmy()) ~= AP.PlayerArmy() or unit:GetFractionComplete() < 1 then
        return
    end
    pct = pct or Desired()
    if not pct or unit.APEfficiency == pct then
        return
    end
    import('/lua/sim/buff.lua').ApplyBuff(unit, BuffName(pct))
    unit.APEfficiency = pct
end

--- Gives every finished unit of the player's the buff for the current percentage. Returns true if the
--- mod sets the player's production.
function Apply()
    local pct = Desired()
    if not pct then
        return false
    end
    local brain = ArmyBrains[AP.PlayerArmy()]
    for _, unit in ipairs(brain:GetListOfUnits(categories.ALLUNITS, false) or {}) do
        ApplyToUnit(unit, pct)
    end
    if brain.APEfficiency ~= pct then
        brain.APEfficiency = pct
        AP.Log('EFFICIENCY ' .. AP.MapKey() .. ' ' .. tostring(pct))
    end
    return true
end
