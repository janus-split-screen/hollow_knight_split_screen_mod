using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using HarmonyLib;
using HutongGames.PlayMaker;
using UnityEngine;

namespace SplitScreen;

/// A way out of the room that somebody is waiting at.
public class Exit { public string Key; public Bounds Area; public GatePosition Side; public bool Fight; public Vector2 Stand; public bool Floats, Swims, There; }

/// What happens when players die, reach exits, or run into something scripted.
public static class Rules {
    private static GameManager gm => GameManager.UnsafeInstance;
    private static readonly Dictionary<Slot, List<Vector2>> trails = new();
    private static readonly HashSet<Slot> quiet = new(); // respawning alone, without the screen going black
    private static float sample, gates = -99f;
    private static string room;
    private static float bath;

    public static bool Quiet(Slot s) => quiet.Contains(s);
    private static bool Living(Slot s) => s.State is Presence.Active or Presence.Waiting;

    // ---- presence ------------------------------------------------------------------------

    /// Ends whatever a Knight was in the middle of, like swimming, focusing or a crystal dash.
    private static void Cancel(HeroController h, int index) {
        int was = Routing.Sender; Routing.Sender = index;
        try {
            foreach (var f in h.GetComponents<PlayMakerFSM>())
                if (f.FsmName is "Surface Water" or "Spell Control" or "Superdash" or "Nail Arts" or "Map Control" or "Roar Lock") { if (f.ActiveStateName is not ("Inactive" or "Detect")) f.SendEvent("LEAVING SCENE"); }
                else if (f.FsmName == "Dream Nail" && f.ActiveStateName != "Inactive") f.SendEvent("FSM CANCEL");
        } finally { Routing.Sender = was; }
    }

    private static void Freeze(Slot s) {
        Coop.As(s, () => {
            var h = s.Hero;
            Cancel(h, s.Index);
            h.SetHeroParent(null);
            Object.DontDestroyOnLoad(h.gameObject);
            h.ResetMotion(); h.ResetAttacks(); h.ResetLook();
            h.IgnoreInput();
            h.rb2d.linearVelocity = Vector2.zero;
            h.rb2d.simulated = false;
            PlayerData.instance.isInvincible = true;
            s.Talker = null; s.Locks.Clear();
        });
    }

    /// Takes a Knight off the stage. They follow player 1 until they can step out again.
    public static void Hide(Slot s) {
        if (s.Hero == null) return;
        Freeze(s);
        s.Hero.renderer.enabled = false;
        s.State = Presence.Following;
        s.Exit = null; s.Timer = 0f;
    }

    /// Puts a Knight into the room and hands them over to their player.
    public static void Appear(Slot s, Vector2 at) {
        var h = s.Hero;
        if (h == null) return;
        bool dead = s.State == Presence.Dead || s.Health <= 0;
        s.State = Presence.Active; s.Exit = null; s.Timer = 0f; s.Talker = null;
        Coop.As(s, () => {
            Cancel(h, s.Index);
            h.StopAllCoroutines();
            h.hazardInvulnRoutine = null; h.takeDamageCoroutine = null;
            h.heroDeathPrefab.SetActive(false);
            h.SetHeroParent(null);
            h.rb2d.simulated = true; h.rb2d.isKinematic = false;
            h.transform.position = new Vector3(at.x, at.y, 0.004f);
            h.transform.rotation = Quaternion.identity;
            h.gameObject.layer = 9;
            h.renderer.enabled = true; h.renderer.forceRenderingOff = false;
            h.ResetMotion();
            h.cState.dead = h.cState.hazardDeath = h.cState.hazardRespawning = h.cState.recoiling = h.cState.recoilFrozen = h.cState.invulnerable = h.cState.superDashing = h.cState.spellQuake = false;
            h.exitedSuperDashing = h.exitedQuake = false;
            h.invPulse.stopInvulnerablePulse();
            h.sceneEntryGate = null;
            h.controlReqlinquished = true;
            h.RegainControl();
            h.StartAnimationControl();
            if (dead) { Revive(s.Back); s.Back = 1f; if (s.Fallen) healed.Remove(s); }
            h.FinishedEnteringScene(true, false);
            PlayerData.instance.disablePause = false; PlayerData.instance.atBench = false;
        });
        s.Safe = at; s.HasSafe = true; s.Stood = true;
        Trail(s).Clear();
    }

    private static void Revive(float part) {
        var d = PlayerData.instance;
        d.health = Mathf.Max(1, Mathf.CeilToInt(d.CurrentMaxHealth * part));
        d.blockerHits = 4;
        healed.Add(Coop.Current);
    }
    private static readonly HashSet<Slot> healed = new(); // the health displays have to hear who is back

    private static List<Vector2> Trail(Slot s) { if (!trails.TryGetValue(s, out var t)) trails[s] = t = new(); return t; }

    /// Everybody who is further away than this comes to somebody. Those who are down stay down.
    private static void Bring(Slot by, float apart) {
        Vector2 p = by.Hero.transform.position;
        int n = 1;
        foreach (var o in Coop.Slots) {
            if (o == by || o.Hero == null || Vector2.Distance(o.Hero.transform.position, p) <= apart) continue;
            var to = Beside(p, by.Hero.cState.facingRight, n++);
            if (o.State == Presence.Dead) { o.Hero.transform.position = new Vector3(to.x, to.y, 0.004f); o.Safe = to; o.HasSafe = true; }
            else Appear(o, to);
            Views.StartAt(o, by);
        }
    }

    // Whoever takes Vengeful Spirit wakes up on the far side of a gate that only their side can get opened. Nobody stays behind.
    private static Slot woken;
    [HarmonyPatch(typeof(Fsm), "SwitchState")]
    private static class SpellPatch {
        private static void Postfix(Fsm __instance, FsmState toState) {
            if (Coop.Joined && toState != null && toState.Name == "Set Respawns" && __instance.Name == "Check Fall") woken = Coop.Current;
        }
    }

