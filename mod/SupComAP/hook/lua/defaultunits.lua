-- SupComAP hook (appended to /lua/defaultunits.lua).
-- Refuelling resets an aircraft's speed to normal (AirUnit.OnGotFuel), which would undo its Mobility
-- combat upgrade until the next upgrade arrives. This gives it back right away (lua/ap/combat.lua).
-- The faction unit files read AirUnit from this file after it has run, so every aircraft gets this.

do
    local APBaseAirUnit = AirUnit
    AirUnit = Class(APBaseAirUnit) {
        OnGotFuel = function(self)
            APBaseAirUnit.OnGotFuel(self)
            import('/mods/supcomap/lua/ap/combat.lua').ReapplyMobility(self)
        end,
    }
end
