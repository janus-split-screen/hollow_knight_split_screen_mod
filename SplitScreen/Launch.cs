using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GlobalEnums;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace SplitScreen;

/// Starting straight into a session, for launchers such as Janus. Without these arguments nothing here does anything.
///   --ss-players 2          this many players, on the controllers in the order the game sees them
///   --ss-load last|new|menu the last saved game (a new one if there is none), a new one in a free slot, or the main menu
///   --ss-size 1920x1080     a window of this size, whatever the game's own settings say
///   --ss-names Ann,Bo       what to call the players
public static class Launch {
    public static int Players; // 0: not started by a launcher
    /// What is said on the screen about a controller that isn't there.
    public static string Missing;
    private static string[] names = new string[0];
    private static string load;
    private static int width, height;
    private static float sized;
    private static bool gather;
    private static GameManager gm => GameManager.UnsafeInstance;

    public static string Name(int id) => id < names.Length && names[id] != "" ? names[id] : Lang.T("Player {0}", id + 1);

    public static void Read(string[] a) {
        for (int i = 0; i < a.Length; i++) {
            if (!a[i].StartsWith("--ss-")) continue;
            string key = a[i].Substring(5), v = i + 1 < a.Length && !a[i + 1].StartsWith("--") ? a[++i].Trim() : "";
            bool ok = v != "";
            if (ok) switch (key) {
                case "players": ok = int.TryParse(v, out int n) && n is >= 1 and <= Coop.Max; if (ok) Players = n; break;
                case "load": ok = v is "last" or "new" or "menu"; if (ok) load = v; break;
                case "names": names = v.Split(',').Select(x => x.Trim()).ToArray(); break;
                case "size":
                    var p = v.Split('x'); int w = 0, h = 0;
                    ok = p.Length == 2 && int.TryParse(p[0], out w) && int.TryParse(p[1], out h) && w >= 320 && h >= 180;
                    if (ok) { width = w; height = h; }
                    break;
                default: ok = false; break;
            }
            if (ok) Plugin.Log.LogInfo($"Launch setting {key}: {v}"); else Plugin.Log.LogWarning($"Launch setting --ss-{key} {v} ignored: unknown, or not a fitting value");
        }
        gather = Players > 1;
    }

    public static void Tick() {
        Missing = null;
        if (width > 0 && Time.realtimeSinceStartup > sized && (Screen.width != width || Screen.height != height || Screen.fullScreenMode != FullScreenMode.Windowed)) {
            sized = Time.realtimeSinceStartup + 1f;
            Screen.SetResolution(width, height, FullScreenMode.Windowed);
        }
        if (gm == null) return;
        if (gm.gameState == GameState.MAIN_MENU) {
            gather = Players > 1; // whichever game is chosen, everybody is in it
            var ui = UIManager.instance;
            if (load is "last" or "new" && ui != null && ui.menuState == MainMenuState.MAIN_MENU && !ui.IsFadingMenu && gm.inputHandler.acceptingInput) { bool fresh = load == "new"; load = null; EarlyDriver.Instance.StartCoroutine(Load(fresh)); }
            return;
        }
        if (!gather || gm.gameState != GameState.PLAYING) return;
        var pads = Controls.ForLaunch();
        // Player 1 on the keyboard needs none. Theirs stays free for one more player, unless there are too few.
        int less = Controls.KeyboardOnly && pads.Count < Players ? 1 : 0;
        if (pads.Count + less < Players) Missing = Lang.T("Waiting for the controller of {0}", Name(pads.Count + less));
        if (!Coop.Playing || Coop.Pending != null) return;
        for (int id = 1; id < Players; id++) {
            if (Coop.ById(id) != null) continue;
            if (id - less >= pads.Count) return;
            var pad = pads[id - less];
            if (!Controls.Free(pad)) return;
            // Nobody may have touched a controller yet, and only then the game sets up the buttons.
            if (gm.inputHandler.activeGamepadType == GamepadType.NONE) gm.inputHandler.ControllerActivated(pads[0]);
            Coop.Join(pad);
            return; // one after the other; not possible right now: again in the next frame
        }
        gather = false; // everybody has been here: from now on people may leave
    }

    /// As if the save had been picked in the main menu.
    private static IEnumerator Load(bool fresh) {
        var p = Platform.Current as DesktopPlatform;
        if (p == null) yield break;
        string At(int slot) => p.GetSaveSlotPath(slot, Platform.SaveSlotFileNameUsage.Primary);
        var slots = Enumerable.Range(1, 4).ToList();
        if (!fresh) foreach (int slot in slots.Where(i => File.Exists(At(i))).OrderByDescending(i => File.GetLastWriteTimeUtc(At(i)))) {
            SaveStats stats = null; bool read = false;
            gm.GetSaveStatsForSlot(slot, s => { stats = s; read = true; });
            while (!read) yield return null;
            if (stats == null || stats.permadeathMode == 2) continue; // damaged, or a Steel Soul that has died
            Plugin.Log.LogInfo("Loading save slot " + slot);
            UIManager.instance.StartCoroutine(UIManager.instance.HideCurrentMenu());
            gm.LoadGameFromUI(slot);
            yield break;
        }
        int free = slots.Find(i => !File.Exists(At(i)));
        if (free == 0) { Plugin.Log.LogWarning("Every save slot is in use. Staying in the main menu"); yield break; }
        Plugin.Log.LogInfo("New game in save slot " + free);
        gm.profileID = free;
        UIManager.instance.StartNewGame();
    }

    /// Nobody should have to answer the questions of the very first start on the sofa. All of it can be changed in the options.
    [HarmonyPatch(typeof(StartManager), "Start")]
    private static class FirstStartPatch {
        private static void Prefix() {
            if (Players == 0 || !Platform.Current.IsPlayerPrefsLoaded) return;
            var d = Platform.Current.LocalSharedData;
            foreach (var key in new[] { "GameLangSet", "VidOSSet", "VidBrightSet" }) if (d.GetInt(key, 0) == 0) d.SetInt(key, 1);
            d.Save();
        }
    }
}