    /// Earlier versions left the others behind that gate, and for good if they then rested there. With the spell,
    /// nobody is meant to be on that side of it while it is shut, so it opens.
    private static bool mend;
    private static void Mend(Slot lead) {
        if (!mend || !Settled(lead)) return;
        mend = false;
        if (gm.sceneName != "Crossroads_ShamanTemple" || PlayerData.instance.fireballLevel == 0) return;
        var gate = GameObject.Find("Bone Gate");
        if (gate == null || gate.GetComponent<Collider2D>() is not { enabled: true } || lead.Hero.transform.position.x > gate.transform.position.x) return;
        FSMUtility.LocateFSM(gate, "Bone Gate")?.SendEvent("OPEN");
        Plugin.Log.LogInfo("Opened the gate in the Ancestral Mound: nobody could have got past it");
    }

    // ---- teleporting, from the pause menu ------------------------------------------------

    private static (Slot Who, Slot To)? jump; // until the game goes on

    /// For somebody who is stuck or left behind. It doesn't bring anybody back to life.
    public static bool CanTeleport(Slot who, Slot to) => who != to && who.Hero != null && Living(who) && (to.Alive || Body(who, to));
    /// Nobody else is up: then to somebody who is down, who may lie where there is no way to.
    private static bool Body(Slot who, Slot to) => to.State == Presence.Dead && to.Hero != null && !Coop.Slots.Exists(o => o != who && o.Alive);

    public static void Teleport(Slot who, Slot to) => jump = (who, to);

    private static void Jump() {
        if (jump is not { } j || !Coop.Playing) return;
        jump = null;
        if (!Coop.Slots.Contains(j.Who) || !Coop.Slots.Contains(j.To) || !CanTeleport(j.Who, j.To)) return;
        var h = j.To.Hero;
        // In the air they may be above spikes: then to where they stood last.
        Vector2 at = j.To.Alive && !h.cState.onGround && j.To.HasSafe ? j.To.Safe : (Vector2) h.transform.position;
        Appear(j.Who, at);
        Views.StartAt(j.Who, j.To);
        Plugin.Log.LogInfo($"Player {j.Who.Id + 1} teleported to player {j.To.Id + 1}");
    }

    // ---- exits ---------------------------------------------------------------------------

    /// Somebody isn't at this exit (yet). Everybody has to want the same one.
    private static bool Apart(Slot s, string key) => Coop.Joined && Plugin.Exits.Value == ExitRule.WaitForEverybody
        && Coop.Slots.Exists(o => o != s && Living(o) && (o.State != Presence.Waiting || o.Exit.Key != key));

    private static void Park(Slot s, Exit e) {
        e.Swims = s.Hero.cState.swimming;
        Freeze(s);
        s.State = Presence.Waiting; s.Exit = e; s.Timer = 0f;
        var h = s.Hero; var p = h.transform.position; var b = e.Area;
        // Step back into the room so the waiting player can be seen.
        switch (e.Side) {
            case GatePosition.left: p.x = b.max.x + 1f; break;
            case GatePosition.right: p.x = b.min.x - 1f; break;
            case GatePosition.top: p.y = b.min.y - 2f; break;
            case GatePosition.bottom: p.y = b.max.y + 2f; break;
        }
        Stand(s, e, p);
        h.transform.position = p;
        h.renderer.enabled = true;
        Coop.As(s, () => h.animCtrl.StopControl());
        Pose(s, "Fall");
        Settle(s);
    }

    /// Where to wait: on the ground below, or else on the ledge they have come from, or else in the air.
    private static void Stand(Slot s, Exit e, Vector2 p) {
        const float reach = 9f;
        var box = (BoxCollider2D) s.Hero.col2d; // frozen it has no bounds
        float feet = (box.size.y / 2f - box.offset.y) * Mathf.Abs(box.transform.lossyScale.y) + 0.02f;
        int place = Coop.Slots.FindAll(o => o != s && o.State == Presence.Waiting && o.Exit.Key == e.Key).Count;
        bool right = s.Hero.transform.localScale.x < 0f;
        if (e.Swims) { e.Floats = true; e.Stand = p + Vector2.right * ((right ? -1.6f : 1.6f) * place); return; }
        var hit = Physics2D.Raycast(p, Vector2.down, reach, 1 << 8);
        var floor = new Vector2(p.x, hit.point.y + feet);
        if (hit.collider != null && hit.distance > 0.05f && (e.Side != GatePosition.bottom || hit.point.y > e.Area.max.y - 0.5f) && Dry(floor)) e.Stand = floor;
        else if (!e.Fight && s.HasSafe && Vector2.Distance(s.Safe, p) < reach) e.Stand = s.Safe;
        else { e.Floats = true; e.Stand = p + Vector2.right * ((right ? -1.6f : 1.6f) * place); return; }
        if (place > 0) e.Stand = Beside(e.Stand, right, place);
    }
    private static bool Dry(Vector2 p) {
        foreach (var c in Physics2D.OverlapCircleAll(p, 0.6f))
            if (c.name.StartsWith("Surface Water Region") || c.GetComponent<DamageHero>() is { hazardType: > 1 } || FSMUtility.LocateFSM(c.gameObject, "damages_hero")?.FsmVariables.FindFsmInt("hazardType") is { Value: > 1 }) return false;
        return true;
    }

    private static void Pose(Slot s, string clip) => Coop.As(s, () => s.Hero.animCtrl.animator.Play(clip));

    /// They drop to where they wait, and stand or drift there.
    private static void Settle(Slot s) {
        var e = s.Exit; var t = s.Hero.transform; var p = (Vector2) t.position;
        if (!e.There) {
            p = Vector2.MoveTowards(p, e.Stand, 22f * Time.deltaTime);
            if (Vector2.Distance(p, e.Stand) < 0.01f) { e.There = true; s.Timer = Mathf.Max(s.Timer, 0.01f); Pose(s, e.Floats ? "Surface Idle" : "Idle"); }
        } else if (e.Floats) p = e.Stand + Vector2.up * (0.18f * Mathf.Sin(s.Timer * 2.2f));
        t.position = new Vector3(p.x, p.y, t.position.z);
    }

