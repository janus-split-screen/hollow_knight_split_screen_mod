# Split Screen for Hollow Knight

Local co-op for up to four players. Everybody is a real, fully playable Knight in the same room.
Players share a view that zooms out as they spread out; the screen only splits when that isn't enough.

## Install

Download `hollow-knight-split-screen-installer.zip` from the [newest release](https://github.com/janus-split-screen/hollow_knight_split_screen_mod/releases/latest) and unpack it. Then:

| System | |
| --- | --- |
| Windows | Double click `install_windows.bat`. If Windows warns about an unknown program: *More info*, *Run anyway* |
| macOS | Double click `install_mac.command`. If macOS refuses: *System Settings*, *Privacy & Security*, *Open Anyway* |
| Linux, Steam Deck | Run `bash install_linux.sh` in the unpacked folder |

That's all: the installer finds the game (Steam or GOG), puts [BepInEx 5](https://github.com/BepInEx/BepInEx) and the newest version of
the mod in, backs up your saves once, and on Linux and macOS sets the Steam launch options (it asks you to close Steam for that).
Start the game as usual.

- **Update:** run the installer again.
- **Remove:** `install_windows.bat -Uninstall`, `bash install_mac.command --uninstall` or `bash install_linux.sh --uninstall`.
- **Not found:** the installer asks for the game's folder. It can also be given: `-GameDir "D:\Games\..."` or `--game-dir "..."`.

Your saves: what you do together is saved in player 1's normal save file.

Tried so far: the installer on Linux, Windows and macOS against stand-ins for a game folder, the mod in the real game only on Linux (the Windows version under Proton).

## Janus Split Screen

`janus/hk-split-screen` is a handler for [Janus Split Screen](https://janus-split-screen.org) (1.0.4 or newer): choose the players and launch,
and everybody is in the same game with their own controller.

1. Unpack `hk-split-screen-janus.zip` from the [newest release](https://github.com/janus-split-screen/hollow_knight_split_screen_mod/releases/latest) into `~/.config/janus/games/`.
   The mod and BepInEx needn't be installed in the game: the handler downloads them, and every new release of the mod by itself at the next launch.
   While the repository is private, that needs GitHub's `gh`, logged in with access to it.
2. Start the game once from Steam, up to the title screen, so that Steam sets up Proton. It has to be the Windows version.
3. Set the game's controller setting in Steam to *Disable Steam Input*. Janus says so if it isn't.

- Your Steam install and your real saves are never written. Every profile has its own saves and split screen options; player 1's are used.
  The option *Copy my Steam saves* starts a profile that has none with a copy of yours. There are no Steam achievements in these sessions.
- *Start with* chooses between the last save, a new game and the main menu.
- If your version of Janus supports it (`Game.localJoin`), Start on another controller joins during play.
- Stopping the session from Janus closes the game at once: what happened since the game last saved is lost. *Quit to menu* saves.
- The handler hub has another one for this game, `hollow-knight`, with a game for every player and a different mod. Both can be installed;
  Janus then uses this one, because it comes first by name. Move the folder `hk-split-screen` away to have the other one back. They use the same saves of a profile.

Other launchers can use the same arguments: `--ss-players 2`, `--ss-load last` (or `new`, `menu`), `--ss-size 1920x1080`, `--ss-names Ann,Bo`.
Without them nothing changes.

## Playing

- **Join:** in a room, press Start on a free controller, or use *Add a Player* in the pause menu.
  If player 1 plays on the keyboard,
  turn on *Player 1 uses keyboard only* to free their controller: three can then play with two controllers. Turned off again, player 1 gets a free controller,
  or the next one somebody gives up.
- **Leave:** *Remove Player ...* in the pause menu. Player 1 can't leave. Whoever comes back has the masks and soul they left with, or full health if somebody has rested since.
- Everybody has their own colour: white, red, green and gold for players 1 to 4. It also shows when they fall into spikes or acid, and in scenes that play with a copy of the Knight, such as arriving in a dream. Only the stag ride and the other films show a white Knight. To pick others: *Split Screen Options*, *Player colours*. Everybody has the game's own health and soul display in their corner. Anybody can open the pause menu, the inventory, shops and talk.
- If a controller disconnects the game pauses. Press Start on any free one to take over again.
- **Zoom:** right stick down zooms out, up zooms in, pressing it resets. On the keyboard: `-`, `=` and `0`.
- **Look up and down:** D-pad up and down, while several play. The D-pad also still counts as a direction, so up next to a bench sits down.
- **Revive:** stand next to a fallen player and hold Up.

## Rules

| Situation | What happens |
| --- | --- |
| Players touch | They pass through each other |
| One reaches an exit or door | They wait there until everybody has come, on the ground, or floating where there is none. Jump goes back |
| Players pick different exits | All wait. You move on once you agree |
| One dies | They lie where they fell. Somebody beside them with at least two masks can hold Up to split their masks between the two. If the others leave the room, they take the body along. When something important starts there (a fight, a boss, a dream), the fallen player gets up with one mask. Geo is kept |
| Everybody dead | The normal death: back to the bench, with one shade. Only this breaks fragile charms |
| Somebody rests at a bench, or you wake from a dream | Everybody is healed, and the dead come back |
| A room locks for a fight | Players stop at the entrance until all have come; Jump goes back. Where the game has no entrance to stop at, the others are brought inside when the gates shut |
| Enemies | Bosses and strong enemies have 50% more health for each player after the first, ordinary ones 25% |
| Cutscenes | One full view; the others step out until it is over. Whoever sets a scene off is the one in it |

Health and soul are separate. Geo, items, charms, abilities and the map are shared.

*Split Screen Options* in the pause menu changes the rules for death, locked rooms, tougher enemies and exits, splitting, the dividing line,
automatic zoom, colours and keyboard only. The return time and the keys are in `BepInEx/config/splitscreen.coop.cfg`.

## Known limits

- Charms are the same for everybody; each player has their own Grimmchild, shield, weaverlings and hatchlings. Tougher enemies are done by making hits weaker, so a hit takes less than the nail's normal damage.
- At the widest zoom, dark foreground scenery can hide a Knight near the bottom of the screen.
- Very rarely a player may end up outside the room. They are put back beside a partner within a second.
- A station bell once got stuck while a player rang it; this couldn't be repeated. If something that held a player is gone or has forgotten them, they are let go after three seconds; otherwise quit to the menu and reload.
- Elder Hu and No Eyes once couldn't be fought in an early test. It didn't happen again in eight repeats, and the cause isn't known. If it does, leave the room and come back.
- Tested by script, not by people playing it through; see below.

## What has been tested

All of it by script with virtual controllers, nearly always with two players. Story progress was set rather than earned, players were put where a
scene or fight begins, and in fights they hit harder and were healed. So this shows that things work for several players, not how hard they are.

- **Basics:** joining, leaving and coming back, lost controllers, the menu, every rule for death and locked rooms, reviving, taking a body along,
  doors, benches, hot springs, water, shops, conversations, the stag, trams, lifts, quitting and loading, and random play with two, three and four
  players in the Crossroads, Greenpath, Fungal Wastes and City of Tears.
- **Scenes set off by player 2:** all spells, Crystal Heart, Monarch Wings, Isma's Tear, Shade Cloak, the Dreamers, the Beast's Den trap, Hornet's
  scenes, the Troupe Master, the Abyss memory, dream exits, tolls, tablets, vessel and mask shards.
- **Fights to the end:** Gruz Mother, Vengefly King, Brooding Mawlek, False Knight, Hornet (both), Massive Moss Charger, Mantis Lords, Soul Master,
  Watcher Knights, Collector, Dung Defender, Flukemarm, Uumuu, Nosk, Broken Vessel, Crystal Guardian, Enraged Guardian, Hive Knight, Traitor Lord,
  Grimm, Nightmare King Grimm, Failed Champion, Soul Tyrant, Lost Kin, White Defender, Grey Prince Zote, all seven dream warriors.
- **Colosseum and Godhome:** the three trials, statue fights, the five pantheons and the four bindings. The Eternal Ordeal only for about a minute.
- **Endings:** the Hollow Knight, Dream No More and Absolute Radiance through to the credits; the one with Hornet sealed in up to where its film starts.
  The fifth, with the delicate flower, wasn't tried.
- **Charms:** compared between two players: nail, spell, focus, protection, speed and companion charms, and changing them at a bench.
- **Shown in pictures (0.5.0):** waiting at 30 exits in 8 rooms, the colours in spikes, acid, death and a dream arrival, names of places above the displays, and the menu pages.
- **Starts of fights,** in Godhome's arenas with three players who change places during the roar: nobody is left covering their ears. Thirty bosses, ten of which roar.
- **Janus:** the handler (0.4.0) in a real Janus session on an invisible screen, from launch to playing, with two, three and four controllers made like
  Janus's own: each moves only its own Knight, a late joiner, the start options, copied saves, kept options. Button presses were
  put in inside the game. Not yet from Janus's own menu, or with real controllers.

Not tested: a whole playthrough; Gathering Swarm, Wayward Compass, Fragile Greed, Dream Wielder, Nailmaster's Glory, Steady Body, Heavy Blow and
Carefree Melody; Hornet's later scene at Kingdom's Edge; the brazier in the Howling Cliffs; the avalanche at the Cast-Off Shell; the last door in the
Temple of the Black Egg; and the native Linux and macOS versions.

## Development

The build needs the .NET SDK and a copy of the game. Paths of your computer go into `tools/local.env` (see `tools/env.sh`).

`SplitScreen/` is the mod. `Harness/` is a test-only plugin that runs C# snippets inside the game and provides
virtual controllers; it does nothing unless `$HKSS_PORT` is set, and isn't in the package.

- `tools/build.sh SplitScreen Harness` builds into the dev copy of the game.
- `tools/run-headless.sh` runs the dev copy in an invisible session without sound or input devices.
- `tools/snippet.sh tests/random.cs 240` plays at random and checks the rules in every frame.
- `tools/play.sh` plays the dev copy on the desktop, with its own saves.
- `tools/package.sh` makes what a release consists of, `tools/release.sh` publishes it; `tools/janus-session.sh` runs the handler in a real Janus session on an invisible screen.
