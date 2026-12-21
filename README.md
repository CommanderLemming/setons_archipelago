# setons_archipelago
Project aiming to integrate the SupCom 1 campaigns, and the SupCom FA campaign into [Archipelago](https://archipelago.gg/).

NOTE: I did yoink an archipelago logo to use as the mod icon, that has a slightly different license than this repo, which is included.

## Background
- The original code Qsfff wrote was human-written (one of my favorite functions was DeleteOldShit(), AI could never aspire to name functions like this). This project uses their code as a starting point, but has branched significantly.
  - Qsfff had no plans to continue the project due to a disagreement with Archipelago mods on copyright + some copy-pasted code in the .py files that required a total re-do of their project.
  - Their original client called the supcom executable with a full mission to run + some additional code added in to log to the console/inform the client when locations are complete. The full mission part became controversial since that required committing some of the campaign's original files into the repo.
    - The legality is kind of hard to unpack since FAF also distributes the campaign's original files with some small modifications. 
    - **Basically, this project aims to accomplish the same goal, without putting ANY proprietary content in the repo.** Users will get the files from FAF, and run them through FAF, the mod will just monitor the game progress and cough up data into the log, while we monitor archipelago and send it data back.
- SupCom and SupCom FA have pretty decent mod support out of the box, and theoretically we could try to monitor the real campaigns from the games themselves. However, we'd lose out on a lot of nice-to-have things that FAF provides, such as:
    - Patches to game stability
    - Unit balance and factory HQs
    - Potential for more mods in the run, such as total mayhem
- The main con of this approach is that you will need to manually open up missions using the co-op button in FAF. These have the mission briefings and the end cutscenes (which I thought had copyright issues but w/e) if you want to watch them. The program can't boot the game for you without storing copyrighted data in the repo.
  - I personally recommend buying SupCom 1 and playing the base campaigns at some point. You'll likely have to do the workarounds at the bottom of this doc to make the games work, but the intro/end cutscenes are great, and the game plays differently without all of the FAF changes.
  
## Development Process, and AI Disclaimer
- I chose to use AI to do this project because I know very little about .NET apps and LUA scripting. I've done software development for work, but it has been a mix of other languages/functionality. I've learned from this project that modding is a different beast. If I went back and did this project manually, it would've likely been a couple months of trial/error + documentation reading to develop skills in modding a fairly old game. The main issue here would've been the time investment in skills that I likely will not use again.
- I am aware that's a dealbreaker for a lot of people - My first 1-2 commits on this repo are human-made, and aimed to move from .NET 8 to .NET 10 since it was the most recent version of .NET that works with Archipelago network-wise. The early commits also fixed a few bugs with the original code, such as:
  - Loyalist had a leading space character in the data file
  - The client hard-coded Qsfff's directories into the .NET code, so the user-entered file paths were ignored
  - ^If you want to pick up from human-only code and do this project differently, this would be where to do it.
- I prompt with a target of a small piece of functionality in plan mode, read through it and double-check everything + add/remove stuff as necessary from the plan, let it run, then spot-check the code myself. Once a piece of functionality is done, wipe context. Commits are all human after this review process, which is why the commit documentation is pretty horrible (sorry about that). I try to do a code-readability pass before each release as well.
- Once a decent enough grouping of new features/functionality exists, I try to play through a quick test run and look for issues.
- I'm also aiming to keep the markdown files as 90%+ human written to inspire a bit more confidence that I didn't just fling AI at the problem and hope for the best.
- Classifying units has been a manual process - I just had AI throw me together `tools/logic_editor.py`, and then I went and classified things myself. Most of the bread-and-butter units are in a progression + useful classification, with some arbitrary unlock spot like needing t2 econ around mission 3-4. The rest are useful, and late game artillery/niche units/t1 torpedo defense/nukes are marked filler (nuke defense is NOT filler). **Warning that there are a few FA missions I have not tested in any seed yet, and may still have unusual requirements not covered by the mod.**

## Credit
- Based on original code by **Qsfff**: the apworld, client, and the unlock/objective design. See their repo [here](https://github.com/Qsfff/Supreme-Commander-APworld)
  - If this repo was not avaialble when I was messing around with Archipelago, I probably would've just given up and picked another game. The original project shows so much cool potential that I decided to pick it up.
- [FAF Project](https://www.faforever.com/)
- [FAF Unit database](https://fafunits.com/)
- [FAF modding info](https://wiki.faforever.com/en/Development/Modding)
- [Archipelago (of course)](https://archipelago.gg/)

## How it works
- **`mod/SupComAP/`: FAF mod.** Hooks the game's shared Lua. The original FAF mission files are never modified.
  - Restricts your army to the units you've received from the multiworld.
  - Swaps your commander and starting units to the faction the seed picked for the mission in-game. You may be a suspiciously blue-painted aeon in a UEF mission for example. A lot of the starter units are also swapped over to your faction.
  - Shows what you have unlocked for the mission's faction when it starts (land, navy, air and
    structures by tier, plus ACU/SACU upgrades).
  - Writes `APLOG-...` lines to the game log when objectives and missions are completed.
  - Displays feed of items exchanged between players
    - Green = stuff sent to you
    - Blue = stuff sent from you to others
    - Grey = stuff exchanged between others
  - Applies buffs (Release 0.7.0)
    - Most buffs are being applied directly to units as they are produced, and the build menu is being hooked into to change the stat display.
    - We can't buff the units blueprints and have to do both steps, otherwise enemy units would also get the buff
    - Storage buffs only apply at mission start. This is due to storage being recalculated constantly as factories, engies, etc. all store mass
      - The workaround was to change the ACU blueprint to have the storage buff you need. This also means it applies to enemies, but I haven't seen enemies use it too well.
- **`client/`: C# client.** Talks to the Archipelago server and tracks progress.
  - Installs the mod into FAF's mods folder when you initially connect, if you don't have it. <!-- TODO: maybe remove this and just let people do it? -->
  - Writes `mods/SupComAP/ap_state.lua` (mission, faction, difficulty, unlocks) for the mod to read.
  - Reads the mod's log lines and sends the location checks. Ones the server hasn't accepted yet are kept in
    `PendingChecks.json`, next to the client, since FAF only keeps the 10 newest game logs.
  - `objective_descriptions.json` holds what each optional objective asks for, shown for the ones still left in the
    mission you've picked. `{70/85/100}` means the number on easy/medium/hard.
  - Lists objectives that only give filler, and ones that send no check in your seed, under their own headings.
  - Has a tracking tab, these icons are yoinked directly from the game files based on the directory given, or just default to text-only UI (more details in items below)
- **`world/supreme-commander/`: the apworld.** Each FAF co-op objective (`M1P1`, `M2S1`, ...) plus
  "Mission Complete" is a location (`missions.json`). Unit requirements per objective are in
  `requirements.json`.
- **`tools/`**:
  - `extract_faf_data.py` regenerates `missions.json` and the mod's faction map from your FAF install.
  - `build_apworld.py` packages the apworld.
  - `logic_editor.py` opens a local page to view and edit objective requirements and item
    classifications. Saving writes to `requirements.json` and `data.py`.
  - `test_mod.py` runs offline tests of the mod. Needs `pip install lupa`.

## Installing and Getting Started
### General setup
- Install Supreme Commander Forged Alliance and FAF
- Double-check that playing a quick game or doing one of the campaigns normally doesn't explode (without the mod)

### Setup for the world and options generation
- Open Archipelago, and click the "Browse Files" activity
- Add the supreme_commander.apworld file to your /custom_worlds folder
- Restart Archipelago to guarantee it uses the file

### Generating options
- Go to Options Creator in archipelago to make your own yaml, or feel free to tweak my example from the repo
- Supcom 1 missions are generally WAY easier than the FA missions, so they are weighted to stay towards the start of the map so you can get the ball rolling
- You can pick the number of SupCom 1 and FA missions, this is also partially determined by your faction selection
  - There is a hard rule here that a mission/faction combo should only show up once to avoid duplicate grid entries
- Pick your factions to play as (this also impacts the number of items)
- Supeme Commander 1: play as sets if you're going to: 
  - play as the canon faction in each mission, and limit the pool of missions to the factions selected
  - play as a random faction per mission (each mission only appears once in the grid, with the exception of seraphim missions)
  - play with random combos (any mission + any valid faction can be used to fill a grid space, so duplicate of the same mission with a different faction is allowed)
  - Every faction per each mission generated (E.g. if you got Liberation and selected this with 4 factions, you'd need to play it 4 times)
- Forged Alliance: play as has the same options minus the canon faction option since there is none.
- Single Overlord (`single_overlord`, on by default) makes Overlord show up only once as the end-game goal. It is a beefy mission and serves as a good finale. If you set this to false, it will be randomized along with the other FA missions.
- Seraphim don't have a supcom 1 campaign, so for canon missions it'll pick a random 6 campaign missions to run through. You can choose which campaign it'll pick for seraphim if you want a specific set of 6 missions.
- Seraphim also don't normally appear as options for the FAF campaign, so they are treated like Aeon commanders
- Starting unit cap (100-1000, default 300) is the cap you start with. The mission scripts' own unit caps are ignored; "Progressive Unit Cap" items raise yours by 100 up to 1000.
- Starting resource efficiency (50-100%, default 80) is the mass and energy production you start with, as a percentage of normal. It scales the income of all your units (extractors, generators, fabricators, commanders), not reclaim or build costs. "Progressive Resource Efficiency" items raise it by 5% up to 100%.
- Combat upgrades per tier (0-10, default 3) is how many copies of each tier's health/regen/damage upgrade are in the pool (see below). 0 leaves them out.
- Range, vision, rate of fire and mobility upgrades per tier, and build rate upgrades (each 0-10, default 3), set the copies of those upgrades on their own: `range_upgrades_per_tier`, `vision_upgrades_per_tier`, `rate_of_fire_upgrades_per_tier`, `mobility_upgrades_per_tier` and `build_rate_upgrades`. E.g. `range_upgrades_per_tier: 0` leaves range upgrades out, and `10` puts 10 of each tier's in the pool.
- See CommanderLemming_supcom.yaml in the repo for an example yaml, it generates a nice grid with very little filler, and 2 drops in the first 1-2 missions, then 1 drop per objective.

### Setup for this mod/client
0. Download .Net 10 desktop runtime [Microsoft link](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
1. Open the SupComClient executable in the folder to launch the client
2. Set a path to your maps & mods folder (on the Settings tab). If blank, we'll default to whatever path is defined in `C:\ProgramData\FAForever\fa_path.lua`
    - i.e. if you have FAF installed in a drive besides C:/, you *NEED* to configure this.
    - FAF has a button in the top left -> go to settings -> Forged Alliance Forever -> Maps and Mods Location (this will be the directory you need to type in)
3. Set up your world, then enter the server/port/slot name/password and hit connect. This will throw the mod into your FAF mods folder based on the path in step 2.
4. Click the upper-left mission in the "Mission Select" tab, and follow the steps on the FAF client to host/start a mission!

## Playing
1. Generate a seed with the apworld, then connect the client.
2. Click an unlocked mission in the client's Mission Select tab. The panel next to the grid shows the
   steps below for that mission.
3. In the FAF client's co-op section, choose the campaign (e.g. **Vanilla Cybran campaign**), then the mission
   (e.g. **Liberation - V20**). Host it alone, with a password so nobody joins.
4. In the lobby, open **Mods** and enable **SupComAP (Archipelago)**.
    - You may want to also set other UI mods, or set the speed to adjustable for QOL
5. Launch, and leave the client open while you play.

The client's **Unlocks** tab shows every unit and ACU/SACU enhancement of your seed's factions, grouped like the FAF unit database (land, air, naval, structures; a row per tier, a column per faction). The ones you have received are bright and the locked ones are dimmed. The panel on the right shows your unit cap, resource efficiency, extra storage and combat upgrades. Unit icons are read from your own game install (FAF's `gamedata\textures.nx2`), so if it can't be found the tiles show text instead.

The client keeps updating unlocks while you play. Finishing a mission unlocks its neighbours on
the grid. Beating the bottom-right mission completes the goal.

## Items and locations
### Items
As of release 0.7.0 this is all units + "Storage Boost" if you have an excess of objectives (more details below), plus unit cap, resource efficiency and combat upgrade items:
- "Progressive Unit Cap" (progression): enough to go from your starting unit cap to 1000, each +100 (the last one only adds what's left, e.g. start at 250 = 7x +100 and 1x +50)
- 10x "Unit Cap +50" (filler), which can take you past 1000
- "Progressive Resource Efficiency" (progression): enough to go from your starting resource efficiency to 100%, each +5% (e.g. start at 80% = 4 of them)
- 20x "Resource Efficiency +5%" (filler), which can take you past 100%, up to 200%
- Combat upgrade items (useful). Each copy makes your units and structures of one tier stronger, and copies add up:
  - Health, regen and damage: as many of each as the combat upgrades per tier option.
  - With split rewards off, each tier has a "Combat Upgrade" (e.g. "T2 Combat Upgrade") that raises max health, health regen and weapon damage together.
  - With split rewards on, these come as separate "Health", "Regen" and "Damage" upgrades instead (e.g. "T2 Health Upgrade").
  - Per copy, for health and damage, then regen: "T1 & ACU" (Tech 1 and your commander) +150% and 1% of base max health per second (the unit's normal max health, before any health upgrades); "T2" +50% and 0.5%; "T3" (Tech 3 and support commanders) +25% and 0.25%; "Experimental" +20% and 0.2%.
  - Every tier also has these, whether split rewards is on or off, each with its own option for the number of copies:
    - "Range Upgrade" (`range_upgrades_per_tier`): +10% weapon range per copy
    - "Vision Upgrade" (`vision_upgrades_per_tier`): +20% vision radius per copy
    - "Rate of Fire Upgrade" (`rate_of_fire_upgrades_per_tier`): +20% fire rate per copy
    - "Mobility Upgrade" (`mobility_upgrades_per_tier`): +10% speed, acceleration and turning per copy
  - "Build Rate Upgrade" (`build_rate_upgrades`, not per tier): +20% build rate per copy for all your engineers, factories and commanders, which also speeds up repair, reclaim and capture.
  - Shields aren't affected. Range and rate of fire don't apply to commanders and support commanders, because their gun upgrades set those directly and the two would undo each other.

"Storage Boost" (filler) raises your max storage by 500 mass and 10,000 energy in every mission (Equal to one t1 storage of each flavor). It is added to your ACU's storage when a mission loads, so a boost received mid-mission counts from the next mission. Your ACU also starts with that storage full, and enemy ACUs get the same boost.

Missions need a unit cap to be in logic: each campaign's 1st mission needs 200, then 300, 400, 600, 800, and 1000 for the 6th. If your first mission needs more than your starting cap, you get enough "Progressive Unit Cap" at the start.

Missions also need a resource efficiency to be in logic: each campaign's 3rd and 4th missions need 90%, and its 5th and 6th and all Forged Alliance missions need 100%. Likewise, if your first mission needs more than you start with, you get enough "Progressive Resource Efficiency" at the start.

### Locations
This is all primary/secondary/bonus objectives. With a few exceptions:
These do not drop anything since they were flagged as wonky - I still need to make sure they are doable by manually testing, so I may cycle these back in.
- Shining Star: "Retaliation" - needs several nukes fired
- Beginnings: "Experimental Master" - needs experimentals only Aeon has

These objectives only give filler items:
- Unlock: "Hex5 Killed" - hidden; means killing your ally (alternate ending)
- Entity: "Flying Fortress" - build 40 to 80 strategic bombers
- Entity: "Strength of the Way II" - capture every civilian building in Nexus04
- Entity: "Swift Strike" - clear Nexus04 before it has four T2 artillery installations
- Entity: "Guard Duty" - keep all three Nodes alive
- Shining Star: "Indirect Fire" - build 70 to 100 mobile artillery
- Snow Blind: "Defeat All Aeon Patrols" - to be tested in game
- Black Day: "Secure the Channel" - to be tested: not given if the submarines are already dead
- Artifact: "Defeat the Aeon Commander"
- Defrag: "Hidden Research Base Found"
- Unlock: "Infect UEF Air Staging Facility" 
- Joust: "Black Water" - sink 16 to 20 T1 submarines
- Joust: "Dogfight" - build 70 to 100 T1 interceptors
- Joust: "Naval Specialist" - have 8 to 12 T1 naval factories at once
- Joust: "Energy Boost" - capture the UEF T2 power generator
- Machine Purge: "Destroy the Cybran Cruiser in Dock" - fails once the cruiser is built
- Machine Purge: "Fossil Fuel" - have 13 hydrocarbon power plants at once
- Machine Purge: "Hover Army" - build 200 to 400 T1 tanks
- Machine Purge: "Strength of the Way" - capture the whole civilian settlement

### How they interact in generation
We will calculate the number of objectives that the campaign will have, and the number of unlocks that you'll need for all units.
- If units \> locations, some locations will have more drops, prioritizing early missions
- If locations \> units, each location above the unit count gets a "Storage Boost" filler item.

### Main and side objectives (`split_rewards`, on by default)
- Main objectives (primary objectives and "Mission Complete") give your units, buildings and upgrades.
- Side objectives (secondary, bonus and hidden) give the buffs: the combat upgrade pieces (health, regen, damage, range, vision, rate of fire and mobility for each tier, plus build rate), "Unit Cap +50" and "Resource Efficiency +5%". That is 117 buffs with the default of 3 copies of each upgrade.
- If your seed has more Supreme Commander 1 missions than Forged Alliance ones, every objective of a Forged Alliance mission counts as side, primaries and "Mission Complete" included.
- "Progressive Unit Cap", "Progressive Resource Efficiency" and "Storage Boost" can be on either. The logic needs the progressive ones early, and some missions (e.g. Liberation) have no side objectives.
- Units and buffs are counted separately, so drops are sized for each. If there are more side objectives than buffs, the extra ones give a "Storage Boost".
- If there are no side objectives at all, or too few to fit every buff, the leftover buffs are given at the start.
- This only places your own items: other players' items can still be on any objective.
- Set `split_rewards: false` to let any of your items be on any objective, as before.

#### What the item pool looks like (Release 0.7.0)
From one seed of the example YAML (24 Supreme Commander 1 missions plus 6 Forged Alliance, all 4 factions with random combos, 3 copies of each upgrade). The number of units depends on your factions, and the drops on which missions you get.

| | `split_rewards: true` | `split_rewards: false` |
|---|---|---|
| Units, buildings and upgrades | 339 | 339 |
| "Progressive Unit Cap" / "Progressive Resource Efficiency" | 11 | 11 |
| Combined "Combat Upgrade" (health + damage + regen), 4 tiers × 3 | — | 12 |
| "Health" / "Regen" / "Damage" pieces, 4 tiers × 3 each | 36 | — |
| "Range" / "Vision" / "Rate of Fire" / "Mobility" pieces, 4 tiers × 3 each (their own options) | 48 | 48 |
| "Build Rate Upgrade" (`build_rate_upgrades`) | 3 | 3 |
| "Unit Cap +50" / "Resource Efficiency +5%" (10 + 20) | 30 | 30 |
| **Buffs in total** | **117** | **93** |
| "Storage Boost" | 11 | 0 |
| **Drops (checks) in total** | **478** | **443** |
| Drops per objective, start of the grid → end | 2 → 1 | 2 → 1 |

With the split on, there are more drops: main and side objectives are sized separately, each with room for the progressive items, and drops that end up empty get a "Storage Boost". In this seed the Forged Alliance missions count as side, so they give 1 drop per objective. With the split off, every item can go on any objective, so the drops match the items exactly.

**The main reason for split rewards is to prevent units from showing up buried in a FA mission, and to make buffs more of a sidequest/earnable thing in your campaign. However, note that if you are doing a multiplayer world, this may not be as effective. Supreme Commander 1 missions are treated like the collect-athon, while FA missions test what you have and provide general buffs when this setting is on.**

### Anti-softlock items
By default, the options will try to hand you a starting inventory of a t1 bomber, a t1 sub, a t1 tank, and a t1 frigate. 
This is because the first mission of all campaigns has a hard requirement to build 3-5 of these units to progress. If you remove them from the starting inventory, archipelago *might* give you them early since I marked them required in the right places, but it might also give them to another world and leave you stuck sitting for a while on your first mission.

## Features on my radar (in rough order)
1. Rework the original code to use a mod, and remove all copyrighted content. Test with the Cybran campaign on multiple factions.
2. Nicer display of console events in-game and polish for an initial release back to discord
    - Update the options editor since it is WONKY in the archipelago client
    - More accessibility work/readability on the client, potentially merge the console + map to one tab, or make the grid have (locked), (complete), (available) labels on them for colorblind users
    - ^Code readability pass and a release here - ideally make the repo public and share for more people to test and break
3. Support for all SupCom 1 missions on the FAF client and FA missions, do another functional test **<- release 0.5.0 is here**
4. Unlockable unit cap 
5. Buffs to units/economy (and maybe debuff traps) **<-code is here** **<- release 0.7.0 is here**
 - Still TBD - debuffs or starting units weaker, radar buffs/debuffs
6. Synchronous Events -> E.g. spawn units that attack, death link, etc.
7. Distribute events to missions if a player is playing async (maybe set mission timestamps on events?)
8. Total Mayhem unit support
9. Bells and whistles -> Maybe a sound effect when a console event happens in the game. Maybe special ones for deathlink.

## Features I am **not** planning to implement, but have thought about
- Support for FAF-made seraphim campaign or others (in my experience, these have been difficulty-tuned a bit too high for the average comp-stomper. Maybe with unit buffs applied they will be fun enough to promote back into the other features.)
- Co-op support - From a naiive point of view I think this is going to be a can of worms. Unless both plays have the mod/are hooked into the same user/there is NO network delay, there's a risk of the game state desyncing between players
- Save files? I think that these are not available in FAF, at least poking around the menu. If I've missed it somehow, it might butcher synchronous events w/ save-scumming, but idk

## Feedback
- Tag me in the Archipelago discord @commanderlemming (I may not respond to DMs due to the rampant scams)

## Installing FAF/Getting Supreme Commander FA if you've never played before
- First, install Supreme Commander Forged Alliance, either from Steam or GOG
- Second, install Forged Alliance Forever
- FAF should have buttons in the upper-left menu that let you see all of your file locations, including the map/mods folder needed
- A REALLY common issue with running Forged Alliance on newer PCs is your audio settings. Windows has some nonsense in 11 that absolutely brutalizes old games. Usually the game will be silent, or randomly crash.
  - Open control panel -> hardware and sound -> Manage audio devices (under sound)
  - Find your audio device -> right click -> properties -> advanced
  - Turn the default format down to the lowest Hz you can (usually CD or DVD quality, studio at 24 bit/44100 Hz works for me)
  - Turn off audio enhancements, and apply
- If it mysteriously crashes ~30-40mins into a game, you may need to also apply the [4GB patch](https://ntcore.com/4gb-patch/) to your ForgedAlliance executable. This lets it use more virtual memory, and avoids crashes related to memory access.