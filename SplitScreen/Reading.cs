using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HutongGames.PlayMaker.Actions;

namespace SplitScreen;

/// The inventory and the map are one for all. Who has one open isn't interrupted by the others.
public static class Reading {
    private static bool Map(Slot s) => s.Alive && FSMUtility.LocateFSM(s.Hero.gameObject, "Map Control")?.ActiveStateName
        is "Open Map" or "Map Idle" or "Walk Left" or "Walk Right" or "Turn L?" or "Turn R?";
    private static bool Open() => GameManager.instance.inventoryFSM is { } i && i != null && i.FsmVariables.FindFsmBool("Open") is { Value: true };

    /// The game only asks whoever presses the button whether they may pause.
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.PauseGameToggle))]
    private static class PausePatch {
        private static bool Prefix(GameManager __instance, ref IEnumerator __result) {
            // A controller that has gone pauses whatever is open.
            if (!Coop.Joined || __instance.isPaused || Coop.Slots.Exists(s => s.PadLost) || !Open() && !Coop.Slots.Exists(Map)) return true;
            __result = Enumerable.Empty<object>().GetEnumerator();
            return false;
        }
    }

    /// Putting the quick map away leaves it there for whoever else is still looking.
    [HarmonyPatch]
    private static class ClosePatch {
        private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[] { AccessTools.Method(typeof(SendEventByName), "OnEnter"), AccessTools.Method(typeof(SendEventToRegister), "OnEnter") };
        private static bool Prefix(HutongGames.PlayMaker.FsmStateAction __instance) {
            if (!Coop.Joined || __instance.Fsm?.Name != "Map Control" || __instance.State?.Name is not ("Close Map" or "Quick Cancel" or "Cancel All")) return true;
            if (__instance.Fsm.GameObject is not { } go || Coop.Of(go.transform) is not { } me || !Coop.Slots.Exists(s => s != me && Map(s))) return true;
            __instance.Finish();
            return false;
        }
    }
}
