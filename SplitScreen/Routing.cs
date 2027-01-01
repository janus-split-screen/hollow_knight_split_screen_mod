using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace SplitScreen;

/// Decides whose code is running. The game knows one Knight, so before anything of the game runs
/// the context is switched to the player it is about: a Knight's own parts to their owner, what
/// touches a trigger to whoever touched it, and enemies and everything else to the nearest player.
public static class Routing {
    public static int Sender = -1;  // the Knight whose own code is running, or -1
    public static Slot Toucher;     // who set off the running trigger
    public static Fsm Running;      // the state machine that is running, if it isn't a Knight's

    private enum Kind { World, Hero, Vitals, Interface, Fade }

    private class Binding {
        public Kind Kind;
        public Slot Slot, Owner; // Owner: whose health display it is part of
        public Transform At;
        public float Next, Head;
        public bool Loose; // made by a health display and hung onto it afterwards
        public bool? Stage; // does things to a Knight, like laying them down or waking them up
        public Slot Pin;    // whose scene it is playing
    }

    private static readonly ConditionalWeakTable<Fsm, Binding> bindings = new();
    private static readonly Dictionary<GameObject, Slot> owned = new(); // spells and other things a Knight has let loose
    private static readonly Dictionary<GameObject, HashSet<Collider2D>> inside = new();

    public struct Scope { public bool On; public int Cur, Sender; public Slot Toucher; public Fsm Running; }

    private static Scope Save() => new() { On = true, Cur = Coop.Cur, Sender = Sender, Toucher = Toucher, Running = Running };
    private static void Back(Scope s) {
        if (!s.On) return;
        Sender = s.Sender; Toucher = s.Toucher; Running = s.Running;
        Coop.Use(s.Cur < Coop.Slots.Count ? s.Cur : 0);
    }

    // ---- state machines ------------------------------------------------------------------

    private static Binding Get(Fsm f) {
        if (bindings.TryGetValue(f, out var b)) return b;
        var go = f.GameObject;
        if (go == null) return null;
        b = new Binding { At = go.transform };
        var slot = Coop.Of(b.At);
        if (slot != null) { b.Kind = Kind.Hero; b.Slot = slot; }
        else if (go == GameCameras.instance.cameraFadeFSM.gameObject) b.Kind = Kind.Fade;
        else if (b.At.root == GameCameras.instance.transform) {
            b.Kind = Vital(b.At) ? Kind.Vitals : Kind.Interface;
            if (b.Kind == Kind.Vitals) b.Owner = Panel.OwnerOf(b.At) ?? Coop.Slots[0];
        }
        else if (go.layer == 5) b.Kind = Kind.Interface;
        else {
            // Strong enemies change their mind about their target less easily.
            var hp = go.GetComponentInParent<HealthManager>();
            b.Head = hp != null && hp.hp >= 200 ? 6f : 2f;
        }
        b.Loose = f.Name == "blue_health_display";
        bindings.Add(f, b);
        return b;
    }

    private static bool Vital(Transform t) {
        for (; t != null; t = t.parent) if (t.name is "Hud Canvas") return true;
        return false;
    }

    /// Who has let this loose, or null.
    public static Slot OwnerOf(Transform t) {
        if (owned.Count > 0) for (; t != null; t = t.parent) if (owned.TryGetValue(t.gameObject, out var o)) return Coop.Slots.Contains(o) ? o : null;
        return null;
    }

    /// Who is busy with something. Whoever only sits on a bench comes after the others, or they would have
    /// to close the messages of the others' scenes.
    public static Slot Talking => Coop.Slots.Find(s => s.Talker != null && !(s.Talker is Fsm f && f.Name.StartsWith("Bench Control"))) ?? Coop.Slots.Find(s => s.Talker != null);

    // ---- scenes ----------------------------------------------------------------------------

    private static bool Held(Slot s) => s.Alive && s.Hero.controlReqlinquished && Coop.Slots.Contains(s);

    /// Scenes are often played by several objects in turn: one takes a Knight's control away, another
    /// lays them down, a third wakes them up, and each looks for "the" Knight. All have to mean the same.
    private static bool Stages(Fsm f, Binding b) {
        if (b.Stage is { } known) return known;
        b.Stage = false;
        if (b.At == null || b.At.GetComponentInParent<HealthManager>() != null || f.States == null) return false;
        foreach (var state in f.States) foreach (var a in state.Actions) {
            string on = a switch {
                CallMethodProper c when Control(c.methodName?.Value) => c.gameObject.GameObject?.Name,
                SendMessage m when Control(m.functionCall?.FunctionName) => m.gameObject.GameObject?.Name,
                SetMeshRenderer r => r.gameObject.GameObject?.Name,
                SetParent p => p.gameObject.GameObject?.Name,
                Tk2dPlayAnimation t => t.gameObject.GameObject?.Name,
                Tk2dPlayAnimationWithEvents t => t.gameObject.GameObject?.Name,
                _ => null };
            if (on != null && (on.StartsWith("Hero") || on.StartsWith("Knight"))) { b.Stage = true; return true; }
        }
        return false;
    }
    private static bool Control(string method) => method is "RelinquishControl" or "RegainControl" or "StopAnimationControl" or "StartAnimationControl" or "AffectedByGravity";

    /// Whoever set this off, if they are being held at the moment.
    private static void Pin(Fsm f, Binding b, FsmEvent e) {
        if (b.Kind != Kind.World) return;
        if (b.Pin != null) { if (Held(b.Pin)) return; pins.Remove(b); b.Pin = null; }
        // Much is announced to the whole room, as when somebody sits down on a bench. What means nothing to the one
        // that hears it claims nobody, or whoever sits there is taken for the one the next scene is about.
        if (e != null && !Heeds(f, e)) return;
        Slot by = Sender >= 0 && Sender < Coop.Slots.Count ? Coop.Slots[Sender] : null;
        if (by == null && Running != null && Running != f && bindings.TryGetValue(Running, out var from)) by = from.Pin ?? from.Slot;
        if (by == null || !Held(by) || !Stages(f, b)) return;
        // Benches tell the whole room that somebody sits down. A scene that is busy with somebody else goes on being about them.
        if (Holding(f, b) is { } other && other != by) return;
        b.Pin = by; pins.Add(b);
    }
    private static bool Heeds(Fsm f, FsmEvent e) => f.GlobalTransitions.Any(t => t.EventName == e.Name) || f.ActiveState is { } now && now.Transitions.Any(t => t.EventName == e.Name);