    private static void GoBack(Slot s) {
        var t = Trail(s); var at = s.HasSafe ? s.Safe : (Vector2) s.Hero.transform.position;
        // A swimmer stands nowhere on the way, so what is remembered may be from the other end of the room: they stay at this exit.
        if (s.Exit.Swims) at = s.Exit.Stand;
        else for (int i = t.Count - 1; i >= 0; i--) if (Away(t[i], s.Exit)) { at = t[i]; break; }
        Appear(s, at);
    }
    private static bool Away(Vector2 p, Exit e) => Mathf.Sqrt(e.Area.SqrDistance(new Vector3(p.x, p.y, e.Area.center.z))) > 3f;

    /// After somebody has left the game the rest may be complete at an exit: let the first go through again.
    public static void CheckExits() {
        var w = Coop.Slots.Find(s => s.State == Presence.Waiting && !s.Exit.Fight);
        if (w != null && !Apart(w, w.Exit.Key)) GoBack(w);
    }

    [HarmonyPatch(typeof(TransitionPoint), "TryDoTransition")]
    private static class GatePatch {
        private static bool Prefix(TransitionPoint __instance, Collider2D heroCollider) {
            if (!Coop.Joined || __instance.isADoor || heroCollider.gameObject.layer != 9) return true;
            var s = Coop.Of(heroCollider.transform);
            if (s == null) return true;
            if (s.State != Presence.Active) return false;
            if (gm.gameState != GameState.PLAYING || string.IsNullOrEmpty(__instance.targetScene)) return true;
            var side = __instance.GetGatePosition();
            bool right = s.Hero.transform.localScale.x < 0f;
            if (s.Hero.cState.recoiling || side == GatePosition.right && !right || side == GatePosition.left && right) return true; // only bumped into it
            string key = __instance.targetScene + "/" + __instance.entryPoint;
            if (!Apart(s, key)) return true;
            Park(s, new Exit { Key = key, Area = __instance.collider.bounds, Side = side });
            return false;
        }
    }

    /// The one everybody watches, until the room ends: whoever struck the last blow against the Radiance.
    public static Slot Star { get; private set; }
    [HarmonyPatch(typeof(Fsm), "SwitchState")]
    private static class FinalePatch {
        private static void Postfix(Fsm __instance, FsmState toState) {
            if (!Coop.Joined || toState == null || toState.Name != "Final Impact" || __instance.Name != "Control" || !__instance.GameObjectName.Contains("Radiance")) return;
            Star = Coop.Current;
            foreach (var s in Coop.Slots) if (s != Star && s.Hero != null) Coop.As(s, () => PlayerData.instance.isInvincible = true);
            Plugin.Log.LogInfo("Player " + (Star.Id + 1) + " struck the last blow");
        }
    }

    /// Doors are entered by pressing up. Stop before the screen goes dark.
    [HarmonyPatch(typeof(Fsm), "SwitchState")]
    private static class DoorPatch {
        private static void Prefix(Fsm __instance, ref FsmState toState) {
            if (!Coop.Joined || toState == null || __instance.Name != "Door Control" || toState.Name is not ("Audio Snapshots" or "Pan Up")) return;
            var s = Coop.Current;
            string key = __instance.Variables.GetFsmString("New Scene").Value + "/" + __instance.Variables.GetFsmString("Entry Gate").Value;
            if (!Apart(s, key)) return;
            toState = __instance.GetState("Cancel Frame") ?? toState;
            Park(s, new Exit { Key = key, Area = new Bounds(s.Hero.transform.position, Vector3.zero), Side = GatePosition.door });
        }
    }

