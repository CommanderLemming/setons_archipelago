-- On-screen messages, drawn with FAF's PrintText (each line stacks under the last and fades out).

local AP = import('/mods/supcomap/lua/ap/core.lua')

-- Where and how messages appear. PrintText accepts these positions:
-- lefttop, leftcenter, leftbottom, centertop, center, centerbottom, righttop, rightcenter, rightbottom
local LOCATION = 'leftcenter'
local FONT_SIZE = 18
local DURATION = 15     -- seconds before a line fades
local MAX_LINES = 6     -- most lines shown per update
local MAX_CHARS = 72   -- longer lines are split at ", " so they stay on screen

local GREEN = 'ff50ff00'    -- AARRGGBB; items for us
local BLUE = 'ff60b0ff'     -- items we sent to others
local GREY = 'ffc0c0c0'     -- items between other players
local ORANGE = 'ffffa030'   -- warnings

-- Faction names as shown to the player.
local FACTION_NAMES = { uef = 'UEF', cybran = 'Cybran', aeon = 'Aeon', sera = 'Seraphim' }

--- Splits text longer than MAX_CHARS at ", " into several lines; the later ones are indented. PrintText
--- doesn't wrap, so a long line would run off the screen. A single piece longer than MAX_CHARS stays whole.
function Wrap(text)
    local pieces = {}
    local start = 1
    while true do
        local at = string.find(text, ', ', start, true)
        if not at then
            table.insert(pieces, string.sub(text, start))
            break
        end
        table.insert(pieces, string.sub(text, start, at - 1))
        start = at + 2
    end
    local lines = {}
    local current = pieces[1]
    for i = 2, table.getn(pieces) do
        if string.len(current) + 2 + string.len(pieces[i]) <= MAX_CHARS then
            current = current .. ', ' .. pieces[i]
        else
            table.insert(lines, current .. ',')
            current = '  ' .. pieces[i]
        end
    end
    table.insert(lines, current)
    return lines
end

--- Shows a message on screen, split into lines that fit, and copies it to the game log.
function Show(text, color)
    for _, line in ipairs(Wrap(text)) do
        LOG('SupComAP: ' .. line)
        PrintText(line, FONT_SIZE, color, DURATION, LOCATION)
    end
end

--- Shows the lines once the opening cinematic is over (or after about a minute regardless).
function ShowWhenReady(lines, color)
    ForkThread(function()
        WaitSeconds(5)
        local waited = 0
        -- FAF's cinematics set one of these flags while they run.
        while (ScenarioInfo.NIS or ScenarioInfo.OpEnded) and waited < 60 do
            WaitSeconds(1)
            waited = waited + 1
        end
        for _, line in ipairs(lines) do
            Show(line, color)
        end
    end)
end

-- Blueprint category of each faction's units.
local FACTION_CATEGORIES = { uef = 'UEF', cybran = 'CYBRAN', aeon = 'AEON', sera = 'SERAPHIM' }
-- Third letter of a blueprint id -> what the unit is. Categories don't tell structures apart as well:
-- the Seraphim T2 sonar (xsb3202) is only NAVAL, and the Novax Center (xeb2402) is also AIR.
local UNIT_KINDS = {
    { Letter = 'l', Name = 'land units' },
    { Letter = 's', Name = 'navy units' },
    { Letter = 'a', Name = 'air units' },
    { Letter = 'b', Name = 'structures' },
}
-- Blueprint categories for tiers 1 to 4.
local TIERS = { 'TECH1', 'TECH2', 'TECH3', 'EXPERIMENTAL' }

--- Extra storage as text, e.g. "+1000 mass, +20000 energy".
function StorageText(storage)
    return '+' .. (storage.Mass or 0) .. ' mass, +' .. (storage.Energy or 0) .. ' energy'
end

--- What the combat upgrades add, one line per tier and one for build rate, e.g.
--- { "T1 & ACU combat upgrades: +150% health, +10% range", "Builders have +20% build rate" }; empty if none.
function CombatLines(upgrades)
    local Combat = import('/mods/supcomap/lua/ap/combat.lua')
    local lines = {}
    for _, tier in ipairs(Combat.TIERS) do
        local counts = Combat.TierCounts(upgrades, tier)
        local text = counts and Combat.BonusText(tier, counts)
        if text then
            table.insert(lines, Combat.TIER_NAMES[tier] .. ' combat upgrades: ' .. text)
        end
    end
    local buildRate = Combat.BuildRateText(upgrades)
    if buildRate then
        table.insert(lines, 'Builders have ' .. buildRate)
    end
    return lines
end

