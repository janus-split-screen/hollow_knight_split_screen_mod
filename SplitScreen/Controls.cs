using System.Collections.Generic;
using System.Reflection.Emit;
using GlobalEnums;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace SplitScreen;

/// Who holds which controller.
public static class Controls {
    private static InputDevice first; // player 1's controller, if they use one
    private static float keyboardUsed = -999f, padUsed = -999f;
    public static bool KeyboardOnly => Plugin.KeyboardOnly.Value;
    private static bool given;
    private static bool started, owed, alone; // owed: player 1 is to have the next controller nobody holds. alone: keyboard only, a frame ago
    /// Player 1 may use a controller again, but the others have them all.
    public static bool Waiting => owed && !KeyboardOnly;
    private static GameManager gm => GameManager.UnsafeInstance;

    /// A set of actions like player 1's, for one controller only.
    public static HeroActions Build(InputDevice pad) {
        var set = new HeroActions { Device = pad ?? InputDevice.Null };
        Copy(set);
        return set;
    }

    private static void Copy(HeroActions to) {
        var from = Coop.Slots[0].Actions != null && Coop.Cur != 0 ? Coop.Slots[0].Actions : gm.inputHandler.inputActions;
        foreach (var a in from.Actions) {
            var b = to.GetPlayerActionByName(a.Name);
            b.ClearBindings();
            foreach (var x in a.Bindings) if (x is DeviceBindingSource d) b.AddBinding(new DeviceBindingSource(d.Control));
        }
    }

    /// The game sets up the buttons when a controller is touched for the first time, and people can change them in the options.
    [HarmonyPatch]
    private static class RemapPatch {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new System.Reflection.MethodBase[] { AccessTools.Method(typeof(InputHandler), nameof(InputHandler.MapControllerButtons)), AccessTools.Method(typeof(InputHandler), nameof(InputHandler.SendButtonBindingsToGameSettings)) };
        private static void Postfix() { foreach (var s in Coop.Slots) if (s.Index > 0 && s.Actions != null) Copy(s.Actions); }
    }

    public static void Release() { if (gm != null) gm.inputHandler.inputActions.ExcludeDevices.Clear(); }

    private static bool Taken(InputDevice d) => Coop.Slots.Exists(s => s.Index > 0 && s.Pad == d) || Coop.Pending?.Pad == d;
    public static bool Free(InputDevice d) => d != null && d.IsAttached && !Taken(d) && (KeyboardOnly || d != first);
    /// Player 1's comes first, whichever it is.
    public static List<InputDevice> ForLaunch() { var all = InOrder(); if (!KeyboardOnly && first != null && all.Remove(first)) all.Insert(0, first); return all; }
    /// The controllers people are playing with.
    public static IEnumerable<InputDevice> Used() {
        if (first != null && !KeyboardOnly) yield return first;
        foreach (var s in Coop.Slots) if (s.Index > 0 && s.Pad != null && s.Pad.IsAttached) yield return s.Pad;
    }
    public static InputDevice FindFree() { foreach (var d in InputManager.Devices) if (Free(d)) return d; return null; }

    public static List<InputDevice> InOrder() { var all = new List<InputDevice>(); foreach (var d in InputManager.Devices) if (d.IsAttached) all.Add(d); return all; }

    /// With several players the right stick zooms, so looking is on the directional pad.
    public static bool LookUp(HeroActions a) => Coop.Joined ? !Coop.Current.Helping && Looks(true) : a.rs_up.IsPressed;
    public static bool LookDown(HeroActions a) => Coop.Joined ? Looks(false) : a.rs_down.IsPressed;
    private static bool Looks(bool up) {
        var s = Coop.Current;
        if (s.Index == 0 && KeyboardOnly) return false;
        if (s.Index > 0 || first != null) return On(s.Index > 0 ? s.Pad : first);
        foreach (var d in InputManager.Devices) if (!Taken(d) && On(d)) return true;
        return false;
        bool On(InputDevice d) => d != null && d.IsAttached && (up ? d.DPadUp : d.DPadDown).IsPressed;
    }

