// Hollow Knight, all in one game - Unity 6 (Mono). The game has no multiplayer; co-op comes from the Split Screen
// mod, which is downloaded from its repository (newest release): up to 4 players in ONE game
// (Game.localMultiplayer), which gets every player's controller. One shared view that splits when the players
// are far apart.
//
// - Works with the build Steam installed: the native Linux one, or the Windows one under Proton (onGameResolved).
// - Janus's own BepInEx loads the mod, in the per-session mirror: the Steam install is never written. A BepInEx
//   in the install, and its mods, stay out of these sessions (mirrorExclude).
// - Every profile has its own home and Wine prefix, and so its own saves (isolation "full").
// - Goldberg: the game starts without Steam, so nothing here can reach the real achievements or the Steam Cloud.
// - The mod's options changed in the game are kept per profile (keepOptions): the mirror is rebuilt at every launch.
// - The mod skips the questions of the very first start (language, picture size, brightness).
// - Steam Input mode has no reliable order of the controllers, so it is off.
Game.appid = 367520;
Game.minimumJanusVersion = "1.0.5";
Game.name = "Hollow Knight";
// The Windows build's file, so that Janus gives a never-started one its first run; onGameResolved has the last word.
Game.exeName = "hollow_knight.exe";
Game.maxPlayers = 4;
Game.localMultiplayer = true;
Game.localJoin = true;             // Start on another controller joins the running game
Game.lateJoin = false;             // older Janus: a late joiner would get a game of their own
Game.isolation = "full";
Game.borderless = false;
Game.steamInput = false;
Game.goldberg = true;
// Put there by onMirrorReady, before Janus installs BepInEx and the plugin.
Game.bepinexPlugins = ["~/.local/share/janus/mods/367520/split-screen/SplitScreen.dll"];
Game.mirrorExclude = ["BepInEx", "winhttp.dll", "libdoorstop.so", "run_bepinex.sh", "doorstop_config.ini",
                      ".doorstop_version", "changelog.txt", "unity.lock"];
Game.hostPlayer = 1;
Game.hostNote = "The game is saved in this profile";

// --- The mod: the newest release of its repository -------------------------------
// Looked up at every launch and kept in ~/.local/share/janus/mods/; offline, the one from last time is used.
const REPO = "janus-split-screen/hollow_knight_split_screen_mod";
const modDir = ctx => ctx.profilesDir.replace(/\/profiles\/?$/, "") + `/mods/${ctx.appid}/split-screen`;

// The newest release: {tag, to(path): downloads its SplitScreen.dll}.
function newest() {
  const r = Janus.fetchJson(`https://api.github.com/repos/${REPO}/releases/latest`, {timeout: 10});
  const a = r.assets.find(a => a.name === "SplitScreen.dll");
  const opts = {label: "Split Screen " + r.tag_name}, sha = (a.digest || "").replace(/^sha256:/, "");
  if (sha) opts.sha256 = sha;
  return {tag: r.tag_name, to: p => Janus.download(a.browser_download_url, p, opts)};
}

// Path of the newest SplitScreen.dll there is.
function fetchMod(ctx) {
  const dir = modDir(ctx), current = `${dir}/current.txt`, dll = `${dir}/SplitScreen.dll`;
  const have = Janus.exists(current) && Janus.exists(dll) ? Janus.readFile(current).trim() : "";
  try {
    const r = newest();
    if (r.tag !== have) {
      const tmp = `${dir}/download.dll`;
      Janus.mkdir(dir);
      r.to(tmp);
      Janus.copy(tmp, dll);
      Janus.remove(tmp);
      Janus.writeFile(current, r.tag + "\n");
      Janus.log(`Split Screen ${r.tag} downloaded`);
    }
  } catch (e) {
    if (!have)
      throw new Error(`The Split Screen mod couldn't be downloaded from github.com/${REPO}: ${e.message} ` +
                  "Check the internet connection.");
    Janus.warn(`Couldn't look for a newer Split Screen mod; using ${have}.`);
  }
  return dll;
}

Janus.addOption("start", {
  label: "Start with",
  description: "Last save: straight into player 1's last game, or a new one if there is none. " +
               "New game: in a free save slot. Main menu: player 1 chooses, then everybody is there.",
  type: "choice", choices: ["Last save", "New game", "Main menu"], default: "Last save"});
Janus.addOption("importSave", {
  label: "Copy my Steam saves",
  description: "Copy your own saves into a profile that has none yet. It is a copy: " +
               "the real saves are never written. Nobody: everybody starts their own game.",
  type: "choice", choices: ["Nobody", "Only the Steam account's player", "Every player 1"], default: "Nobody"});

