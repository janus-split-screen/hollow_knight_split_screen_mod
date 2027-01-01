using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace SplitScreen;

/// The game lets the controller vibrate that was touched last. What one Knight does or suffers should be felt by
/// their player only, and what happens in the world by everybody.
public static class Rumble {
    private static readonly ConditionalWeakTable<VibrationEmission, Slot> owners = new(); // whose it is; nobody's isn't in it
    private static readonly Dictionary<InputDevice, bool> pads = new(); // the ones we have used, and whether they are still
    private static readonly List<InputDevice> gone = new();
    private static Slot Maker() {
        if (GameManager.instance is { gameState: GlobalEnums.GameState.PAUSED }) return Coop.Pauser;
        return Doer;
    }

    private static Slot striker; // who is hitting something

    /// Whose Knight, blow or spell the code that is running belongs to, or null.
    private static Slot Doer {
        get {
            if (Routing.Sender >= 0) return Routing.Sender < Coop.Slots.Count ? Coop.Slots[Routing.Sender] : null;
            return striker ?? Routing.Toucher ?? (Routing.Running?.GameObject is { } g && g != null ? Routing.OwnerOf(g.transform) : null);
        }
    }

    /// Enemies and other things that can be struck.
    [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.Hit))]
    private static class StrikePatch {
        private static void Prefix(HitInstance hitInstance, out Slot __state) {
            __state = striker;
            if (Coop.Joined && hitInstance.Source != null) striker = Coop.Of(hitInstance.Source.transform) ?? Routing.OwnerOf(hitInstance.Source.transform) ?? striker;
        }
        private static void Finalizer(Slot __state) => striker = __state;
    }

    private static bool Felt(VibrationEmission e, Slot s) => !owners.TryGetValue(e, out var o) || o == s;

    [HarmonyPatch]
    private static class PlayPatch {
        private static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(GamepadVibrationMixer)).Where(m => m.Name == nameof(GamepadVibrationMixer.PlayEmission));
        private static void Postfix(VibrationEmission __result) {
            if (__result == null) return;
            owners.Remove(__result);
            if (Coop.Joined && Maker() is { } s && Coop.Slots.Contains(s)) owners.Add(__result, s);
        }
    }

    /// A Knight who is hit ends what they were doing, and not what the others are.
    [HarmonyPatch(typeof(GamepadVibrationMixer), nameof(GamepadVibrationMixer.StopAllEmissionsWithTag))]
    private static class StopPatch {
        private static bool Prefix(GamepadVibrationMixer __instance, string tag) {
            if (!Coop.Joined || Doer is not { } s) return true;
            foreach (var e in __instance.playingEmissions) if (e.Tag == tag && Felt(e, s)) e.Stop();
            return false;
        }
    }

    /// Instead of the game's one mixture for one controller, a mixture for each.
    [HarmonyPatch(typeof(PlatformVibrationHelper), nameof(PlatformVibrationHelper.UpdateVibration))]
    private static class UpdatePatch {
        private static bool Prefix(PlatformVibrationHelper __instance) {
            if (!Coop.Joined) {
                foreach (var d in pads.Keys) d.StopVibration();
                pads.Clear();
                return true;
            }
            if (__instance.lastVibratingInputDevice != null) { __instance.lastVibratingInputDevice.StopVibration(); __instance.lastVibratingInputDevice = null; }
            var mixer = __instance.vibrationMixer;
            mixer.playingEmissions.RemoveAll(e => !e.IsPlaying || owners.TryGetValue(e, out var o) && !Coop.Slots.Contains(o));
            gone.Clear(); gone.AddRange(pads.Keys);
            foreach (var s in Coop.Slots) {
                var pad = Controls.PadOf(s);
                if (pad == null) continue;
                gone.Remove(pad);
                float small = 0f, large = 0f;
                if (!mixer.IsPaused) foreach (var e in mixer.playingEmissions) {
                    if (!Runs(e) || !Felt(e, s)) continue;
                    var v = e.GetCurrentValues();
                    small = mixer.AdjustForPlatform(Mathf.Max(small, v.Small)); large = mixer.AdjustForPlatform(Mathf.Max(large, v.Large));
                }
                bool on = small >= Mathf.Epsilon || large >= Mathf.Epsilon;
                if (on || !pads.TryGetValue(pad, out bool still) || still) pad.Vibrate(small, large);
                pads[pad] = on;
            }
            foreach (var d in gone) { d.StopVibration(); pads.Remove(d); } // put down or unplugged, or its player has taken the keyboard
            if (!mixer.IsPaused) foreach (var e in mixer.playingEmissions) if (Runs(e)) e.Advance(Time.unscaledDeltaTime);
            return false;
        }
        private static bool Runs(VibrationEmission e) => e.IsRealtime || Time.timeScale > Mathf.Epsilon;
    }
}
