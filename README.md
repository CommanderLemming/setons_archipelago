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
- The main con of this approach is that you will not get the original cutscenes/mission briefs between missions. These are copyrighted and FAF does not have access to them.
  - I personally recommend buying SupCom 1 and playing the base campaigns at some point. You'll likely have to do the workarounds at the bottom of this doc to make the games work, but the intro/end cutscenes are great.
  
## Development Process, and AI Disclaimer
- I chose to use AI to do this project because I know very little about .NET apps and LUA scripting. I've done software development for work, but it has been a mix of other languages/functionality. I've learned from this project that modding is a different beast. If I went back and did this project manually, it would've likely been a couple months of trial/error + documentation reading to develop skills in modding a fairly old game. The main issue here would've been the time investment in skills that I likely will not use again.
- I am aware that's a dealbreaker for a lot of people - My first 1-2 commits on this repo are human-made, and aimed to move from .NET 8 to .NET 10 since it was the most recent version of .NET that works with Archipelago network-wise. The early commits also fixed a few bugs with the original code, such as:
  - Loyalist had a leading space character in the data file
  - The client hard-coded Qsfff's directories into the .NET code, so the user-entered file paths were ignored
  - ^If you want to pick up from human-only code and do this project differently, this would be where to do it.
- I prompt with a target of a small piece of functionality in plan mode, read through it and double-check everything + add/remove stuff as necessary from the plan, let it run, then spot-check the code myself. Once a piece of functionality is done, wipe context. I'm aiming to do a bigger code readability pass since some of the loops get a little gross. Commits are all human after this review, which is why the commit documentation is pretty horrible (sorry about that).
- Once a decent enough grouping of new features/functionality exists, I try to play through a quick test run and look for issues
- I'm also aiming to keep the markdown files as 90%+ human written to inspire a bit more confidence that I didn't just fling AI at the problem and hope for the best.
- Classifying units has been a manual process - I just had AI throw me together `tools/logic_editor.py`, and then I went and classified things myself. Most of the bread-and-butter units are in a progression + useful classification, with some arbitrary unlock spot like needing t2 econ around mission 2-3. The rest are useful, and late game artillery/niche units/T1 radar + sonar/nukes are marked filler.

## Credit
- Based on original code by **Qsfff**: the apworld, client, and the unlock and objective design. See their repo [here](https://github.com/Qsfff/Supreme-Commander-APworld)
- [FAF Project](https://www.faforever.com/)
- [FAF Unit database](https://fafunits.com/)
- [FAF modding info](https://wiki.faforever.com/en/Development/Modding)

## How it works
- **`mod/SupComAP/`: FAF sim mod.** Hooks the game's shared Lua. The original FAF mission files are never modified.
  - Restricts your army to the units you've received from the multiworld.
  - Swaps your commander and starting units to the faction the seed picked for the mission
    (FAF defaults to the mission's normal faction).
  - Writes `APLOG-...` lines to the game log when objectives and missions are completed.
  - Displays feed of items exchanged between players
    - Green = stuff sent to you
    - Blue = stuff sent from you to others
    - Grey = stuff exchanged between others
- **`client/`: C# client.** Talks to the Archipelago server and tracks progress.
  - Installs the mod into FAF's mods folder when you initially connect, if you don't have it. <!-- TODO: maybe remove this and just let people do it? -->
  - Writes `ap_state.lua` (mission, faction, difficulty, unlocks) for the mod to read.
  - Reads the mod's log lines and sends the location checks.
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
### TODO
2. Set a path to your maps & mods folder. If blank, we'll default to whatever path is defined in `C:\ProgramData\FAForever\fa_path.lua`
  - i.e. if you have FAF installed in a drive besides C:/, you NEED to configure this.

## Playing
1. Generate a seed with the apworld, then connect the client.
2. Click an unlocked mission in the client's Launcher tab. The panel next to the grid shows the
   steps below for that mission.
3. In the FAF client's co-op section, choose the campaign (e.g. **Vanilla Cybran campaign**), then the mission
   (e.g. **Liberation - V20**). Host it alone, with a password so nobody joins.
4. In the lobby, open **Mods** and enable **SupComAP (Archipelago)**.
 - You may want to also set other UI mods, or set the speed to adjustable for QOL
5. Set your faction to match the mission, then launch. Leave the client open while you play.

The client keeps updating unlocks while you play. Finishing a mission unlocks its neighbours on
the grid. Beating the bottom-right mission completes the goal!

## Features on my radar (in rough order)
1. Rework the original code to use a mod, and remove all copyrighted content. Test with the Cybran campaign on multiple factions. <- we are here
2. Nicer display of console events in-game and polish for an initial release back to discord
- Update the options editor since it is WONKY in the archipelago client
- More accessibility work/readability on the client, potentially merge the console + map to one tab, or make the grid have (locked), (complete), (available) labels on them for colorblind users
- ^Code readability pass and a release here - ideally make the repo public and share for more people to test and break
3. Support for all SupCom 1 missions on the FAF client and FA missions, do another functional test <- we are here
4. Unlockable unit cap
5. Buffs to units/economy (and maybe debuff traps)
6. Synchronous Events -> E.g. spawn units that attack, death link, etc.
7. Distribute events to missions if a player is playing async (maybe set mission timestamps on events?)
8. Total Mayhem unit support
9. Bells and whistles -> Ideally a sound effect when a console event happens in the game. Maybe special ones for deathlink.

## Features I am not planning to implement, but have thought about
- Support for FAF-made seraphim campaign or others (in my experience, these have been difficulty-tuned a bit too high for the average comp-stomper)
- Co-op support - From a naiive point of view I think this is going to be a can of worms. Unless both plays have the mod/are hooked into the same user/there is NO network delay, there's a risk of the game state desyncing between players
- Save files? I think that these are not available in FAF, at least poking around the menu. If I've missed it somehow, it might butches synchronous events w/ save-scumming, but idk

## Feedback
- Tag me in the Archipelago discord @commanderlemming (I may not respond to DMs due to the rampant scams)

## Installing FAF/Getting Supreme Commander FA if you've never played before
- First, install Supreme Commander Forged Alliance, either from Steam or GOG
- Second, install Forged Alliance Forever
- FAF should have buttons in the upper-left menu that let you see all of your file locations, including the map/mods folder needed
- A REALLY common issue with running Forged Alliance on newer PCs is your audio settings. Windows has some nonsense in 11 that absolutely brutalizes old games
  - Open control panel -> hardware and sound -> Manage audio devices (under sound)
  - Find your audio device -> right click -> properties -> advanced
  - Turn the default format down to the lowest Hz you can (usually CD or DVD quality, studio at 24 bit works for me)
  - Turn off audio enhancements, and apply
- If it mysteriously crashes ~30-40mins into a game, you may need to also apply the [4GB patch](https://ntcore.com/4gb-patch/) to your ForgedAlliance executable. This lets it use more virtual memory, and avoids crashes related to memory access.