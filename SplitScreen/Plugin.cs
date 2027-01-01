using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SplitScreen;

public enum DeathRule { Revive, Respawn, WaitForBench, Restart }
public enum ArenaRule { WaitForEverybody, BringEverybody }
public enum Toughness { Off, Light, Normal, Hard }
public enum ExitRule { WaitForEverybody, FirstPlayer }
public enum Divider { Diagonal, Straight }

[BepInPlugin("splitscreen.coop", "Split Screen", "0.5.5")]
public class Plugin : BaseUnityPlugin {
    public static ManualLogSource Log;
    public static ConfigEntry<bool> KeyboardOnly, Split, DynamicZoom, CheckUpdates;
    public static readonly ConfigEntry<Tint>[] Tints = new ConfigEntry<Tint>[Coop.Max];
    public static ConfigEntry<DeathRule> Death;
    public static ConfigEntry<ExitRule> Exits;
    public static ConfigEntry<ArenaRule> Arenas;
    public static ConfigEntry<Toughness> Enemies;
    public static ConfigEntry<Divider> Line;
    public static ConfigEntry<float> RespawnDelay;
    public static ConfigEntry<KeyCode> ZoomOut, ZoomIn, ZoomReset;

    private void Awake() {
        Log = Logger;
        var outdated = Trouble.Outdated();
        if (outdated != null) Log.LogWarning($"The game is version {outdated}. Split Screen is made for {Trouble.Needed} or newer: please update the game");
        // Half a mod does more harm than none, so it is all or nothing, and the title screen says which.
        var harmony = new Harmony("splitscreen.coop");
        bool loaded = false;
        try { loaded = Load(harmony); } catch (System.Exception e) { Log.LogError(e); }
        if (!loaded) {
            harmony.UnpatchSelf();
            Log.LogError("Split Screen could not load. The errors above say why");
        }
        if (outdated != null || !loaded) Trouble.Tell(outdated, !loaded, Info.Metadata.Version);
    }

    private bool Load(Harmony harmony) {
        Launch.Read(System.Environment.GetCommandLineArgs());
        KeyboardOnly = Config.Bind("Players", "Player 1 uses keyboard only", false, "Frees player 1's controller for somebody else.");
        var first = new[] { Tint.White, Tint.Red, Tint.Green, Tint.Gold };
        for (int i = 0; i < Coop.Max; i++) Tints[i] = Config.Bind("Players", $"Colour of player {i + 1}", first[i], "While several play. White is the Knight's own.");
        Death = Config.Bind("Rules", "When a player goes down", DeathRule.Revive, "Revive: they lie where they fell until somebody next to them holds Up, which splits that player's masks between the two. They also get up when somebody rests, and with one mask when a fight starts in a room the others have carried them to. Respawn: the same, but they also come back by themselves after a while. WaitForBench: only when somebody rests, or in the next room. Restart: everybody dies, as in the normal game.");
        RespawnDelay = Config.Bind("Rules", "Seconds until a dead player returns", 8f, new ConfigDescription("Only for Respawn.", new AcceptableValueRange<float>(1f, 60f)));
        Exits = Config.Bind("Rules", "Leaving a room", ExitRule.WaitForEverybody, "WaitForEverybody: all players have to choose the same exit. FirstPlayer: whoever leaves takes everybody along.");
        Arenas = Config.Bind("Rules", "Rooms that lock for a fight", ArenaRule.WaitForEverybody, "WaitForEverybody: players stop at the entrance until all are there, then the fight begins. BringEverybody: the first one starts it and the others are brought along.");
        Enemies = Config.Bind("Rules", "Tougher enemies", Toughness.Normal, "Extra health for every player after the first. Bosses and other strong enemies: Light 25%, Normal 50%, Hard 100%. Ordinary enemies: half of that.");
        Split = Config.Bind("View", "Split the camera", true, "Off: always one view.");
        DynamicZoom = Config.Bind("View", "Zoom out when players spread out", true, "");
        Line = Config.Bind("View", "Dividing line", Divider.Diagonal, "");
        ZoomOut = Config.Bind("Keys", "Zoom out", KeyCode.Minus, "Controllers: right stick down");
        ZoomIn = Config.Bind("Keys", "Zoom in", KeyCode.Equals, "Controllers: right stick up");
        ZoomReset = Config.Bind("Keys", "Reset zoom", KeyCode.Alpha0, "Controllers: press the right stick");

        CheckUpdates = Config.Bind("Updates", "Say when there is a newer version", true, "Asks github.com at every start. Nothing is downloaded or installed by itself.");

        // One class at a time, so that the log names everything that doesn't fit this game.
        int failed = 0;
        foreach (var type in typeof(Plugin).Assembly.GetTypes())
            try { harmony.CreateClassProcessor(type).Patch(); }
            catch (System.Exception e) { failed++; Log.LogError($"Couldn't apply {type.FullName}: {e}"); }
        if (failed > 0) return false;

        var go = new GameObject("SplitScreen") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        go.AddComponent<EarlyDriver>(); go.AddComponent<LateDriver>(); go.AddComponent<Hud>();
        if (CheckUpdates.Value) EarlyDriver.Instance.StartCoroutine(Update.Check(Info.Metadata.Version));
        Log.LogInfo("Split Screen loaded");
        return true;
    }
}

[DefaultExecutionOrder(-32000)]
public class EarlyDriver : MonoBehaviour {
    public static EarlyDriver Instance;
    private void Awake() => Instance = this;
    private void Update() { Launch.Tick(); Coop.Tick(); Menu.Tick(); }
}

[DefaultExecutionOrder(32000)]
public class LateDriver : MonoBehaviour {
    private void LateUpdate() { Views.Frame(); Ears.Frame(); }
}
