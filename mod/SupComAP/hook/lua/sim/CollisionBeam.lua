-- SupComAP hook (appended to /lua/sim/CollisionBeam.lua).
-- Collision beams build their damage table straight from the weapon blueprint and ignore the weapon's
-- DamageMod, so the damage combat upgrade (lua/ap/combat.lua) would skip every beam weapon. This adds it
-- once FAF has built the table. The beam weapon files read CollisionBeam from this file after it has
-- run, so every beam gets this.

do
    local APBaseCollisionBeam = CollisionBeam
    CollisionBeam = Class(APBaseCollisionBeam) {
        SetDamageTable = function(self)
            APBaseCollisionBeam.SetDamageTable(self)
            import('/mods/supcomap/lua/ap/combat.lua').BoostBeam(self)
        end,
    }
end