Game.launchMessage =
  "Everybody plays in the same game. It is saved in player 1's profile.\n\n" +
  "Somebody is down? Stand next to them and hold Up: you share your masks.\n\n" +
  "To leave a room, everybody goes to the same exit. " +
  "Options and leaving: in the pause menu.";

// Where a build keeps its saves.
const LINUX_DATA = ".config/unity3d/Team Cherry/Hollow Knight";
const WINDOWS_DATA = "drive_c/users/steamuser/AppData/LocalLow/Team Cherry/Hollow Knight";
const slots = dir => Janus.glob(`${dir}/user[1-4].dat`);

Game.profileInfo = function (ctx) {
  const dirs = [`${ctx.saveRoot}/compatdata/pfx/${WINDOWS_DATA}`, `${ctx.saveRoot}/home/${LINUX_DATA}`];
  if (!Janus.exists(`${ctx.installDir}/hollow_knight.exe`)) dirs.reverse();
  const n = slots(dirs[0]).length || slots(dirs[1]).length;
  return n ? `${n} saved ${n === 1 ? "game" : "games"}` : "No saves yet";
};

function importSave(ctx) {
  const who = ctx.options.importSave;
  if (who === "Nobody" || (who !== "Every player 1" && !ctx.profile.owner)) return;
  const dst = ctx.isProton ? `${ctx.winePrefix}/${WINDOWS_DATA}` : `${ctx.home}/${LINUX_DATA}`;
  if (slots(dst).length) return;
  // The saves of the installed build, else those of the other one: the files are the same.
  const real = [`~/${LINUX_DATA}`, `${ctx.installDir}/../../compatdata/${ctx.appid}/pfx/${WINDOWS_DATA}`];
  if (ctx.isProton) real.reverse();
  const src = real.find(d => slots(d).length);
  if (!src) { Janus.warn("No save of Hollow Knight found to copy. A new game starts."); return; }
  Janus.mkdir(dst);
  for (const f of slots(src)) Janus.copy(f, `${dst}/${f.split("/").pop()}`);
  Janus.log(`saves copied from ${src}`);
}

// The mod's options file lives in the profile's home or Wine prefix; the mirror gets a link to it.
function keepOptions(ctx) {
  const name = "splitscreen.coop.cfg";
  const dir = ctx.isProton ? `${ctx.winePrefix}/drive_c/splitscreen` : `${ctx.home}/.config/splitscreen-hollowknight`;
  Janus.mkdir(dir);
  if (!Janus.exists(`${dir}/${name}`)) Janus.writeFile(`${dir}/${name}`, "");
  Janus.mkdir(`${ctx.gameDir}/BepInEx/config`);
  Janus.symlink(`${dir}/${name}`, `${ctx.gameDir}/BepInEx/config/${name}`);
}

// Which build is installed. Janus takes the Proton version from the Wine prefix that Steam makes at the first start.
Game.onGameResolved = function (info) {
  if (info.isNative) return {exeName: "hollow_knight.x86_64"};
  if (!info.isProton)
    Janus.error("Start Hollow Knight once from Steam, up to the title screen, quit it again, then start it here.");
  return {exeName: "hollow_knight.exe"};
};

Game.onMirrorReady = function (ctx) {
  fetchMod(ctx);
  keepOptions(ctx);
};

Game.play = function (ctx) {
  importSave(ctx);
  // Steam's "don't look at this controller" lists (Janus started from Steam) name the same Xbox pad
  // that Janus's virtual ones pretend to be. null removes them: for Proton an empty list of exceptions
  // means "no controllers at all".
  ctx.env.SDL_GAMECONTROLLER_IGNORE_DEVICES = ctx.isProton ? null : "";
  ctx.env.SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT = ctx.isProton ? null : "";
  // The hub's handler found this game freezing within minutes through gamescope's WSI layer (Unity 6 waits for
  // a picture that never gets finished), and not without it.
  ctx.env.ENABLE_GAMESCOPE_WSI = "0";

  if (ctx.width && ctx.height)
    // Unity's own arguments are only good for the start; the mod keeps the size.
    ctx.gameArgs.push("-screen-fullscreen", "0", "-screen-width", String(ctx.width), "-screen-height", String(ctx.height),
                      "--ss-size", `${ctx.width}x${ctx.height}`);
  const players = ctx.players || [], n = ctx.numPlayers || players.length || 1;
  ctx.gameArgs.push("--ss-players", String(n),
                    "--ss-load", {"New game": "new", "Main menu": "menu"}[ctx.options.start] || "last");
  const names = players.map(p => p.profile.name.replace(/[,\s]+/g, " ").replace(/^[\s-]+/, "").trim());
  if (names.some(x => x)) ctx.gameArgs.push("--ss-names", names.join(","));
};
