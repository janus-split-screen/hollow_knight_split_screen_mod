using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GlobalEnums;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SplitScreen;

/// The last resort against softlocks nobody has thought of: somebody has no control, or can't be seen, nothing at all
/// changes about them, and they keep pressing buttons. Freeing somebody during a scene would break it, so whatever might
/// be a reason for waiting counts as one.
public static class SafetyNet {
    private const float Patience = 25f, Unseen = 10f, Fall = 15f; // seconds
    private const int Tries = 3; // presses, so that nobody who only watches is disturbed

    private class Watch { public float Held, Hidden, Sunk, Next; public int Pressed; public string Look; }
    private static readonly ConditionalWeakTable<Slot, Watch> watches = new();
    private static float entered;
    public static int Freed; // for tests

    public static void NewRoom() => entered = Time.time;

    public static void Tick(Slot s) {
        var w = watches.GetValue(s, _ => new Watch());
        var h = s.Hero; var c = h.cState;
        var actions = s.Index == Coop.Cur ? GameManager.instance.inputHandler.inputActions : s.Actions;
        // A fall into spikes is over in seconds. One that a change of room cut short never ends: they can't be hurt, and nobody
        // else gets to follow them into a room.
        w.Sunk = !c.dead && (c.hazardDeath || c.hazardRespawning) && Coop.Playing ? w.Sunk + Time.deltaTime : 0f;
        if (w.Sunk >= Fall) {
            w.Sunk = 0f;
            c.hazardDeath = c.hazardRespawning = false; h.doingHazardRespawn = false;
            h.gameObject.layer = 9;
            Free(s, Fall);
            h.SetState(ActorStates.idle);
            return;
        }
        if (Excused(s)) { w.Held = w.Hidden = 0f; w.Pressed = 0; return; }
        bool stuck = h.controlReqlinquished || !h.acceptingInput, unseen = !h.renderer.enabled || h.renderer.forceRenderingOff;
        // Somebody who can walk about and isn't seen has no reason to be.
        w.Hidden = unseen && !stuck ? w.Hidden + Time.deltaTime : 0f;
        if (!stuck) { w.Held = 0f; w.Pressed = 0; }
        else {
            w.Held += Time.deltaTime;
            if (actions != null && (actions.jump.WasPressed || actions.attack.WasPressed || actions.dash.WasPressed || actions.up.WasPressed || actions.down.WasPressed || actions.left.WasPressed || actions.right.WasPressed)) w.Pressed++;
            if (Time.time >= w.Next) {
                w.Next = Time.time + 0.5f;
                var look = Look(s);
                if (look != w.Look) { w.Look = look; w.Held = 0f; w.Pressed = 0; }
            }
        }
        float after = w.Hidden >= Unseen ? w.Hidden : w.Held >= Patience && w.Pressed >= Tries ? w.Held : 0f;
        if (after <= 0f) return;
        w.Held = w.Hidden = 0f; w.Pressed = 0;
        if (!Menu()) Free(s, after);
    }

    private static bool Excused(Slot s) {
        var h = s.Hero; var c = h.cState;
        if (!Coop.Playing || Time.timeScale == 0f || s.Fallen || Time.time - entered < 20f) return true;
        return c.dead || c.hazardDeath || c.hazardRespawning || c.transitioning || c.swimming || (s.Talker as HutongGames.PlayMaker.Fsm)?.Name.StartsWith("Bench Control") == true;
    }

    /// Menus and conversations take as long as they like. Looked for only when somebody would be freed, as it takes a while.
    private static bool Menu() {
        var inventory = GameManager.instance.inventoryFSM;
        if (inventory != null && inventory.FsmVariables.FindFsmBool("Open") is { Value: true }) return true;
        if (Object.FindObjectsByType<ShopMenuStock>(FindObjectsSortMode.None).Length > 0) return true;
        foreach (var box in Object.FindObjectsByType<DialogueBox>(FindObjectsSortMode.None))
            if (!box.hidden && box.textMesh != null && box.textMesh.color.a > 0f && !string.IsNullOrEmpty(box.textMesh.text)) return true;
        // The lists to pick from, as for stag stations, trams and questions, are only there while one is open.
        foreach (var f in PlayMakerFSM.FsmList)
            if (f != null && (f.FsmName.StartsWith("ui_list") || f.FsmName.StartsWith("UI List")) && f.isActiveAndEnabled) return true;
        return false;
    }

    /// Everything that changes while something is still going on.
    private static string Look(Slot s) {
        var h = s.Hero; var p = h.transform.position;
        var look = $"{Mathf.RoundToInt(p.x * 2f)},{Mathf.RoundToInt(p.y * 2f)} {h.animCtrl.animator.CurrentClip?.name} {FSMUtility.LocateFSM(h.gameObject, "Roar Lock")?.ActiveStateName}";
        foreach (var f in Routing.Holders(s)) look += " " + f.Name + ":" + f.ActiveStateName;
        return look;
    }

    private static void Free(Slot s, float after) {
        Freed++;
        var h = s.Hero; var held = "";
        foreach (var f in Routing.Holders(s)) held += $" {f.GameObject?.name}/{f.Name} in \"{f.ActiveStateName}\"";
        var roar = FSMUtility.LocateFSM(h.gameObject, "Roar Lock");
        Plugin.Log.LogWarning($"Safety net: player {s.Id + 1} got control back in {GameManager.instance.sceneName} after {after:0} s (held by{(held == "" ? " nothing" : held)}; {roar?.ActiveStateName}, {h.animCtrl.animator.CurrentClip?.name}, control {!h.controlReqlinquished}/{h.acceptingInput}, seen {h.renderer.enabled})");
        Routing.Release(s);
        Coop.As(s, () => {
            int was = Routing.Sender; Routing.Sender = s.Index;
            try {
                EventRegister.SendEvent("FSM CANCEL");
                if (roar != null && roar.ActiveStateName is { } n && n != "Detect" && n != "Init") Routing.Run(roar, s, () => roar.SendEvent("ROAR EXIT"));
                h.renderer.enabled = true; h.renderer.forceRenderingOff = false;
                h.rb2d.simulated = true; h.rb2d.isKinematic = false;
                h.SetHeroParent(null);
                h.AffectedByGravity(true);
                h.RegainControl(); h.StartAnimationControl(); h.AcceptInput();
                PlayerData.instance.disablePause = false; PlayerData.instance.isInvincible = false;
            } finally { Routing.Sender = was; }
        });
    }
}