--- One line per kind of unit with what is unlocked for the faction being played, and one for upgrades.
--- Units everyone can always build (basic_unlocks.lua) aren't counted.
function UnlockSummary(state)
    -- Count the received units per kind and tier, skipping other factions' units.
    local faction = FACTION_CATEGORIES[AP.FactionKey()]
    local counts = {}
    for _, kind in ipairs(UNIT_KINDS) do
        counts[kind.Letter] = { 0, 0, 0, 0 }
    end
    for _, id in ipairs(state.Units or {}) do
        id = string.lower(id)
        local bp = __blueprints[id]
        local cats = bp and bp.CategoriesHash
        local byTier = counts[string.sub(id, 3, 3)]
        if cats and byTier and cats[faction] then
            for tier, category in ipairs(TIERS) do
                if cats[category] then
                    byTier[tier] = byTier[tier] + 1
                    break
                end
            end
        end
    end

    -- Turn the counts into text. Experimentals (T4) are only mentioned if there are any.
    local lines = {}
    for _, kind in ipairs(UNIT_KINDS) do
        local n = counts[kind.Letter]
        local line = 'Unlocked ' .. kind.Name .. ': T1: ' .. n[1] .. ', T2: ' .. n[2] .. ', T3: ' .. n[3]
        if n[4] > 0 then
            line = line .. ', T4: ' .. n[4]
        end
        table.insert(lines, line)
    end
    table.insert(lines, 'Unlocked upgrades: ACU: ' .. (state.AcuUpgrades or 0) .. ', SACU: ' .. (state.SacuUpgrades or 0))
    if state.UnitCap then
        table.insert(lines, 'Unit cap: ' .. state.UnitCap)
    end
    if state.ResourceEfficiency then
        table.insert(lines, 'Resource efficiency: ' .. state.ResourceEfficiency .. '%')
    end
    local storage = state.ExtraStorage
    if storage and ((storage.Mass or 0) > 0 or (storage.Energy or 0) > 0) then
        table.insert(lines, 'Extra storage: ' .. StorageText(storage))
    end
    for _, line in ipairs(CombatLines(state.CombatUpgrades)) do
        table.insert(lines, line)
    end
    return lines
end

--- Shown at mission start when the mod is on: the faction, and what is unlocked so far.
function AnnounceActive()
    local state = AP.GetState()
    local count = state.Unlocks or 0
    local lines = UnlockSummary(state)
    table.insert(lines, 1, 'Archipelago active: playing as ' .. FACTION_NAMES[AP.FactionKey()] .. ', '
        .. count .. (count == 1 and ' unlock' or ' unlocks') .. ' received for all factions')
    ShowWhenReady(lines, GREEN)
end

--- Shown at mission start when the mod is off, with the reason.
function AnnounceInactive(reason)
    ShowWhenReady({ 'Archipelago inactive', reason }, ORANGE)
end

local announced = 0     -- how many Received lines are dealt with

--- Shows what happened between the `old` state and the `new` one, most relevant first.
function AnnounceNew(old, new)
    -- Items for us. They are only ever added to the end of the list, so the new ones come last.
    local lines = {}
    local received = new.Received or {}
    -- A restarted client briefly lists fewer items, so never go back.
    announced = math.max(announced, table.getn(old.Received or {}))
    for i = announced + 1, table.getn(received) do
        table.insert(lines, { received[i], GREEN })
    end
    announced = math.max(announced, table.getn(received))
    if new.UnitCap and old.UnitCap and new.UnitCap > old.UnitCap then
        table.insert(lines, { 'Unit cap is now ' .. new.UnitCap, GREEN })
    end
    if new.ResourceEfficiency and old.ResourceEfficiency and new.ResourceEfficiency > old.ResourceEfficiency then
        table.insert(lines, { 'Resource efficiency is now ' .. new.ResourceEfficiency .. '%', GREEN })
    end
    local was, now = old.ExtraStorage, new.ExtraStorage
    if was and now and ((now.Mass or 0) > (was.Mass or 0) or (now.Energy or 0) > (was.Energy or 0)) then
        table.insert(lines, { 'Extra storage is now ' .. StorageText(now), GREEN })
    end
    local Combat = import('/mods/supcomap/lua/ap/combat.lua')
    for _, tier in ipairs(Combat.TIERS) do
        local was, now = Combat.TierCounts(old.CombatUpgrades, tier), Combat.TierCounts(new.CombatUpgrades, tier)
        if was and now then
            local raised = false
            for _, stat in ipairs(Combat.STATS) do
                raised = raised or (stat ~= 'BuildRate' and now[stat] > was[stat])
            end
            if raised then
                table.insert(lines, { Combat.TIER_NAMES[tier] .. ' combat upgrades are now ' .. Combat.BonusText(tier, now), GREEN })
            end
        end
    end
    if Combat.TierCounts(old.CombatUpgrades, 'T1')
            and Combat.BuildRateCopies(new.CombatUpgrades) > Combat.BuildRateCopies(old.CombatUpgrades) then
        table.insert(lines, { 'Builders now have ' .. Combat.BuildRateText(new.CombatUpgrades), GREEN })
    end

    -- Items for other players. This list drops old events, so new ones are told apart by their Id.
    local known = {}
    for _, event in ipairs(old.Feed or {}) do
        known[event.Id] = true
    end
    --- Adds the new events of one kind to the lines to show.
    local function AddEvents(kind, color)
        for _, event in ipairs(new.Feed or {}) do
            if event.Kind == kind and not known[event.Id] then
                table.insert(lines, { event.Text, color })
            end
        end
    end
    AddEvents('sent', BLUE)
    AddEvents('other', GREY)

    -- Show the first few, and only count the rest so they don't cover the screen.
    for i, line in ipairs(lines) do
        if i > MAX_LINES then
            Show('...and ' .. (table.getn(lines) - MAX_LINES) .. ' more', line[2])
            break
        end
        Show(line[1], line[2])
    end
end
