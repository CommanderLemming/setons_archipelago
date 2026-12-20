-- SupComAP hook (appended to /lua/sim/Unit.lua).
-- Gives the player's units the resource efficiency and combat upgrade buffs as soon as they finish
-- building, so a new extractor or generator produces at the multiworld's rate from the start (see
-- lua/ap/efficiency.lua) and new units are as strong as the combat upgrades make them (lua/ap/combat.lua).
-- Every unit class is made from Unit after this file runs, so they all get this.

do
    local APBaseUnit = Unit
    Unit = ClassUnit(APBaseUnit) {
        OnStopBeingBuilt = function(self, builder, layer)
            APBaseUnit.OnStopBeingBuilt(self, builder, layer)
            if not self.Dead then
                import('/mods/supcomap/lua/ap/efficiency.lua').ApplyToUnit(self)
                import('/mods/supcomap/lua/ap/combat.lua').ApplyToUnit(self)
            end
        end,
    }
end
