-- On-screen messages, drawn with FAF's PrintText (each line stacks under the last and fades out).

local AP = import('/mods/supcomap/lua/ap/core.lua')

-- lefttop, leftcenter, leftbottom, centertop, center, centerbottom, righttop, rightcenter, rightbottom
local LOCATION = 'leftcenter'
local FONT_SIZE = 18
local DURATION = 15     -- seconds before a line fades
local MAX_LINES = 6     -- most lines shown per update

local GREEN = 'ff50ff00'    -- AARRGGBB; items for us
local BLUE = 'ff60b0ff'     -- items we sent to others
local GREY = 'ffc0c0c0'     -- items between other players
local ORANGE = 'ffffa030'

local FACTION_NAMES = { uef = 'UEF', cybran = 'Cybran', aeon = 'Aeon', sera = 'Seraphim' }

function Show(text, color)
    LOG('SupComAP: ' .. text)
    PrintText(text, FONT_SIZE, color, DURATION, LOCATION)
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

function AnnounceActive()
    local count = AP.GetState().Unlocks or 0
    ShowWhenReady({
        'Archipelago active: playing as ' .. FACTION_NAMES[AP.FactionKey()] .. ', '
            .. count .. (count == 1 and ' unlock' or ' unlocks') .. ' received',
    }, GREEN)
end

function AnnounceInactive(reason)
    ShowWhenReady({ 'Archipelago inactive', reason }, ORANGE)
end

local announced = 0     -- how many Received lines are dealt with

--- Shows what happened between the `old` state and the `new` one, most relevant first.
function AnnounceNew(old, new)
    local lines = {}
    local received = new.Received or {}
    -- A restarted client briefly lists fewer items, so never go back.
    announced = math.max(announced, table.getn(old.Received or {}))
    for i = announced + 1, table.getn(received) do
        table.insert(lines, { received[i], GREEN })
    end
    announced = math.max(announced, table.getn(received))

    local known = {}
    for _, event in ipairs(old.Feed or {}) do
        known[event.Id] = true
    end
    local function AddEvents(kind, color)
        for _, event in ipairs(new.Feed or {}) do
            if event.Kind == kind and not known[event.Id] then
                table.insert(lines, { event.Text, color })
            end
        end
    end
    AddEvents('sent', BLUE)
    AddEvents('other', GREY)

    for i, line in ipairs(lines) do
        if i > MAX_LINES then
            Show('...and ' .. (table.getn(lines) - MAX_LINES) .. ' more', line[2])
            break
        end
        Show(line[1], line[2])
    end
end