    [HarmonyPatch(typeof(HeroController), "Update")]
    private static class LookPatch {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code) {
            var up = AccessTools.Field(typeof(HeroActions), nameof(HeroActions.rs_up)); var down = AccessTools.Field(typeof(HeroActions), nameof(HeroActions.rs_down));
            bool skip = false; int n = 0;
            foreach (var c in code) {
                if (skip) { skip = false; c.opcode = OpCodes.Nop; c.operand = null; yield return c; continue; } // the IsPressed that follows
                if (c.opcode == OpCodes.Ldfld && (Equals(c.operand, up) || Equals(c.operand, down))) {
                    c.operand = AccessTools.Method(typeof(Controls), Equals(c.operand, up) ? nameof(LookUp) : nameof(LookDown));
                    c.opcode = OpCodes.Call; skip = true; n++;
                }
                yield return c;
            }
            if (n != 6) Plugin.Log.LogError("Looking up and down: the game has changed (" + n + ")");
        }
    }

    private static bool Touched(InputDevice d) => d.LeftStick.Vector.sqrMagnitude > 0.25f || d.DPad.Vector.sqrMagnitude > 0.25f
        || d.Action1.WasPressed || d.Action2.WasPressed || d.Action3.WasPressed || d.Action4.WasPressed;

    private static bool Start(InputDevice d) => d.GetControl(InputControlType.Start).WasPressed || d.GetControl(InputControlType.Menu).WasPressed
        || d.GetControl(InputControlType.Options).WasPressed || d.GetControl(InputControlType.Plus).WasPressed;

    private static bool Holding(InputDevice d) => d.GetControl(InputControlType.Start).IsPressed || d.GetControl(InputControlType.Menu).IsPressed
        || d.GetControl(InputControlType.Options).IsPressed || d.GetControl(InputControlType.Plus).IsPressed;

    public static void Tick() {
        if (gm.inputHandler == null) return;
        var p1 = gm.inputHandler.inputActions;
        if (p1.LastInputType is BindingSourceType.KeyBindingSource or BindingSourceType.MouseBindingSource)
            foreach (var a in p1.Actions) if (a.IsPressed) { keyboardUsed = Time.realtimeSinceStartup; break; }
        if (first != null && (!first.IsAttached || Taken(first))) { first = null; owed = true; } // unplugged, or somebody else's since player 1 took the keyboard
        if (!started) { started = true; alone = KeyboardOnly; }
        if (alone != KeyboardOnly) { alone = KeyboardOnly; if (!alone) { owed = first == null; given = true; } }
        if (KeyboardOnly) owed = false;
        else if (first != null) owed = false;
        // Whoever lost theirs comes first. Otherwise the one in use right now, as when it has just changed the option.
        else if (owed && !Coop.Slots.Exists(s => s.Index > 0 && s.Pad is { IsAttached: false })) {
            InputDevice next = null;
            foreach (var d in InputManager.Devices) if (d.IsAttached && !Taken(d) && (next == null || Touched(d) || d.Action1.IsPressed)) next = d;
            if (next != null) { first = next; owed = false; padUsed = Time.realtimeSinceStartup; Plugin.Log.LogInfo($"{Launch.Name(0)} has {first.Name}"); }
        }
        // From a launcher, player 1 has the first one.
        if (Launch.Players > 0 && !given && !KeyboardOnly && InOrder() is { } all && all.Count >= Launch.Players) {
            given = true;
            if (first == null && !Taken(all[0])) { first = all[0]; Plugin.Log.LogInfo($"{Launch.Name(0)} has {first.Name}"); }
        }
        foreach (var d in InputManager.Devices) {
            if (Taken(d) || !Touched(d)) continue;
            if (d == first) padUsed = Time.realtimeSinceStartup;
            // Somebody picking up a second controller while player 1 plays is not player 1.
            else if ((first == null || !Coop.Joined && !given) && !KeyboardOnly && Time.realtimeSinceStartup - Mathf.Max(padUsed, keyboardUsed) > 20f) { first = d; padUsed = Time.realtimeSinceStartup; }
        }

        var not = p1.ExcludeDevices;
        not.Clear();
        // In the pause menu and in rooms where a story is told every controller works.
        bool menu = gm.gameState is GameState.PAUSED or GameState.MAIN_MENU or GameState.CUTSCENE;
        if (!menu) foreach (var d in InputManager.Devices) if (Taken(d) || Coop.Joined && d != first || KeyboardOnly) not.Add(d);

        // Not always possible at once, as while the Knight is getting up.
        if (Wanted != null && (gm.gameState == GameState.MAIN_MENU || !Free(Wanted) || Coop.Slots.Count >= Coop.Max || Coop.Playing && Coop.Join(Wanted))) Wanted = null;
        if (Coop.Joined) WatchLost();
        foreach (var d in InputManager.Devices) {
            if (!Free(d) || !Start(d)) continue;
            var lost = Coop.Slots.Find(s => s.Index > 0 && !s.Pad.IsAttached);
            if (lost != null) { lost.Pad = d; lost.PadLost = false; lost.Actions.Device = d; lost.Joining = true; Plugin.Log.LogInfo($"Player {lost.Id + 1} continues on {d.Name}"); }
            else if (!Coop.Playing || !Coop.Join(d)) continue;
            if (!not.Contains(d)) not.Add(d); // this press must not pause the game as well
            swallow = Time.frameCount + 1;
            break;
        }
    }

    /// Chosen in the pause menu; joins as soon as the game goes on.
    public static InputDevice Wanted;
    private static int swallow;
    public static bool Swallow => Time.frameCount <= swallow;

    /// Pause once when somebody's controller goes away.
    private static void WatchLost() {
        foreach (var s in Coop.Slots) {
            if (s.Index == 0 || s.Pad == null) continue;
            if (s.Pad.IsAttached) s.PadLost = false;
            else if (!s.PadLost && Coop.Playing) { s.PadLost = true; Plugin.Log.LogInfo($"Player {s.Id + 1} lost their controller"); Coop.Pauser = s; gm.StartCoroutine(gm.PauseGameToggle()); }
        }
    }

    // The menus in front of the statues and doors in Godhome belong to whoever has opened them.
    private static MonoBehaviour menuOpen; private static Slot menuBy; private static bool menuSet;
    [HarmonyPatch]
    private static class OpenedPatch {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new System.Reflection.MethodBase[] { AccessTools.Method(typeof(BossChallengeUI), "Setup"), AccessTools.Method(typeof(BossDoorChallengeUI), "Setup") };
        private static void Prefix(MonoBehaviour __instance) { menuOpen = __instance; menuBy = Coop.Current; }
    }
    [HarmonyPatch(typeof(HollowKnightInputModule), nameof(HollowKnightInputModule.UpdateModule))]
    private static class ModulePatch {
        private static void Prefix(HollowKnightInputModule __instance) {
            bool own = menuBy != null && menuBy.Index > 0 && menuBy.Actions != null && Coop.Slots.Contains(menuBy) && menuOpen != null && menuOpen.isActiveAndEnabled && gm.gameState == GameState.PLAYING;
            if (!own && !menuSet) return;
            menuSet = own;
            var a = own ? menuBy.Actions : Coop.Cur != 0 && Coop.Slots[0].Actions != null ? Coop.Slots[0].Actions : gm.inputHandler.inputActions;
            __instance.MoveAction = a.moveVector; __instance.SubmitAction = a.menuSubmit; __instance.CancelAction = a.menuCancel;
            __instance.JumpAction = a.jump; __instance.AttackAction = a.attack; __instance.CastAction = a.cast;
        }
    }

    /// "Press any button" listens to one controller only. Everybody's should count.
    [HarmonyPatch]
    private static class AnyPatch {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new System.Reflection.MethodBase[] { AccessTools.Method(typeof(InputHandler), "Update"), AccessTools.Method(typeof(BossDoorChallengeCompleteUI), "Update") };
        private static void Prefix(out (InputDevice was, InputDevice now) __state) {
            __state = default;
            var ih = InputHandler.Instance;
            if (ih == null || !Coop.Joined || ih.gameController == null || ih.gameController.AnyButton.WasPressed) return;
            foreach (var d in InputManager.Devices) if (d.IsAttached && d.AnyButton.WasPressed) { __state = (ih.gameController, d); ih.gameController = d; return; }
        }
        private static void Finalizer((InputDevice was, InputDevice now) __state) {
            var ih = InputHandler.Instance;
            if (__state.now != null && ih != null && ih.gameController == __state.now) ih.gameController = __state.was;
        }
    }

    /// Called after InputHandler.Update: the other players' pause buttons.
    public static void WatchPause(InputHandler ih) {
        if (!Coop.Joined) return;
        foreach (var s in Coop.Slots) if (s.Joining && (s.Pad == null || !Holding(s.Pad) && !s.Actions.pause.IsPressed)) s.Joining = false;
        if (!ih.acceptingInput || !ih.pauseAllowed || Swallow) return;
        if (gm.gameState != GameState.PLAYING || PlayerData.instance.disablePause) return; // while paused player 1's set listens to everybody
        if (ih.inputActions.pause.WasPressed) { Coop.Pauser = Coop.Slots[0]; return; }
        foreach (var s in Coop.Slots) if (s.Index > 0 && !s.Joining && s.Actions != null && s.Actions.pause.WasPressed) { Coop.Pauser = s; gm.StartCoroutine(gm.PauseGameToggle()); return; }
    }
}