    /// Whoever it has taken control of, until it lets go.
    private static Slot Holding(Fsm f, Binding b) {
        foreach (var s in Coop.Slots)
            if (s.Talker is Fsm g && s.Hero != null && s.Hero.controlReqlinquished && (g == f || g.GameObject != null && b.At != null && (g.GameObject.transform.IsChildOf(b.At) || b.At.IsChildOf(g.GameObject.transform)))) return s;
        return null;
    }
    private static readonly List<Binding> pins = new();
    /// The state machines that are busy with somebody.
    public static IEnumerable<Fsm> Holders(Slot s) {
        if (s.Talker is Fsm g && g.GameObject != null) yield return g;
        foreach (var b in pins)
            if (b.Pin == s && b.At != null)
                foreach (var p in b.At.GetComponents<PlayMakerFSM>()) if (p.Fsm != null && p.Fsm != s.Talker as Fsm) yield return p.Fsm;
    }

    /// Nothing is busy with them any more.
    public static void Release(Slot s) {
        s.Talker = null;
        foreach (var b in pins) if (b.Pin == s) b.Pin = null;
        pins.RemoveAll(b => b.Pin == null);
    }

    public static bool Pinned(Slot s) => pins.Exists(b => b.Pin == s) && Held(s);

    /// What held a Knight is gone and nothing else is busy with them: nobody would ever let them go.
    public static bool Abandoned(Slot s) {
        if (!Held(s) || s.Talker is not Fsm g) return false;
        // Back to looking out for somebody who comes near: it has forgotten whom it holds.
        bool idle = g.ActiveStateName is "In Range" or "Out Of Range" || g.Name.StartsWith("Bench Control") && g.ActiveStateName is "Idle" or "Inert";
        if (!idle && g.GameObject != null && g.GameObject.activeInHierarchy) return false;
        return !pins.Exists(b => b.Pin == s && b.At != null && b.At.gameObject.activeInHierarchy && (!idle || b.At.gameObject != g.GameObject));
    }

    private static Slot Choose(Fsm f, Binding b) {
        switch (b.Kind) {
            case Kind.Hero: return Coop.Slots.Contains(b.Slot) ? b.Slot : null;
            case Kind.Vitals: return Coop.Slots.Contains(b.Owner) ? b.Owner : null;
            case Kind.Fade: return Coop.Slots[0];
            case Kind.Interface:
                if (Talking is { } t) return t;
                if (pins.Find(x => x.Pin != null && Held(x.Pin)) is { } scene) return scene.Pin;
                foreach (var s in Coop.Slots) if (s.Alive && s.Actions != null && Pressed(s, s.Index == 0)) return s;
                return b.Slot is { Alive: true } && Coop.Slots.Contains(b.Slot) ? b.Slot : Coop.Slots[0];
        }
        if (b.Pin != null && Held(b.Pin)) return b.Pin;
        if (Holding(f, b) is { } held) return held;
        if (spawner != null && Coop.Slots.Contains(spawner)) return spawner;
        if (Toucher != null) return Toucher;
        for (var t = b.At; owned.Count > 0 && t != null; t = t.parent) if (owned.TryGetValue(t.gameObject, out var o) && Coop.Slots.Contains(o)) return o;
        if (b.At != null && b.At.name == "Spa Region" && f.Name is "Heal HP" or "Heal Soul" && Bathers(b.At.gameObject) is { Count: > 0 } wet) return wet[0];
        var here = b.Slot;
        if (inside.Count > 0 && b.At != null && inside.TryGetValue(b.At.gameObject, out var set) && set.Count > 0) { // others may have been here before anybody joined
            foreach (var c in set) if (c != null && Coop.Of(c.transform) is { Alive: true } s && Acted(s)) { b.Next = Time.time + 0.3f; return s; }
        }
        if (here != null && Time.time < b.Next && here.Alive && Coop.Slots.Contains(here)) return here;
        b.Next = Time.time + 0.2f;
        if (b.At == null) return here ?? Coop.Slots[0];
        return Coop.Nearest(b.At.position, here, b.Head);
    }

    private static HeroActions ActionsOf(Slot s) => s.Index == Coop.Cur ? GameManager.UnsafeInstance.inputHandler.inputActions : s.Actions;
    private static bool Acted(Slot s) { var a = ActionsOf(s); return a.up.WasPressed || a.down.WasPressed || a.attack.WasPressed || a.jump.WasPressed; }
    private static bool Pressed(Slot s, bool first) { var a = ActionsOf(s); return a.openInventory.WasPressed || a.quickMap.WasPressed; }

    private static void Bind(Fsm f, Binding b, Slot to) {
        if (b.Slot == to) return;
        b.Slot = to;
        if (to.Hero == null || f.Variables == null) return;
        foreach (var v in f.Variables.GameObjectVariables) {
            var go = v.Value;
            if (go == null || b.At != null && go.transform.IsChildOf(b.At)) continue;
            var whose = Coop.Of(go.transform);
            if (whose != null && whose != to) v.Value = Twin(go.transform, whose.Hero.transform, to.Hero.transform);
        }
    }

    /// The same part of another Knight.
    private static GameObject Twin(Transform part, Transform from, Transform to) {
        if (part == from) return to.gameObject;
        string path = part.name;
        for (var t = part.parent; t != from; t = t.parent) path = t.name + "/" + path;
        var twin = to.Find(path);
        return twin != null ? twin.gameObject : part.gameObject; // something hung onto that Knight only
    }

