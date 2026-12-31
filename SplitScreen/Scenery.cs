using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HutongGames.PlayMaker;
using UnityEngine;

namespace SplitScreen;

/// Things in a room that keep one answer to what should be answered for every Knight.
public static class Scenery {
    /// A floor that can be dived through lets everything pass while "the" Knight is diving, wherever that is.
    /// It should only hear about dives that are coming down on it, and not that one is over while another is on the way.
    public static bool Hears(Fsm f, string name) {
        if (f.Name != "quake_floor" || f.GameObject == null || !f.GameObject.TryGetComponent<Collider2D>(out var c)) return true;
        int by = Routing.Sender;
        if (name == "QUAKE FALL START") return by < 0 || by >= Coop.Slots.Count || Over(Coop.Slots[by], c.bounds);
        return !Coop.Slots.Exists(s => s.Index != by && s.Alive && s.Hero.cState.spellQuake && Over(s, c.bounds));
    }
    private static bool Over(Slot s, Bounds floor) {
        var p = s.Hero.transform.position;
        return p.x > floor.min.x - 1f && p.x < floor.max.x + 1f && p.y > floor.max.y - 0.5f;
    }

    /// The light a Knight carries takes its colour from the room, but the room only tells the first one.
    public static void Light() {
        var lead = Coop.Slots[0].Hero;
        if (lead == null || lead.heroLight == null) return;
        foreach (var s in Coop.Slots) if (s.Index > 0 && s.Hero != null && s.Hero.heroLight != null) {
            s.Hero.heroLight.color = lead.heroLight.color;
            s.Hero.heroLight.material.SetColor("_Color", lead.heroLight.material.GetColor("_Color"));
        }
    }

    /// The same for the lantern in dark rooms, and for what the floor sounds like.
    [HarmonyPatch(typeof(global::SceneManager), "Update")]
    private static class EnterPatch {
        private static void Prefix(global::SceneManager __instance, out (bool light, bool ground) __state) => __state = (__instance.heroInfoSent, __instance.enviroSent);
        private static void Postfix(global::SceneManager __instance, (bool light, bool ground) __state) {
            if (!Coop.Joined) return;
            foreach (var s in Coop.Slots) {
                if (s.Index == 0 || s.Hero == null) continue;
                if (__instance.heroInfoSent && !__state.light) s.Hero.SetDarkness(__instance.darknessLevel);
                if (__instance.enviroSent && !__state.ground) s.Hero.checkEnvironment();
            }
        }
    }

    /// A room that heals "the" Knight, like after a fight in Godhome or on the way into a dream, means all who are up.
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.MaxHealth))]
    private static class HealPatch {
        private static bool busy;
        private static void Postfix(HeroController __instance) {
            if (!Coop.Joined || busy || Routing.Running == null || Coop.Of(__instance) is not { } by) return;
            busy = true;
            try {
                foreach (var s in Coop.Slots) if (s != by && s.Hero != null && s.State != Presence.Dead && !s.Fallen)
                    Coop.As(s, () => { int was = Routing.Sender; Routing.Sender = s.Index; try { s.Hero.MaxHealth(); } finally { Routing.Sender = was; } });
            } finally { busy = false; }
        }
    }

    /// Godhome keeps count of whether "the" Knight was hit during a fight.
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.TakeDamage))]
    private static class HitPatch {
        private static void Prefix(HeroController __instance, out int __state) => __state = Coop.Joined && Coop.Of(__instance) is { } s ? s.Health + s.HealthBlue : 0;
        private static void Postfix(HeroController __instance, int __state) {
            if (__state > 0 && BossSceneController.IsBossScene && Coop.Of(__instance) is { } s && s.Health + s.HealthBlue < __state) BossSequenceController.KnightDamaged = true;
        }
    }

    /// Godhome's cage holds "the" Knight from its animation, long after the one who opened it walked up.
    private static Slot cageBy;
    [HarmonyPatch(typeof(BossDoorCage), "Unlock")]
    private static class CagePatch {
        private static void Prefix(BossDoorCage __instance, out bool __state) => __state = GameManager.instance.GetPlayerDataBool(__instance.playerData);
        private static void Postfix(BossDoorCage __instance, bool __state) {
            if (!__state && GameManager.instance.GetPlayerDataBool(__instance.playerData)) cageBy = Coop.Current;
        }
    }
    [HarmonyPatch]
    private static class CageShakePatch {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { "StartShakeLock", "StopShakeLock" }.Select(n => (MethodBase) AccessTools.Method(typeof(BossDoorCage), n));
        private static void Prefix(out (int cur, int sender) __state) {
            __state = (Coop.Cur, Routing.Sender);
            if (!Coop.Joined || cageBy == null || !Coop.Slots.Contains(cageBy)) return;
            Coop.Use(cageBy.Index); Routing.Sender = cageBy.Index;
        }
        private static void Finalizer((int cur, int sender) __state) { if (!Coop.Joined) return; Routing.Sender = __state.sender; Coop.Use(__state.cur); }
    }

    /// A platform takes whoever stands on it along as a part of itself. One that does so while the room is
    /// being left, for instance to the Knight moved to where another one stood on it, takes them down with it.
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.SetHeroParent))]
    private static class CarryPatch {
        private static bool Prefix(Transform newParent) => !Coop.Joined || newParent == null || GameManager.instance.gameState != GlobalEnums.GameState.EXITING_LEVEL;
    }

    /// Shade gates open while "the" Knight dashes. They should open for whoever dashes at them.
    [HarmonyPatch(typeof(ShadowGateColliderControl), "FixedUpdate")]
    private static class ShadeGatePatch {
        private class Area { public Bounds At; }
        private static readonly ConditionalWeakTable<ShadowGateColliderControl, Area> areas = new();
        private static bool Prefix(ShadowGateColliderControl __instance) {
            if (!Coop.Joined) return true;
            var c = __instance.disableCollider;
            if (!__instance.unlocked || c == null) return false;
            if (!areas.TryGetValue(__instance, out var a)) {
                if (!c.enabled) { c.enabled = true; return false; } // it has no size while it is off
                areas.Add(__instance, a = new Area { At = c.bounds });
            }
            c.enabled = !Coop.Slots.Exists(s => s.Alive && s.Hero.cState.dashing && a.At.SqrDistance(new Vector3(s.Hero.transform.position.x, s.Hero.transform.position.y, a.At.center.z)) < 64f);
            return false;
        }
    }

    /// Where Knights walk. Leaving the room ends it for all of them.
    [HarmonyPatch(typeof(WalkArea), "Deactivate")]
    private static class WalkPatch {
        private static void Postfix() {
            if (Coop.Joined) foreach (var s in Coop.Slots) if (s.Hero != null) s.Hero.SetWalkZone(false);
        }
    }
}