    /// Everybody is down, and the game has begun to take them back to the bench. That takes a few seconds, and it gets the room there
    /// ready at once. If a scene took them somewhere else in the meantime, neither room would ever begin.
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.PlayerDead))]
    private static class OverPatch { private static void Prefix() => over = Time.time; }
    private static float over = -99f;

    /// The room changes while somebody is on their way back from spikes: they come along, instead of being put back somewhere in the new room.
    private static bool Recall(Slot s) {
        var h = s.Hero;
        if (h == null || !(h.cState.hazardDeath || h.cState.hazardRespawning || h.doingHazardRespawn)) return false;
        CallOff(s);
        quiet.Remove(s);
        h.cState.hazardDeath = false;
        return true;
    }
    private static void CallOff(Slot s) {
        if (coming.TryGetValue(s, out var way) && way != null) s.Hero.StopCoroutine(way);
        coming.Remove(s);
        s.Hero.doingHazardRespawn = s.Hero.cState.hazardRespawning = false;
    }
    private static void ComeBack(Slot s) { quiet.Add(s); coming[s] = s.Hero.StartCoroutine(s.Hero.HazardRespawn()); }
    private static readonly Dictionary<Slot, Coroutine> coming = new();
    private static int changes; // of the room

    /// Everybody changes rooms together. The game moves player 1; the others follow.
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.BeginSceneTransition))]
    private static class TransitionPatch {
        private static bool Prefix(GameManager __instance, GameManager.SceneLoadInfo info, out int __state) {
            __state = Coop.Cur;
            if (__instance.RespawningHero) over = -99f;
            else if (Coop.Joined && Time.time - over < 15f && Coop.Slots.Exists(s => s.Alive && s.Hero.cState.dead)) { Plugin.Log.LogInfo($"Everybody is down: not going to {info.SceneName}"); return false; }
            if (__instance.RespawningHero) Coop.Left.Clear();
            if (!Coop.Joined) return true;
            var by = Coop.Current; var lead = Coop.Slots[0];
            bool wiped = __instance.RespawningHero;
            // The others take the fallen along.
            foreach (var s in Coop.Slots) {
                bool body = !wiped && s != by && Helpable && (s.State == Presence.Dead || s.Fallen);
                s.Rest = body && s.State == Presence.Dead ? s.Timer : body ? s.Rest : 0f;
                s.Fallen = s.Brought = body; s.Back = body ? 0f : s.Back; s.Rest2 = 0f;
            }
            bool sunk = false;
            changes++;
            foreach (var s in Coop.Slots) if (Recall(s) && s == lead) sunk = !wiped;
            if (by != lead || lead.State != Presence.Active || sunk) {
                if (wiped) { lead.State = Presence.Active; lead.Hero.rb2d.simulated = true; }
                else {
                    var right = by.Hero.cState.facingRight;
                    Appear(lead, by.Hero.transform.position);
                    lead.Hero.renderer.forceRenderingOff = lead.Fallen; // the game needs them to walk in, but nobody has to see that
                    if (by != lead) Routing.HandOver(by, lead);
                    if (by != lead && by.Hero.enterWithoutInput) { lead.Hero.enterWithoutInput = true; by.Hero.enterWithoutInput = false; }
                    Coop.As(lead, () => { if (right) lead.Hero.FaceRight(); else lead.Hero.FaceLeft(); });
                }
            }
            foreach (var s in Coop.Slots) {
                if (s == lead) continue;
                if (wiped) Coop.As(s, () => { PlayerData.instance.health = 0; PlayerData.instance.MPCharge = 0; s.Back = 1f; });
                Hide(s);
                Routing.Dismiss(s);
            }
            quiet.Clear();
            Coop.Use(0);
            return true;
        }
        private static void Finalizer(int __state) { if (Coop.Joined) Coop.Use(__state); }
    }

    // ---- death ---------------------------------------------------------------------------

    public static bool DiesAlone(Slot s) => Plugin.Death.Value != DeathRule.Restart && Coop.Slots.Exists(o => o != s && (Living(o) || Coming(o)) && o.Hero != null && !o.Hero.cState.dead);
    /// Well, and only not in the room yet.
    private static bool Coming(Slot s) => s.State == Presence.Following && !s.Fallen && s.Health > 0;
    /// The last one is dying already, and everybody starts again. Twice at once would leave the game loading for good.
    public static bool Ending(Slot s) => Coop.Slots.Exists(o => o != s && o.State == Presence.Active && o.Hero != null && o.Hero.cState.dead);

    public static IEnumerator DieAlone(Slot s) {
        var h = s.Hero;
        if (h.cState.dead || s.State == Presence.Dead) yield break;
        h.CancelRecoilHorizontal();
        if (h.vibrationCtrl) h.vibrationCtrl.PlayHeroDeath();
        var puff = h.spikeDeathPrefab.Spawn();
        puff.transform.position = h.transform.position;
        LieDown(s);
        Plugin.Log.LogInfo("Player " + (s.Id + 1) + " died");
    }

    private static bool Helpable => Plugin.Death.Value is DeathRule.Revive or DeathRule.Respawn;

    /// The scene says where to come back to from now on, because the old place is going under, like in the fight against the Radiance.
    private static bool moved;
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.SetHazardRespawn))]
    private static class RefugePatch {
        private static void Postfix(Vector3 position, bool facingRight) {
            if (!Coop.Joined || !Coop.Playing || Routing.Sender >= 0) return;
            moved = true;
            Vector2 floor = Coop.Current.Hero.FindGroundPoint(position, true);
            foreach (var s in Coop.Slots) {
                if (s.Hero == null) continue;
                Coop.As(s, () => PlayerData.instance.SetHazardRespawn(position, facingRight));
                Trail(s).Clear(); s.Safe = floor; s.HasSafe = true;
                if (s.State == Presence.Dead) s.Hero.transform.position = new Vector3(floor.x, floor.y, s.Hero.transform.position.z);
            }
        }
    }
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.TakeDamage))]
    private static class HazardPatch {
        private static void Prefix(HeroController __instance, int hazardType) { var s = Coop.Of(__instance.transform); if (s != null) s.Sunk = hazardType > 1; }
    }

    private static void LieDown(Slot s) {
        var h = s.Hero; Vector2 at = h.transform.position;
        if (moved && s.Sunk && s.State == Presence.Active) { s.Safe = h.FindGroundPoint(s.Hazard, true); s.HasSafe = true; at = s.Safe; }
        // Where the others can get to: not in the spikes, and not in the air.
        if (s.HasSafe && (!h.cState.onGround || h.cState.hazardDeath || Vector2.Distance(at, s.Safe) > 3f)) at = s.Safe;
        if (!Floor(at) || s.Sunk && !s.Stood) {
            if (s.HasSafe && Floor(s.Safe)) at = s.Safe;
            else if (Firm(s) is { } mate) { at = mate.Safe; s.Safe = at; }
        }
        Freeze(s);
        h.transform.position = new Vector3(at.x, at.y, h.transform.position.z);
        s.State = Presence.Dead;
        s.Timer = Plugin.RespawnDelay.Value;
        s.Help = 0f; s.Helper = null;
        s.Back = Plugin.Death.Value == DeathRule.Revive ? 0f : 0.5f;
        h.renderer.enabled = Helpable; h.renderer.forceRenderingOff = false;
        if (Helpable) Coop.As(s, () => { PlayerData.instance.health = 0; h.animCtrl.StopControl(); h.animCtrl.animator.Play("Prostrate"); });
    }

    public const int HelpCosts = 2; // masks somebody needs to have
    public static bool Beside(Slot down, Slot o) => o != down && o.Alive && Vector2.Distance(o.Hero.transform.position, down.Hero.transform.position) < 2.2f;

    /// Hold Up next to somebody who is down: the two share what the helper has left.
    private static bool Up(Slot s) => (s.Index == Coop.Cur ? gm.inputHandler.inputActions : s.Actions)?.up.IsPressed == true;
    private static void Help(Slot s) {
        Slot by = null;
        if (Helpable && Coop.Playing)
            foreach (var o in Coop.Slots) {
                if (!Beside(s, o) || o.Health < HelpCosts || o.Hero.controlReqlinquished || !o.Hero.cState.onGround || !o.Hero.acceptingInput) continue;
                if (Up(o)) { by = o; break; }
            }
        s.Helper = by;
        if (by != null) by.Helping = true;
        s.Help = Mathf.Max(0f, s.Help + Time.deltaTime * (by != null ? 1f / 1.2f : -2f));
        if (s.Help < 1f) return;
        int all = by.Health, share = all / 2;
        Coop.As(by, () => {
            int was = Routing.Sender; Routing.Sender = by.Index;
            try { PlayerData.instance.prevHealth = all; PlayerData.instance.health = all - share; by.Hero.proxyFSM.SendEvent("HeroCtrl-HeroDamaged"); } finally { Routing.Sender = was; }
        });
        s.Help = 0f; s.Helper = null;
        Vector2 at = s.Hero.transform.position;
        Appear(s, at);
        Coop.As(s, () => {
            PlayerData.instance.health = share; healed.Add(s);
            s.Hero.invulnerableFreezeDuration = 0f; s.Hero.invulnerableDuration = 1.5f;
            s.Hero.hazardInvulnRoutine = s.Hero.StartCoroutine(s.Hero.Invulnerable());
        });
        Plugin.Log.LogInfo($"Player {by.Id + 1} revived player {s.Id + 1}: {all} masks became {all - share} and {share}");
    }

    /// Spikes and acid: back to safe ground, while the others play on.
    public static IEnumerator HazardAlone(Slot s) {
        int here = changes;
        if (!s.Hero.cState.hazardDeath) yield break; // the room has changed since
        yield return new WaitForSeconds(0.7f);
        if (here != changes || s.State != Presence.Active) yield break;
        // The old place may be gone, or it leads straight back in: they have never stood since they last came back from
        // there. Then back to where they last stood. Only with no ground of their own left, to somebody who stands well.
        if (!s.Stood || !Floor(s.Hazard)) {
            if (s.HasSafe && Floor(s.Safe)) {
                PlayerData.instance.hazardRespawnLocation = s.Safe;
                Plugin.Log.LogInfo($"Player {s.Id + 1} comes back where they last stood");
            } else if (Firm(s) is { } mate) {
                PlayerData.instance.hazardRespawnLocation = mate.Safe; s.Safe = mate.Safe; s.HasSafe = true;
                Plugin.Log.LogInfo($"Player {s.Id + 1} comes back next to player {mate.Id + 1}, having no ground of their own");
            }
        }
        s.Stood = false;
        CallOff(s); // into the spikes again while still coming back from them: the first way back must not go on beside this one
        ComeBack(s);
    }
    private static bool Floor(Vector2 p) => Physics2D.Raycast(p, Vector2.down, 8f, 1 << 8);
    private static Slot Firm(Slot s) => Coop.Slots.Find(o => o != s && o.Alive && o.HasSafe && !o.Hero.cState.hazardDeath && !o.Hero.cState.hazardRespawning && Floor(o.Safe));

    /// Where a body from the last room is put down: on the floor next to somebody who stands there.
    private static void PutDown(Slot s, Slot by) {
        float rest = s.Rest;
        if (s.State != Presence.Active) Appear(s, by.Safe);
        healed.Remove(s);
        s.Hero.transform.position = new Vector3(by.Safe.x, by.Safe.y, 0.004f); s.Safe = by.Safe; s.HasSafe = true;
        LieDown(s);
        s.Fallen = false; s.Rest = s.Rest2 = 0f;
        if (rest > 0f) s.Timer = rest;
    }

    /// Rooms where there is something to see or to fight from the start.
    private static bool Special => BossSceneController.Instance != null || gm.sceneName.StartsWith("Dream_");

    /// Something starts that nobody should miss: those who were brought here get up, with one mask.
    public static void Wake() {
        foreach (var s in Coop.Slots) {
            if (!s.Brought || s.Hero == null) continue;
            s.Brought = s.Fallen = false; s.Rest = s.Rest2 = 0f; s.Hero.renderer.forceRenderingOff = false;
            if (s.State == Presence.Dead) Return(s, 0f); else if (s.State == Presence.Active) healed.Add(s);
        }
    }

    private static void Return(Slot s, float health) {
        var near = Coop.Slots.Find(o => o != s && o.Alive) ?? Coop.Slots.Find(o => o != s && Living(o));
        if (near == null) return;
        var at = Beside(near.HasSafe ? near.Safe : (Vector2) near.Hero.transform.position, near.Hero.cState.facingRight, 1);
        Appear(s, at);
        Coop.As(s, () => {
            Revive(health); s.Back = 1f;
            PlayerData.instance.hazardRespawnLocation = at;
            s.Stood = false;
            ComeBack(s);
        });
        Views.StartAt(s, near);
        Plugin.Log.LogInfo("Player " + (s.Id + 1) + " is back");
    }

    /// Resting heals everybody and brings back the dead.
    public static void Rested() {
        var by = Coop.Current;
        foreach (var s in Coop.Slots) {
            if (s == by || s.Hero == null) continue;
            if (s.State == Presence.Dead) Return(s, 1f);
            else if (Living(s)) Coop.As(s, () => { int was = Routing.Sender; Routing.Sender = s.Index; try { s.Hero.MaxHealth(); } finally { Routing.Sender = was; } });
        }
    }

    /// Waking from a dream heals. Everybody has been dreaming, and whoever presses something first gets all up.
    [HarmonyPatch(typeof(Fsm), "SwitchState")]
    private static class WakePatch {
        private static void Postfix(Fsm __instance, FsmState toState) {
            if (!Coop.Joined || toState == null || toState.Name is not ("Prostrate" or "Prostrate Grimm") || __instance.Name != "Dream Return") return;
            if (__instance.GameObject == null || Coop.Of(__instance.GameObject.transform) is not { Index: 0 }) return;
            foreach (var s in Coop.Slots) {
                if (s.Hero == null) continue;
                if (s.State == Presence.Dead) { Return(s, 1f); continue; }
                s.Brought = s.Fallen = false; s.Rest = s.Rest2 = 0f; s.Back = 1f; s.Hero.renderer.forceRenderingOff = false;
                Coop.As(s, () => { int was = Routing.Sender; Routing.Sender = s.Index; try { s.Hero.MaxHealth(); } finally { Routing.Sender = was; } });
                healed.Add(s);
            }
            asleep = __instance;
        }
    }
    private static Fsm asleep;
    private static void Rouse() {
        if (asleep == null) return;
        if (asleep.GameObject == null || asleep.ActiveStateName is not ("Prostrate" or "Prostrate Grimm" or "Ready")) { asleep = null; return; }
        if (asleep.ActiveStateName != "Ready") return;
        foreach (var s in Coop.Slots) {
            if (s.Index == 0 || s.Actions is not { } a) continue;
            if (a.up.WasPressed || a.down.WasPressed || a.left.WasPressed || a.right.WasPressed || a.attack.WasPressed || a.jump.WasPressed) { asleep.Event("GET UP"); return; }
        }
    }

    // ---- fights behind locked doors ----------------------------------------------------------

    private static float gathered = -99f;
    private static bool Arrived(Slot o, Bounds area) => o.State == Presence.Waiting && o.Exit.Fight || o.State == Presence.Active && (Within(area, o) || Fenced(o, area.center.y));
    private static bool Within(Bounds b, Slot s) { var p = s.Hero.transform.position; return p.x >= b.min.x && p.x <= b.max.x && p.y >= b.min.y && p.y <= b.max.y; }

    /// Between the doors that are going to close.
    private static bool Fenced(Slot s, float level) {
        if (doors == null) { doors = new List<Vector2>(); foreach (var p in PlayMakerFSM.FsmList) if (p != null && p.gameObject.name.StartsWith("Battle Gate")) doors.Add(p.transform.position); }
        float l = float.MaxValue, r = float.MinValue, x = s.Hero.transform.position.x;
        foreach (var d in doors) if (Mathf.Abs(d.y - level) < 14f) { l = Mathf.Min(l, d.x); r = Mathf.Max(r, d.x); }
        return r - l > 8f && x > l + 1f && x < r - 1f && Mathf.Abs(s.Hero.transform.position.y - level) < 14f;
    }
    private static List<Vector2> doors;

    /// The one who started a fight: between the doors, or nearest to the strongest enemy.
    private static Slot Fighter() {
        foreach (var s in Coop.Slots) if (s.Alive && Fenced(s, s.Hero.transform.position.y)) return s;
        HealthManager boss = null;
        foreach (var e in Object.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) if (e.hp >= 80 && !e.isDead && (boss == null || e.hp > boss.hp)) boss = e;
        Slot near = null;
        if (boss != null) foreach (var s in Coop.Slots) if (s.Alive && (near == null || Vector2.Distance(s.Hero.transform.position, boss.transform.position) < Vector2.Distance(near.Hero.transform.position, boss.transform.position))) near = s;
        return near ?? Coop.Current;
    }

    /// Somebody has walked into a place where a fight starts. False: not yet, somebody is missing.
    public static bool EnterArena(Slot s, GameObject arena, bool body) {
        if (Plugin.Arenas.Value != ArenaRule.WaitForEverybody || gm.gameState != GameState.PLAYING) return true;
        if (s.State != Presence.Active) return false;
        var c = arena.GetComponent<Collider2D>();
        var area = c != null ? c.bounds : new Bounds(s.Hero.transform.position, Vector3.one);
        if (Coop.Slots.Exists(o => o != s && Living(o) && !Arrived(o, area))) {
            if (body) Park(s, new Exit { Key = "fight", Fight = true, Area = area, Side = GatePosition.door });
            return false;
        }
        gathered = Time.time;
        foreach (var o in Coop.Slots) if (o.State == Presence.Waiting) Appear(o, o.Hero.transform.position);
        return true;
    }

    /// The one who was missing may have died or left: let somebody walk in again.
    private static void WatchArena() {
        var w = Coop.Slots.Find(o => o.State == Presence.Waiting && o.Exit.Fight);
        if (w != null && w.Timer > 0.3f && !Coop.Slots.Exists(o => o != w && Living(o) && !Arrived(o, w.Exit.Area))) Appear(w, w.Hero.transform.position);
    }

    /// Gates shut for a fight: nobody stays outside.
    public static void GatesClose() {
        if (Time.time - gates < 2f) return;
        gates = Time.time;
        var by = Fighter();
        if (!by.Alive) return;
        Wake();
        float level = by.Hero.transform.position.y;
        bool walled = Fenced(by, level);
        foreach (var s in Coop.Slots) {
            if (s == by || s.Hero == null || Fenced(s, level) || !walled && Vector2.Distance(s.Hero.transform.position, by.Hero.transform.position) < 10f && s.State != Presence.Waiting) continue;
            Vector2 to = by.HasSafe && Vector2.Distance(by.Safe, by.Hero.transform.position) < 8f && (!walled || Fenced(by, level)) ? by.Safe : by.Hero.transform.position;
            if (s.State == Presence.Dead) { if (Helpable) { s.Hero.transform.position = new Vector3(to.x, to.y, s.Hero.transform.position.z); s.Safe = to; } }
            else if (Living(s) && Time.time - gathered > 10f) { Appear(s, to); Views.StartAt(s, by); }
        }
    }

    // ---- bindings in Godhome -----------------------------------------------------------------

    /// The game empties the soul of one Knight when they begin, and heals one when they end.
    [HarmonyPatch(typeof(BossSequenceController), nameof(BossSequenceController.ApplyBindings))]
    private static class BindPatch { private static void Postfix() => Others(false); }
    [HarmonyPatch(typeof(BossSequenceController), nameof(BossSequenceController.RestoreBindings))]
    private static class UnbindPatch { private static void Postfix() => Others(true); }
    private static void Others(bool end) {
        if (!Coop.Joined) return;
        var by = Coop.Current;
        foreach (var s in Coop.Slots) {
            if (s == by || s.Hero == null) continue;
            Coop.As(s, () => {
                int was = Routing.Sender; Routing.Sender = s.Index;
                try {
                    var d = PlayerData.instance;
                    s.Hero.CharmUpdate();
                    d.ClearMP();
                    if (end && d.health > 0) d.MaxHealth(); else if (d.health > d.CurrentMaxHealth) d.health = d.CurrentMaxHealth;
                    gm.soulOrb_fsm.SendEvent("MP LOSE"); gm.soulVessel_fsm.SendEvent("MP RESERVE DOWN");
                } finally { Routing.Sender = was; }
            });
            if (s.State != Presence.Dead) healed.Add(s);
        }
    }

    // ---- tougher enemies -----------------------------------------------------------------------

    private class Toll { public float Rest; public bool Strong; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HealthManager, Toll> tolls = new();

    /// Enemies keep their health, which many bosses look at to change their ways. Hits take less of it instead.
    private static int Soften(HealthManager enemy, int damage) {
        if (!Coop.Joined || Plugin.Enemies.Value == Toughness.Off || damage <= 0 || damage >= 1000) return damage;
        if (!tolls.TryGetValue(enemy, out var t)) tolls.Add(enemy, t = new Toll { Strong = enemy.hp >= 80 });
        float more = Plugin.Enemies.Value switch { Toughness.Light => 0.25f, Toughness.Hard => 1f, _ => 0.5f };
        t.Rest += damage / (1f + more * (t.Strong ? 1f : 0.5f) * (Coop.Slots.Count - 1));
        int now = Mathf.FloorToInt(t.Rest + 0.001f);
        t.Rest -= now;
        return now;
    }

    [HarmonyPatch(typeof(HealthManager), "TakeDamage")]
    private static class HitPatch {
        private static void Prefix(HealthManager __instance, ref HitInstance hitInstance) {
            int full = Mathf.RoundToInt(hitInstance.DamageDealt * hitInstance.Multiplier), now = Soften(__instance, full);
            if (now != full) { hitInstance.DamageDealt = now; hitInstance.Multiplier = 1f; }
        }
    }
    [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.ApplyExtraDamage))]
    private static class ExtraPatch { private static void Prefix(HealthManager __instance, ref int damageAmount) => damageAmount = Soften(__instance, damageAmount); }

    // ---- every frame -----------------------------------------------------------------------

    private static bool Settled(Slot lead) {
        var h = lead.Hero;
        return Coop.Playing && lead.State == Presence.Active && h != null && h.isHeroInPosition && !h.cState.transitioning && !h.cState.dead && !h.cState.hazardDeath && !h.cState.hazardRespawning
            && h.renderer.enabled && (!h.controlReqlinquished && h.acceptingInput || PlayerData.instance.atBench);
    }

    public static void Tick() {
        var lead = Coop.Slots[0];
        if (room != gm.sceneName) { room = gm.sceneName; trails.Clear(); doors = null; moved = false; Star = null; gathered = -99f; woken = null; jump = null; mend = true; SafetyNet.NewRoom(); foreach (var s in Coop.Slots) s.HasSafe = false; }
        if (woken != null && Coop.Playing) { if (Coop.Slots.Contains(woken) && woken.Hero != null) Bring(woken, 0f); woken = null; }
        Jump();
        Mend(lead);
        if (Coop.Playing) Routing.Float();
        Scenery.Light();
        if (Time.time >= bath) { bath = Time.time + 0.5f; Routing.Bathe(); }
        if (healed.Count > 0 && lead.Hero != null && Coop.Playing) {
            foreach (var s in healed) if (s.Hero != null && Coop.Slots.Contains(s)) Coop.As(s, () => { int was = Routing.Sender; Routing.Sender = s.Index; try { s.Hero.proxyFSM.SendEvent("HeroCtrl-Healed"); } finally { Routing.Sender = was; } });
            healed.Clear();
        }
        WatchArena();
        Rouse();
        // Holding Up to help doesn't look up as well, nor does it right after that.
        foreach (var s in Coop.Slots) if (s.Helping && s.Hero != null) {
            if (!Up(s)) { s.Helping = false; continue; }
            s.Hero.lookDelayTimer = 0f; s.Hero.cState.lookingUp = s.Hero.cState.lookingUpAnim = false;
        }
        if (Coop.Playing) Routing.Unroar();
        bool grab = Time.time >= sample;
        if (grab) { sample = Time.time + 0.2f; if (Random.value < 0.05f) Routing.Clean(); }
        for (int i = 0; i < Coop.Slots.Count; i++) {
            var s = Coop.Slots[i];
            if (s.Hero == null) continue;
            var h = s.Hero;
            switch (s.State) {
                case Presence.Active:
                    if (s.Fallen && Coop.Playing) {
                        // Player 1 was down: the game has walked them in, and now somebody else stands here.
                        var by = Coop.Slots.Find(o => o != s && o.Alive && !o.Fallen && o.HasSafe);
                        s.Rest2 += Time.deltaTime;
                        if (Special || s.Rest2 > 8f || !Coop.Slots.Exists(o => o != s && !o.Fallen && o.State != Presence.Dead)) Wake();
                        else if (by != null && Settled(s)) { PutDown(s, by); break; }
                    }
                    SafetyNet.Tick(s);
                    s.Stuck = Coop.Playing && Routing.Abandoned(s) ? s.Stuck + Time.deltaTime : 0f;
                    if (s.Stuck > 3f) {
                        s.Stuck = 0f;
                        Plugin.Log.LogWarning($"Player {s.Id + 1} was held by something that is gone. Letting go");
                        Coop.As(s, () => { h.renderer.enabled = true; h.AffectedByGravity(true); h.RegainControl(); h.StartAnimationControl(); PlayerData.instance.disablePause = false; });
                    }
                    // Nobody is left behind outside the room, however they got there.
                    var p = (Vector2) h.transform.position;
                    // The same when a scene carries somebody off to another part of the room, like the trap in the Beast's Den.
                    if (Coop.Playing && !s.Carried && !h.renderer.enabled && Vector2.Distance(p, s.Was) > 20f && Routing.Pinned(s)) { s.Carried = true; Plugin.Log.LogInfo($"Player {s.Id + 1} was carried off to {p}"); }
                    s.Was = p;
                    if (s.Carried && Coop.Playing && !h.controlReqlinquished) { s.Carried = false; Bring(s, 15f); }
                    bool outside = Coop.Playing && !h.cState.transitioning && !h.cState.dead && !h.cState.hazardDeath && gm.sceneWidth > 1f && (p.x < -3f || p.y < -3f || p.x > gm.sceneWidth + 3f || p.y > gm.sceneHeight + 3f);
                    s.Outside = outside ? s.Outside + Time.deltaTime : 0f;
                    if (s.Outside > 0.7f) {
                        s.Outside = 0f;
                        var mate = Coop.Slots.Find(o => o != s && o.Alive && o.Outside <= 0f && o.HasSafe);
                        Vector2 to = mate != null ? Beside(mate.Safe, mate.Hero.cState.facingRight, 1) : s.HasSafe ? s.Safe : (Vector2) s.Hazard;
                        Plugin.Log.LogInfo($"Player {s.Id + 1} was outside the room at {p}, back to {to}");
                        Appear(s, to); Views.StartAt(s, mate ?? s);
                        break;
                    }
                    if (quiet.Contains(s) && !h.cState.hazardRespawning && !h.cState.hazardDeath && !h.doingHazardRespawn) quiet.Remove(s);
                    if (!s.Stood && Coop.Playing && h.cState.onGround && h.acceptingInput && !h.cState.hazardDeath && !h.cState.hazardRespawning && h.CheckTouchingGround()) s.Stood = true;
                    if (grab && s.Outside <= 0f && Coop.Playing && h.cState.onGround && h.acceptingInput && h.CheckTouchingGround() && h.transform.parent == null && !h.cState.hazardDeath && !h.cState.recoiling) {
                        s.Safe = h.transform.position; s.HasSafe = true;
                        var t = Trail(s);
                        if (t.Count == 0 || Vector2.Distance(t[t.Count - 1], s.Safe) > 0.5f) t.Add(s.Safe);
                        if (t.Count > 60) t.RemoveAt(0);
                    }
                    break;
                case Presence.Waiting:
                    s.Timer += Time.deltaTime;
                    Settle(s);
                    var a = s.Index == 0 ? gm.inputHandler.inputActions : s.Actions;
                    if (s.Timer > 0.5f && gm.gameState == GameState.PLAYING && a.jump.WasPressed) GoBack(s);
                    break;
                case Presence.Dead:
                    if (!DiesAlone(s)) break; // the last one is dying, and everybody starts again
                    Help(s);
                    if (s.State != Presence.Dead || s.Help > 0f || !Coop.Playing || Plugin.Death.Value != DeathRule.Respawn) break;
                    s.Timer -= Time.deltaTime;
                    if (s.Timer <= 0f) Return(s, 0.5f);
                    break;
                case Presence.Following:
                    if (i == 0) break;
                    if (lead.Hero != null) h.transform.position = lead.Hero.transform.position;
                    if (lead.State == Presence.Active && !Settled(lead)) { s.Timer = 0f; break; }
                    s.Timer += Time.deltaTime;
                    if (s.Timer < 0.15f || !Coop.Playing) break;
                    var with = lead.State == Presence.Active ? lead : Coop.Slots.Find(o => o.Alive);
                    if (with == null && lead.State == Presence.Dead && !s.Fallen) with = lead; // they went down before anybody else was in
                    if (with == null) break;
                    if (s.Brought && Special) s.Fallen = s.Brought = false;
                    if (s.Fallen && s.Brought) {
                        with = Coop.Slots.Find(o => o.Alive && !o.Fallen && o.HasSafe);
                        if (with != null) { PutDown(s, with); Views.StartAt(s, with); }
                        break;
                    }
                    Appear(s, Beside(with.Hero.transform.position, with.Hero.cState.facingRight, i));
                    Views.StartAt(s, with);
                    if (s.Fallen) { s.Fallen = false; if (DiesAlone(s)) LieDown(s); }
                    break;
            }
        }
        foreach (var s in Coop.Slots) if (s.Talker != null && (s.Hero == null || !s.Hero.controlReqlinquished)) s.Talker = null;
    }

    /// Stand next to the others instead of inside them, if there is plain floor there.
    private static Vector2 Beside(Vector2 at, bool right, int place) {
        if (!Physics2D.Raycast(at, Vector2.down, 1.8f, 1 << 8)) return at;
        foreach (float gap in new[] { 1.1f, 0.6f })
            foreach (float side in new[] { right ? -1f : 1f, right ? 1f : -1f }) {
                float x = side * gap * place;
                if (Physics2D.Raycast(at, Vector2.right * side, Mathf.Abs(x) + 0.5f, 1 << 8)) continue;
                var to = at + Vector2.right * x;
                if (!Physics2D.Raycast(to, Vector2.down, 1.8f, 1 << 8) || ByExit(to)) continue;
                return to;
            }
        return at;
    }

    /// So close to a way out that a Knight put here would walk straight into it.
    private static bool ByExit(Vector2 p) {
        foreach (var t in TransitionPoint.TransitionPoints) {
            if (t == null || t.isADoor || t.collider == null || !t.collider.enabled) continue;
            var b = t.collider.bounds;
            if (b.size.x > 0f && b.SqrDistance(new Vector3(p.x, p.y, b.center.z)) < 1f) return true;
        }
        return false;
    }

    // ---- player 1's privileges ---------------------------------------------------------------

    /// Somebody else's Knight getting up doesn't mean that the room has begun.
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.FinishedEnteringScene))]
    private static class EnteredPatch { private static bool Prefix() => !Coop.Joined || Coop.Cur == 0 && !quiet.Contains(Coop.Slots[0]); }

    [HarmonyPatch(typeof(GameManager), "SaveGame", typeof(int), typeof(System.Action<bool>))]
    private static class SavePatch {
        private static void Prefix(out int __state) { __state = Coop.Cur; if (Coop.Joined) Coop.Use(0); }
        private static void Finalizer(int __state) { if (Coop.Joined) Coop.Use(__state); }
    }

    /// Charms are shared, so what they change is worked out for everybody.
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.CharmUpdate))]
    private static class CharmPatch {
        private static bool busy;
        private static void Postfix(HeroController __instance) {
            if (!Coop.Joined || busy || !PlayerData.instance.atBench || Coop.Of(__instance) is not { } by) return;
            busy = true;
            try { foreach (var s in Coop.Slots) if (s != by && Living(s)) Coop.As(s, () => s.Hero.CharmUpdate()); } finally { busy = false; }
        }
    }

    [HarmonyPatch(typeof(InputHandler), "Update")]
    private static class PausePatch {
        // Start on a free controller means joining, so this comes before the game sees the button.
        private static bool Prefix() { Controls.Tick(); return !Controls.Swallow; }
        private static void Postfix(InputHandler __instance) => Controls.WatchPause(__instance);
    }
}