    private static bool Enter(Fsm f, FsmEvent e, out Scope scope) {
        scope = default;
        if (!Coop.Joined) return true;
        var b = Get(f);
        if (b == null) return true;
        if (b.Loose && b.At != null) {
            var of = Vital(b.At) ? Panel.OwnerOf(b.At) ?? Coop.Slots[0] : Running != null && bindings.TryGetValue(Running, out var maker) ? maker.Owner : null;
            if (of != null) { b.Kind = Kind.Vitals; b.Owner = of; }
        }
        if (e != null && Sender >= 0) {
            if (e.Name is "HERO DAMAGED" or "FSM CANCEL" && Elses(f, b, Sender)) return false;
            // What happens to one Knight is announced to the whole scene. It isn't news to the others.
            if (b.Kind == Kind.Hero && b.Slot.Index != Sender) return false;
            if (b.Kind == Kind.Vitals && b.Owner.Index != Sender) return false;
            if (b.Kind == Kind.Fade && Rules.Quiet(Coop.Slots[Sender])) return false;
        }
        // The display itself adds the mask to the save data, so only one may.
        else if (e != null && b.Kind == Kind.Vitals && e.Name == "ADD BLUE HEALTH" && b.Owner.Index != Coop.Cur) return false;
        if (Running != null || e != null && Sender >= 0 || b.Pin != null) Pin(f, b, e);
        var s = Choose(f, b);
        bool struck = e != null && b.Kind == Kind.World && e.Name == "BLOCKED HIT" && striker is { Alive: true } && Coop.Slots.Contains(striker) && !(b.Pin != null && Held(b.Pin));
        if (struck) { s = striker; b.Next = Time.time + 0.3f; }
        if (s == null) return true;
        scope = Save();
        Coop.Use(s.Index);
        if (b.Kind == Kind.Hero) { Sender = s.Index; Running = null; Toucher = null; }
        else { Sender = b.Kind == Kind.Vitals ? s.Index : -1; Running = f; Bind(f, b, s); }
        if (struck) Turn(f, s);
        return true;
    }

    /// Somebody else being hurt, or breaking off what they were doing, is no reason to end what this one is doing with another.
    private static bool Elses(Fsm f, Binding b, int sender) {
        if (b.Kind == Kind.Interface) return Talking is { } t && t.Index != sender;
        if (b.Kind != Kind.World) return false;
        if ((b.Pin != null && Held(b.Pin) ? b.Pin : Holding(f, b)) is { } held) return held.Index != sender;
        // Nobody is held yet, but somebody else stands where it is offered.
        if (b.At == null || !inside.TryGetValue(b.At.gameObject, out var set)) return false;
        bool others = false;
        foreach (var c in set) if (c != null && c.isActiveAndEnabled && Coop.Of(c.transform) is { Alive: true } o) { if (o.Index == sender) return false; others = true; }
        return others;
    }

