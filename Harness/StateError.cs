using System;
using System.Linq;
using HarmonyLib;
using HutongGames.PlayMaker;

namespace SplitScreenHarness;

/// Says which state machine an exception came from, and what it was looking at.
[HarmonyPatch(typeof(FsmState), nameof(FsmState.OnEnter))]
public static class StateError {
    public static void Install() => Harmony.CreateAndPatchAll(typeof(StateError), "splitscreen.harness");
    private static void Finalizer(FsmState __instance, Exception __exception) {
        if (__exception == null) return;
        var f = __instance.Fsm;
        Harness.Errors.Add("IN " + f?.GameObject?.name + "/" + f?.Name + " state " + __instance.Name + " active " + f?.GameObject?.activeInHierarchy + " vars " + (f == null ? "" : string.Join(", ", f.Variables.GameObjectVariables.Select(v => v.Name + "=" + (v.Value == null ? "null" : v.Value.name)))));
    }
}