    private static Slot striker;
    [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.Hit))]
    private static class StrikePatch {
        private static void Prefix(HitInstance hitInstance, out Slot __state) {
            __state = striker; striker = null;
            if (Coop.Joined && hitInstance.Source != null) striker = Coop.Of(hitInstance.Source.transform) ?? OwnerOf(hitInstance.Source.transform);
        }
        private static void Finalizer(Slot __state) => striker = __state;
    }

    // A lifeblood seed gives its mask a while after it was struck, by a timer of its own, or at once if the
    // room is left before that. Either way it is for whoever struck it.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Slot> seeds = new(); // by what waits for the room to be left

    [HarmonyPatch(typeof(ScuttlerControl), nameof(ScuttlerControl.Hit))]
    private static class SeedPatch {
        private static void Prefix(ScuttlerControl __instance, HitInstance damageInstance, out (bool alive, int cur, int sender) __state) {
            __state = (__instance.alive, Coop.Cur, Sender);
            if (!Coop.Joined || damageInstance.Source == null) return;
            if ((Coop.Of(damageInstance.Source.transform) ?? OwnerOf(damageInstance.Source.transform)) is { } s) { Coop.Use(s.Index); Sender = s.Index; }
        }
        private static void Postfix(ScuttlerControl __instance, (bool alive, int cur, int sender) __state) {
            if (!Coop.Joined || !__state.alive || __instance.alive) return;
            var waiting = (AccessTools.Field(typeof(GameManager), "UnloadingLevel").GetValue(GameManager.instance) as Delegate)?.GetInvocationList();
            if (waiting is { Length: > 0 } && waiting[waiting.Length - 1] is var last && last.Method.Name.Contains("<Heal>") && last.Target != null) seeds.Add(last.Target, Coop.Current);
        }
        private static void Finalizer((bool alive, int cur, int sender) __state) { if (!Coop.Joined) return; Sender = __state.sender; Coop.Use(__state.cur); }
    }

    [HarmonyPatch]
    private static class SeedLeftPatch {
        private static IEnumerable<MethodBase> TargetMethods() => AccessTools.FirstInner(typeof(ScuttlerControl), t => t.GetMethods(AccessTools.all).Any(m => m.Name.Contains("<Heal>b__")))
            .GetMethods(AccessTools.all).Where(m => m.Name.Contains("<Heal>b__"));
        private static void Prefix(object __instance, out (int cur, int sender) __state) {
            __state = (Coop.Cur, Sender);
            if (Coop.Joined && seeds.TryGetValue(__instance, out var s) && Coop.Slots.Contains(s)) { Coop.Use(s.Index); Sender = s.Index; }
        }
        private static void Finalizer((int cur, int sender) __state) { if (!Coop.Joined) return; Sender = __state.sender; Coop.Use(__state.cur); }
    }

    /// Guards hold their shield towards the nearest Knight, block on both sides, and strike back the way they face. Whoever struck gets the answer.
    private static void Turn(Fsm f, Slot s) {
        if (f.Name != "ZombieShieldControl" || f.GameObject == null || f.ActiveStateName is not { } now || !now.StartsWith("Shield ")) return;
        bool right = s.Hero.transform.position.x > f.GameObject.transform.position.x;
        string to = right ? now.Replace("Left", "Right") : now.Replace("Right", "Left");
        if (to != now && f.GetState(to) is { } state) f.SetState(state.Name);
    }

    /// Does something to a state machine from outside, as if it did it itself.
    public static void Run(PlayMakerFSM p, Slot s, Action what) {
        var scope = Save();
        try { Coop.Use(s.Index); Sender = s.Index; Toucher = null; Running = p.Fsm; what(); } finally { Back(scope); }
    }

    [HarmonyPatch]
    private static class FsmPatch {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { "Update", "FixedUpdate", "LateUpdate", "Start", "OnEnable", "OnDisable" }.Select(n => (MethodBase) AccessTools.Method(typeof(Fsm), n, Type.EmptyTypes));
        private static void Prefix(Fsm __instance, out Scope __state) => Enter(__instance, null, out __state);
        private static void Finalizer(Scope __state) => Back(__state);
    }

    /// The name of an area appearing closes the bench somebody is sitting on, and they never get up again.
    [HarmonyPatch(typeof(Fsm), nameof(Fsm.ProcessEvent)), HarmonyPriority(Priority.First)]
    private static class TitlePatch {
        private static bool Prefix(Fsm __instance, FsmEvent fsmEvent) =>
            fsmEvent?.Name != "BIG TITLE START" || !Coop.Joined || !Coop.Slots.Exists(s => s.Talker == (object) __instance && s.Hero != null && s.Hero.controlReqlinquished);
    }

    [HarmonyPatch(typeof(Fsm), nameof(Fsm.ProcessEvent))]
    private static class EventPatch {
        private static bool Prefix(Fsm __instance, FsmEvent fsmEvent, out Scope __state) {
            __state = default;
            if (!Coop.Joined) return true;
            if (fsmEvent != null && fsmEvent.Name == "BG CLOSE") Rules.GatesClose();
            if (fsmEvent != null && fsmEvent.Name.StartsWith("QUAKE FALL") && !Scenery.Hears(__instance, fsmEvent.Name)) return false;
            // Somebody is joining, and their Knight comes in a scene of its own. The others haven't gone anywhere.
            if (Coop.Pending != null && fsmEvent != null && fsmEvent.Name == "LEVEL LOADED" && (__instance.GameObject == null || Coop.Of(__instance.GameObject.transform) != Coop.Pending)) return false;
            // The others' old companions have been dismissed by now, so this one has only just been called.
            if (fsmEvent != null && fsmEvent.Name == "LEVEL LOADED" && __instance.GameObject is { } called && owned.TryGetValue(called, out var whose) && whose.Index > 0) return false;
            return Enter(__instance, fsmEvent, out __state);
        }
        private static void Finalizer(Scope __state) => Back(__state);
    }

    [HarmonyPatch(typeof(Fsm), nameof(Fsm.BroadcastEvent), typeof(FsmEvent), typeof(bool))]
    private static class BroadcastPatch {
        private static void Prefix(FsmEvent fsmEvent) { if (fsmEvent.Name != "BENCHREST") return; Coop.Left.Clear(); if (Coop.Joined) Rules.Rested(); }
    }

    /// Knights tell "the" HUD that they have been healed. Opening and closing is copied by Panel.
    [HarmonyPatch(typeof(Fsm), nameof(Fsm.BroadcastEventToGameObject), typeof(GameObject), typeof(FsmEvent), typeof(FsmEventData), typeof(bool), typeof(bool))]
    private static class HudPatch {
        private static void Prefix(ref GameObject go, FsmEvent fsmEvent) {
            int by = Sender >= 0 ? Sender : Coop.Cur;
            if (!Coop.Joined || by <= 0 || by >= Coop.Slots.Count || go == null || go.layer != 5 || fsmEvent == null || fsmEvent.Name is "IN" or "OUT" or "OUT INSTANT") return;
            var hud = GameCameras.instance.hudCanvas;
            if (go != hud && go.transform.parent != hud.transform || Panel.Of(Coop.Slots[by]) is not { } p) return;
            if (go == hud) go = p.root;
            else if (p.root.transform.Find(go.name) is { } part) go = part.gameObject; // benches talk to "Health"
        }
    }

    private static readonly Dictionary<Slot, Slot> roared = new(); // who holds their ears because somebody else was roared at
    private static float deaf;

    /// The roar is over for the one it was meant for, so it is for everybody.
    public static void Unroar() {
        if (roared.Count == 0) { deaf = 0f; return; }
        Slot stuck = null;
        foreach (var r in roared) {
            bool gone = !Coop.Slots.Contains(r.Key) || r.Key.Hero == null;
            if (gone || !Locked(r.Key)) { roared.Remove(r.Key); return; }
            if (!Coop.Slots.Contains(r.Value) || r.Value.Hero == null || !Locked(r.Value)) stuck = r.Key;
        }
        deaf = stuck != null ? deaf + Time.deltaTime : 0f;
        if (deaf < 0.5f) return;
        deaf = 0f; roared.Remove(stuck);
        Plugin.Log.LogInfo($"Player {stuck.Id + 1} was left covering their ears");
        var f = FSMUtility.LocateFSM(stuck.Hero.gameObject, "Roar Lock");
        Run(f, stuck, () => f.SendEvent("ROAR EXIT"));
    }
    private static bool Locked(Slot s) => FSMUtility.LocateFSM(s.Hero.gameObject, "Roar Lock")?.ActiveStateName is { } n && n != "Detect" && n != "Init";

    // ---- what rooms tell a Knight --------------------------------------------------------------

    private static bool Personal(string flag) => flag is "Dream Convo" or "Dream Returning" or "Dream Return Long" or "Gate Returning" or "Grimm Return" or "Dream Focus" or "Dream End";

    /// Rooms switch things on and off in "the" Knight, like charms or the dream gate. They mean all of them.
    [HarmonyPatch(typeof(SetFsmBool), "DoSetFsmBool")]
    private static class FlagPatch {
        private static void Postfix(SetFsmBool __instance) {
            if (!Coop.Joined || __instance.setValue == null || __instance.Fsm.GetOwnerDefaultTarget(__instance.gameObject) is not { } go || go == null || Coop.Of(go.transform) is not { } s || s.Hero.gameObject != go || __instance.Owner == go || Personal(__instance.variableName.Value)) return;
            foreach (var o in Coop.Slots) if (o != s && o.Hero != null && Flag(o, __instance.fsmName.Value, __instance.variableName.Value) is { } v) v.Value = __instance.setValue.Value;
        }
    }
    private static FsmBool Flag(Slot s, string fsm, string name) => FSMUtility.LocateFSM(s.Hero.gameObject, fsm)?.FsmVariables.FindFsmBool(name);

    /// Somebody who joins gets to know what the others were told.
    public static void Tell(Slot s) {
        foreach (var (fsm, name) in new[] { ("Dream Nail", "Dream Gate Allowed"), ("Dream Nail", "Dream Warp Allowed"), ("Dream Nail", "Room Override"), ("ProxyFSM", "No Charms"), ("Spell Control", "Scream 2 Zone") })
            if (Flag(Coop.Slots[0], fsm, name) is { } a && Flag(s, fsm, name) is { } b) b.Value = a.Value;
    }

    /// Whoever leaves a dream is told to wake up lying down. Player 1 leads into the next room, so it is them.
    public static void HandOver(Slot from, Slot to) {
        foreach (var name in new[] { "Dream Returning", "Dream Return Long", "Gate Returning", "Grimm Return" })
            if (Flag(from, "Dream Return", name) is { Value: true } a && Flag(to, "Dream Return", name) is { } b) { a.Value = false; b.Value = true; }
    }

    /// A boss that roars at one Knight roars at all of them.
    [HarmonyPatch]
    private static class RoarPatch {
        private static bool busy;
        private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[] {
            AccessTools.Method(typeof(Fsm), nameof(Fsm.BroadcastEventToGameObject), new[] { typeof(GameObject), typeof(FsmEvent), typeof(FsmEventData), typeof(bool), typeof(bool) }) };
        private static void Postfix(Fsm __instance, GameObject go, FsmEvent fsmEvent, FsmEventData eventData, bool sendToChildren, bool excludeSelf) {
            if (!Coop.Joined || busy || go == null || fsmEvent == null || !fsmEvent.Name.StartsWith("ROAR")) return;
            if (Coop.Of(go.transform) is not { } s || s.Hero.gameObject != go) return;
            if (fsmEvent.Name == "ROAR ENTER") Rules.Wake();
            busy = true;
            try {
                var from = FSMUtility.LocateFSM(go, "Roar Lock");
                foreach (var o in Coop.Slots) {
                    if (o == s || !o.Alive) continue;
                    var to = FSMUtility.LocateFSM(o.Hero.gameObject, "Roar Lock");
                    if (from != null && to != null)
                        foreach (var v in from.FsmVariables.GameObjectVariables) if (v.Name == "Roar Object") to.FsmVariables.GetFsmGameObject(v.Name).Value = v.Value;
                    // A scene that wakes "the" Knight itself doesn't know about the others.
                    bool scene = fsmEvent.Name == "ROAR EXIT SCENE";
                    __instance.BroadcastEventToGameObject(o.Hero.gameObject, scene ? FsmEvent.GetFsmEvent("ROAR EXIT") : fsmEvent, eventData, sendToChildren, excludeSelf);
                    if (fsmEvent.Name == "ROAR ENTER") roared[o] = s; else roared.Remove(o);
                }
            } finally { busy = false; }
        }
    }

    /// The action that calls methods looks its target up once and then keeps it, whoever is meant later.
    [HarmonyPatch(typeof(CallMethodProper), nameof(CallMethodProper.OnEnter))]
    private static class CallPatch {
        private static void Prefix(CallMethodProper __instance) {
            if (__instance.cachedMethodInfo == null || __instance.cachedBehaviour is not Component c) return;
            if (c == null || c.gameObject != __instance.Fsm.GetOwnerDefaultTarget(__instance.gameObject)) __instance.cachedMethodInfo = null;
        }
    }

    [HarmonyPatch(typeof(FindGameObject), "Find")]
    private static class FindPatch {
        // A Knight that looks for its companion, to see whether it needs a new one, doesn't mean somebody else's.
        private static bool Prefix(FindGameObject __instance) {
            if (!Coop.Joined || Sender < 0 || __instance.withTag?.Value is not ("Grimmchild" or "Orbit Shield") || __instance.store == null) return true;
            __instance.store.Value = Array.Find(GameObject.FindGameObjectsWithTag(__instance.withTag.Value), g => (owned.TryGetValue(g, out var o) ? o : Coop.Slots[0]).Index == Sender);
            return false;
        }
        private static void Postfix(FindGameObject __instance) {
            if (!Coop.Joined || __instance.store?.Value == null) return;
            var s = Coop.Of(__instance.store.Value.transform);
            if (s != null && s != Coop.Current && Coop.Current.Hero != null) __instance.store.Value = Twin(__instance.store.Value.transform, s.Hero.transform, Coop.Current.Hero.transform);
        }
    }

    // ---- triggers ------------------------------------------------------------------------

    /// Returns false if the game shouldn't hear about it: somebody leaves while somebody else stays.
    private static bool Touch(Component self, Collider2D other, bool enter, bool exit, out Scope scope) {
        scope = default;
        if (!Coop.Joined || other == null) return true;
        var s = Coop.Of(other.transform);
        if (s == null) return true;
        if (enter || exit) {
            inside.TryGetValue(self.gameObject, out var set);
            if (enter) { if (set == null) inside[self.gameObject] = set = new(); set.Add(other); }
            else if (set != null) {
                set.Remove(other);
                foreach (var c in set) if (c != null && c.isActiveAndEnabled && c.name == other.name && Coop.Of(c.transform) is { Alive: true } o && o != s) return false;
            }
        }
        scope = Save();
        Coop.Use(s.Index);
        Sender = -1; Toucher = s;
        return true;
    }

    private static readonly List<Slot> bathers = new();
    private static bool second;
    private static List<Slot> Bathers(GameObject spring) {
        bathers.Clear();
        if (inside.TryGetValue(spring, out var set)) foreach (var s in Coop.Slots) foreach (var c in set) if (c != null && Coop.Of(c.transform) == s && s.Alive) { bathers.Add(s); break; }
        return bathers;
    }

    /// A hot spring heals the first player in it by itself. This does the same for the others.
    public static void Bathe() {
        second = !second;
        foreach (var spring in inside.Keys) {
            if (spring == null || spring.name != "Spa Region") continue;
            var all = Bathers(spring).ToArray();
            for (int i = 1; i < all.Length; i++) {
                var s = all[i];
                Coop.As(s, () => {
                    int was = Sender; Sender = s.Index;
                    try { var d = PlayerData.instance; if (d.health < d.CurrentMaxHealth && second) s.Hero.AddHealth(1); s.Hero.AddMPCharge(6); } finally { Sender = was; }
                });
            }
        }
    }

    private static readonly List<(PlayMakerFSM, Slot)> sinking = new();

    /// Water waits for a Knight and then for them to leave. Whoever comes in meanwhile must float too.
    public static void Float() {
        sinking.Clear();
        foreach (var pool in inside) {
            if (pool.Key == null || pool.Value.Count < 2 || !pool.Key.name.StartsWith("Surface Water Region")) continue;
            var p = FSMUtility.LocateFSM(pool.Key, "Surface Water Region");
            if (p == null || p.ActiveStateName != "In") continue;
            float surface = p.FsmVariables.GetFsmFloat("Hero Surface Y").Value;
            foreach (var c in pool.Value) {
                if (c == null || Coop.Of(c.transform) is not { Alive: true } s || sinking.Exists(x => x.Item2 == s)) continue;
                if (s.Hero.transform.position.y < surface - 0.05f && s.Hero.rb2d.linearVelocity.y <= 0f && s.Hero.rb2d.simulated && FSMUtility.LocateFSM(s.Hero.gameObject, "Surface Water")?.ActiveStateName == "Inactive") sinking.Add((p, s));
            }
        }
        foreach (var (p, s) in sinking) {
            var scope = Save();
            try { Coop.Use(s.Index); Sender = -1; Toucher = s; Running = p.Fsm; Bind(p.Fsm, Get(p.Fsm), s); p.SetState("Big Splash?"); } finally { Back(scope); }
        }
    }

    /// Waits for somebody to walk in, and then locks the doors.
    private static readonly ConditionalWeakTable<Fsm, HashSet<string>> arenas = new();
    private static bool Arena(Fsm f) {
        if (!arenas.TryGetValue(f, out var doors)) {
            doors = new HashSet<string>();
            if (f.States.Any(s => s.Actions.Any(a => a is SendEventByName { sendEvent: { Value: "BG CLOSE" or "BG QUICK CLOSE" } }))) // a state that leads there without somebody walking in again
                foreach (var s in f.States) if (s.Actions.Any(a => a is Trigger2dEvent or Trigger2dEventLayer) && s.Transitions.Length > 0) doors.Add(s.Name);
            arenas.Add(f, doors);
        }
        return doors.Count > 0 && doors.Contains(f.ActiveStateName);
    }

    [HarmonyPatch]
    private static class ArenaPatch {
        private static IEnumerable<MethodBase> TargetMethods() => from t in new[] { typeof(Trigger2dEvent), typeof(Trigger2dEventLayer) } from n in new[] { "DoTriggerEnter2D", "DoTriggerStay2D" } select (MethodBase) AccessTools.DeclaredMethod(t, n) into m where m != null select m;
        private static bool Prefix(FsmStateAction __instance, Collider2D __0, MethodBase __originalMethod) {
            if (!Coop.Joined || __0 == null || Coop.Of(__0.transform) is not { } who || !Arena(__instance.Fsm)) return true;
            if (__instance is Trigger2dEvent t) {
                if (!__originalMethod.Name.Contains(t.trigger == PlayMakerUnity2d.Trigger2DType.OnTriggerEnter2D ? "Enter" : t.trigger == PlayMakerUnity2d.Trigger2DType.OnTriggerStay2D ? "Stay" : "none")) return true;
                if (!t.collideTag.IsNone && !string.IsNullOrEmpty(t.collideTag.Value) && t.collideTag.Value != "Untagged" && !__0.CompareTag(t.collideTag.Value)) return true;
            }
            return Rules.EnterArena(who, __instance.Fsm.GameObject, who.Hero.transform == __0.transform);
        }
    }

    private static Collider2D ColliderOf(object o) => o as Collider2D ?? (o as Collision2D)?.collider;

    // Scripts that remember only that "somebody" is inside.
    private static readonly HashSet<Type> yesOrNo = new() { typeof(PlayMakerUnity2DProxy), typeof(AlertRange), typeof(HeroDetect), typeof(GrimmEnemyRange), typeof(EnemyWakeRegion), typeof(MusicRegion), typeof(RegionSetAudio), typeof(RainVibrationRegion), typeof(SceneryTriggerCircle), typeof(TriggerActivateComponent), typeof(TriggerActivateGameObject), typeof(TriggerEnterEvent), typeof(GradeTrigger), typeof(EnviroRegion), typeof(GlowResponse) };

    private static readonly Type[] heroParts = { typeof(HeroController), typeof(HeroAnimationController), typeof(HeroAudioController), typeof(HeroBox), typeof(NailSlash), typeof(InvulnerablePulse), typeof(ConveyorMovementHero), typeof(HeroVibrationController) };

    [HarmonyPatch]
    private static class ScriptTouchPatch {
        private static IEnumerable<MethodBase> TargetMethods() {
            foreach (var t in typeof(HeroController).Assembly.GetTypes()) {
                if (!typeof(MonoBehaviour).IsAssignableFrom(t) || t.ContainsGenericParameters || heroParts.Contains(t) || t == typeof(CameraLockArea)) continue;
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!m.IsAbstract && m.ReturnType == typeof(void) && m.Name is "OnTriggerEnter2D" or "OnTriggerStay2D" or "OnTriggerExit2D" or "OnCollisionEnter2D" or "OnCollisionStay2D" or "OnCollisionExit2D" && m.GetParameters().Length == 1) yield return m;
            }
        }
        private static bool Prefix(MonoBehaviour __instance, object __0, MethodBase __originalMethod, out Scope __state) {
            __state = default;
            if (!Coop.Joined) return true;
            bool known = yesOrNo.Contains(__instance.GetType());
            bool go = Touch(__instance, ColliderOf(__0), known && __originalMethod.Name == "OnTriggerEnter2D", known && __originalMethod.Name == "OnTriggerExit2D", out __state);
            if (go && __state.On) // these remember the first Knight they have seen
                switch (__instance) {
                    case RestBench b: b.heroCtrl = Coop.Current.Hero; break;
                    case SteepSlope p: p.hc = Coop.Current.Hero; break;
                    case EnviroRegion e: e.heroCtrl = Coop.Current.Hero; break;
                    case WalkArea w: w.heroCtrl = Coop.Current.Hero; w.activated = false; break;
                }
            return go;
        }
        private static void Finalizer(Scope __state) => Back(__state);
    }

    [HarmonyPatch]
    private static class FsmTouchPatch {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { "OnTriggerEnter2D", "OnTriggerStay2D", "OnTriggerExit2D", "OnCollisionEnter2D", "OnCollisionStay2D", "OnCollisionExit2D" }.Select(n => (MethodBase) AccessTools.Method(typeof(Fsm), n));
        private static bool Prefix(Fsm __instance, object __0, MethodBase __originalMethod, out Scope __state) {
            __state = default;
            if (!Coop.Joined) return true;
            var b = Get(__instance);
            if (b == null || b.Kind == Kind.Hero) return true;
            return Touch(__instance.FsmComponent, ColliderOf(__0), __originalMethod.Name == "OnTriggerEnter2D", __originalMethod.Name == "OnTriggerExit2D", out __state);
        }
        private static void Finalizer(Scope __state) => Back(__state);
    }

    // ---- the Knights' own parts ------------------------------------------------------------

    [HarmonyPatch]
    private static class HeroPatch {
        private static readonly HashSet<string> messages = new() { "Start", "Update", "FixedUpdate", "LateUpdate", "OnEnable", "OnDisable", "OnTriggerEnter2D", "OnTriggerStay2D", "OnTriggerExit2D", "OnCollisionEnter2D", "OnCollisionStay2D", "OnCollisionExit2D", "TakeDamage", "AnimationCompleteDelegate" };
        private static IEnumerable<MethodBase> TargetMethods() {
            foreach (var t in heroParts)
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (messages.Contains(m.Name) && m.ReturnType == typeof(void)) yield return m;
        }
        private static bool Prefix(Component __instance, MethodBase __originalMethod, out Scope __state) {
            __state = default;
            if (!Coop.Joined) return true;
            var s = Coop.Of(__instance.transform);
            if (s == null) return true;
            // Knights who are hidden or waiting stand still.
            if (s.State != Presence.Active && __instance is HeroController or HeroAnimationController && __originalMethod.Name.EndsWith("Update")) return false;
            __state = Save();
            Coop.Use(s.Index); Sender = s.Index; Running = null; Toucher = null;
            return true;
        }
        private static void Finalizer(Scope __state) => Back(__state);
    }

    /// A Knight's coroutines go on in their own context. This looks at all that are started, because
    /// the methods that make them are so short that the runtime copies them into their callers, where
    /// a patch doesn't reach them.
    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), typeof(System.Collections.IEnumerator))]
    private static class CoroutinePatch {
        private static readonly Dictionary<Type, FieldInfo> self = new();
        private static void Prefix(ref System.Collections.IEnumerator routine) {
            if (!Coop.Joined || routine == null) return;
            var type = routine.GetType();
            if (type.DeclaringType == typeof(GameManager) && type.Name.StartsWith("<PlayerDeadFromHazard>")) { routine = Coop.Wrap(Coop.Current, Rules.HazardAlone(Coop.Current)); return; }
            // Cutscenes that hold "the" Knight for a while belong to whoever set them off, after their first pause too.
            if (type.DeclaringType == typeof(BridgeLever) || type.DeclaringType == typeof(BossSequenceDoor) || type.DeclaringType == typeof(ScuttlerControl) && type.Name.StartsWith("<Heal>")) { routine = Coop.Wrap(Coop.Current, routine); return; }
            if (type.DeclaringType != typeof(HeroController)) return;
            if (!self.TryGetValue(type, out var f)) self[type] = f = AccessTools.Field(type, "<>4__this");
            if (f?.GetValue(routine) is not HeroController h || Coop.Of(h) is not { } s) return;
            routine = Coop.Wrap(s, type.Name.StartsWith("<Die>") && (Rules.DiesAlone(s) || Rules.Ending(s)) ? Rules.DieAlone(s) : routine);
        }
    }

    [HarmonyPatch(typeof(HeroController), "Awake")]
    private static class AwakePatch {
        private static void Prefix(HeroController __instance) { if (Coop.Pending is { Hero: null }) Coop.Arrive(__instance); }
    }

    /// Things in a room ask to be told when the Knight has arrived. One that is gone by then throws, which
    /// ends the arrival halfway, and as it never takes its name off the list, every later one as well.
    [HarmonyPatch(typeof(HeroController), "SendHeroInPosition")]
    private static class ArrivalPatch {
        private static readonly FieldInfo[] lists = new[] { "heroInPosition", "heroInPositionDelayedA", "heroInPositionDelayedB" }.Select(n => AccessTools.Field(typeof(HeroController), n)).ToArray();
        private static bool Prefix(HeroController __instance, bool forceDirect) {
            if (!Coop.Joined) return true;
            __instance.isHeroInPosition = true;
            __instance.animCtrl.waitingToEnter = false;
            foreach (var list in lists) {
                if (list.GetValue(__instance) is not HeroController.HeroInPosition all) continue;
                foreach (var one in all.GetInvocationList()) {
                    try { ((HeroController.HeroInPosition) one)(forceDirect); }
                    catch (Exception e) {
                        list.SetValue(__instance, Delegate.Remove((Delegate) list.GetValue(__instance), one));
                        Plugin.Log.LogWarning($"Player {Coop.Of(__instance)?.Id + 1} arrived, but {one.Method.DeclaringType} is gone: {e.GetType().Name}");
                    }
                }
            }
            return false;
        }
    }

    /// Remember which scene object has taken control of a Knight.
    [HarmonyPatch]
    private static class ControlPatch {
        private static IEnumerable<MethodBase> TargetMethods() => new[] { "RelinquishControl", "RelinquishControlNotVelocity", "RegainControl" }.Select(n => (MethodBase) AccessTools.Method(typeof(HeroController), n));
        private static void Postfix(HeroController __instance, MethodBase __originalMethod) {
            if (!Coop.Joined || Coop.Of(__instance) is not { } s) return;
            if (__originalMethod.Name == "RegainControl") s.Talker = null;
            else if (Running != null) s.Talker ??= Running;
        }
    }

    // ---- things that fly about ---------------------------------------------------------------

    // What is spawned starts up before the pool hands it over, and a used one is still down as its last
    // owner's. A fireball decides then which way to fly, by the way "the" Knight faces.
    private static Slot spawner; // who is letting loose what is being spawned

    [HarmonyPatch(typeof(ObjectPool), nameof(ObjectPool.Spawn), typeof(GameObject), typeof(Transform), typeof(Vector3), typeof(Quaternion))]
    private static class SpawnPatch {
        private static void Prefix(out Slot __state) {
            __state = spawner;
            // What a spell lets loose in turn belongs to whoever cast it.
            if (Coop.Joined) spawner = Sender >= 0 && Sender < Coop.Slots.Count ? Coop.Slots[Sender] : spawner ?? (Running?.GameObject is { } go && go != null ? OwnerOf(go.transform) : null);
        }
        private static void Postfix(GameObject prefab, GameObject __result) {
            if (!Coop.Joined || __result == null) return;
            if (HeroController.UnsafeInstance is { } h && (prefab == h.spikeDeathPrefab || prefab == h.acidDeathPrefab)) EarlyDriver.Instance.StartCoroutine(Expire(__result));
            if (spawner != null) owned[__result] = spawner; else owned.Remove(__result);
        }
        private static void Finalizer(Slot __state) => spawner = __state;
    }

    /// What is left of a Knight in spikes or acid goes when the game says that it puts "the" Knight back, which
    /// it never does for somebody who comes back while the others play on. Without this they pile up.
    private static System.Collections.IEnumerator Expire(GameObject remains) {
        yield return new WaitForSeconds(0.8f);
        if (remains == null || !remains.activeSelf) yield break;
        foreach (var f in remains.GetComponentsInChildren<PlayMakerFSM>()) f.SendEvent("HAZARD RELOAD");
    }

    /// Scripts that keep looking for "the" Knight.
    [HarmonyPatch]
    private static class SeekPatch {
        private static IEnumerable<MethodBase> TargetMethods() {
            foreach (var t in new[] { typeof(Walker), typeof(LineOfSightDetector), typeof(ScuttlerControl), typeof(GeoControl), typeof(SoulOrb), typeof(KnightHatchling), typeof(GrassCut), typeof(SlopePlat) })
                foreach (var n in new[] { "Update", "FixedUpdate" })
                    if (t.GetMethod(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } m) yield return m;
        }
        private static void Prefix(MonoBehaviour __instance, out Scope __state) {
            __state = default;
            if (!Coop.Joined) return;
            var s = owned.TryGetValue(__instance.gameObject, out var o) && Coop.Slots.Contains(o) && o.Alive ? o : Coop.Nearest(__instance.transform.position);
            if (s.Hero == null) return;
            __state = Save();
            Coop.Use(s.Index);
            switch (__instance) {
                case Walker w: w.hero = s.Hero; break;
                case GeoControl g: g.hero = s.Hero; break;
                case SoulOrb b: b.target = s.Hero.transform; break;
                case ScuttlerControl c: c.hero = s.Hero.transform; break;
                case SlopePlat p: // goes by whoever stands on it
                    var on = p.GetComponentInChildren<Collider2D>();
                    p.hero = ((on != null ? Coop.Slots.Find(x => x.Alive && x.Hero.col2d.IsTouching(on)) : null) ?? s).Hero.gameObject; break;
            }
        }
        private static void Finalizer(Scope __state) => Back(__state);
    }

    // ---- housekeeping ----------------------------------------------------------------------

    public static Fsm BenchOf(HeroController h) {
        Fsm best = null; float d = float.MaxValue;
        foreach (var p in PlayMakerFSM.FsmList) {
            if (p == null || p.FsmName != "Bench Control") continue;
            float x = Vector2.Distance(p.transform.position, h.transform.position);
            if (x < d) { d = x; best = p.Fsm; }
        }
        return best;
    }

    /// Sends somebody's companions away. In a new room their Knight calls new ones, if it doesn't find the old ones just before they go.
    public static void Dismiss(Slot s) {
        foreach (var k in owned.Where(p => p.Value == s).Select(p => p.Key).ToList())
            if (k != null && k.activeSelf && (k.name.StartsWith("Grimmchild") || k.name.StartsWith("Orbit Shield") || k.name.StartsWith("Weaverling") || k.name.StartsWith("Knight Hatchling"))) { owned.Remove(k); ObjectPool.Recycle(k); }
    }

    /// Somebody is leaving: whatever was busy with them turns to the others. Their Knight still exists.
    public static void Forget(Slot s) {
        foreach (var p in PlayMakerFSM.FsmList)
            if (p != null && p.Fsm != null && bindings.TryGetValue(p.Fsm, out var b) && b.Slot == s && b.Kind != Kind.Hero)
                Bind(p.Fsm, b, Coop.Slots.Count > 2 && b.At != null ? Coop.Nearest(b.At.position) : Coop.Slots[0]);
        Dismiss(s);
        foreach (var k in owned.Where(p => p.Value == s).Select(p => p.Key).ToList()) owned.Remove(k);
    }

    /// A new Knight has arrived. Some of its parts may have started before anybody knew whose they are.
    public static void Adopt(HeroController h) {
        foreach (var p in h.GetComponentsInChildren<PlayMakerFSM>(true)) if (p.Fsm != null) bindings.Remove(p.Fsm);
    }

    public static void Clean() {
        foreach (var b in pins.Where(b => b.At == null || b.Pin == null || !Held(b.Pin)).ToList()) { b.Pin = null; pins.Remove(b); }
        foreach (var k in owned.Keys.Where(k => k == null).ToList()) owned.Remove(k);
        foreach (var k in inside.Keys.Where(k => k == null).ToList()) inside.Remove(k);
    }
}
