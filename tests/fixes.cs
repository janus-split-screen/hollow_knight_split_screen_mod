// A check for every fix for things only co-op could break, in the running test game. Two players have to
// be in the game already, on a save that may be spoiled. The last checks need the internet and join two more,
// so start the game anew before running this again.
//   tools/snippet.sh tests/fixes.cs 600
using System;using System.Collections;using System.Collections.Generic;using System.Linq;using UnityEngine;using HutongGames.PlayMaker;using GlobalEnums;using SplitScreenHarness;using Object=UnityEngine.Object;using SplitScreen;

public static class Snip {
    static readonly System.Text.StringBuilder log = new();
    static int failed;
    static void Check(bool ok, string what) { if (!ok) failed++; log.Append(ok ? "PASS " : "FAIL ").Append(what).Append('\n'); }

    public static IEnumerator Run() {
        if (Coop.Slots.Count != 2) { Harness.Reply("Needs exactly two players in the game, has " + Coop.Slots.Count); yield break; }
        var all = new (string, Func<IEnumerator>)[] {
            ("Vengeful Spirit", () => Spell("Vengeful Spirit", 1, false)), ("Shade Soul", () => Spell("Shade Soul", 2, false)), ("Flukenest", () => Spell("Flukenest", 1, true)),
            ("dive floor, bystander", Bystander), ("dive floor, two divers", TwoDivers), ("shade gate", ShadeGate), ("walking area", Walking),
            ("bridge lever", Lever), ("Godhome cage", Cage), ("Godhome boss door", Door), ("dark rooms", Light), ("sloping platform", Slope), ("platform that carries", Carried),
            ("Godhome fight", Fight), ("spell pickup, P1 on the bench", () => Pickup(1)), ("spell pickup, P2 on the bench", () => Pickup(0)),
            ("spell pickup, P2 by the bench", () => Pickup(0, false)), ("spell pickup, P1 by the bench", () => Pickup(1, false)),
            ("spell pickup, P1 down", () => PickupDown(1)), ("spell pickup, P2 down", () => PickupDown(0)), ("left behind the gate", LeftBehind),
            ("look-alikes of P1", () => Drown(0)), ("look-alikes of P2", () => Drown(1)), ("teleport P1", () => Teleport(0)), ("teleport P2", () => Teleport(1)),
            ("lifeblood seed, P2", () => Seed(1)), ("lifeblood seed, P1", () => Seed(0)), ("update notice", Notice), ("spikes again, P2", () => Spikes(1)), ("spikes again, P1", () => Spikes(0)), ("inventory", Inventory), ("death before the others are in", Early), ("safety net", Net), ("no pause over an inventory", NoPause),
            ("joining", Joining) };
        foreach (var (name, test) in all) {
            int before = Harness.Errors.Count;
            yield return Guard(name, test());
            foreach (var p in Harness.Pads) p.Set(0, 0, "");
            if (Harness.Errors.Count > before) Check(false, name + ": error in the game: " + Harness.Errors[before]);
        }
        Harness.Reply(log + (failed == 0 ? "ALL PASSED" : failed + " FAILED"));
    }

    /// One check that throws shouldn't end the others.
    static IEnumerator Guard(string name, IEnumerator e) {
        var stack = new Stack<IEnumerator>(); stack.Push(e);
        while (stack.Count > 0) {
            object cur = null; bool more;
            try { more = stack.Peek().MoveNext(); if (more) cur = stack.Peek().Current; }
            catch (Exception x) { Check(false, name + ": " + x.Message); yield break; }
            if (!more) stack.Pop();
            else if (cur is IEnumerator inner) stack.Push(inner);
            else yield return cur;
        }
    }

    // ---- helpers ---------------------------------------------------------------------------

    static WaitForSecondsRealtime Wait(float s) => new(s);
    static HeroController Hero(int i) => Coop.Slots[i].Hero;
    static Vector2 At(int i) => Hero(i).transform.position;

    static void Load(string scene, string gate) => GameManager.instance.BeginSceneTransition(new GameManager.SceneLoadInfo { SceneName = scene, EntryGateName = gate,
        HeroLeaveDirection = GatePosition.right, EntryDelay = 0, WaitForSceneTransitionCameraFade = true, Visualization = GameManager.SceneLoadVisualizations.Default });
    static IEnumerator Enter(string scene, string gate) {
        Load(scene, gate);
        float t = Time.realtimeSinceStartup; yield return Wait(1f);
        while (!(Coop.Playing && GameManager.instance.sceneName == scene && Coop.Slots.TrueForAll(s => s.Hero != null && s.State == Presence.Active && s.Hero.acceptingInput))) {
            if (Time.realtimeSinceStartup - t > 40f) throw new Exception("never arrived in " + scene);
            yield return null;
        }
        yield return Wait(1f);
    }
    /// Always from somewhere else, so that the room starts anew.
    static IEnumerator Go(string scene, string gate) { yield return Enter("Town", "left1"); if (scene != "Town") yield return Enter(scene, gate); }

    static void Stand(int i, float x, float y) {
        var floor = Physics2D.Raycast(new Vector2(x, y), Vector2.down, 30f, 1 << 8);
        Rules.Appear(Coop.Slots[i], new Vector2(x, floor.point.y + 1.5f));
    }
    static void ForAll(Action<PlayerData> what) { foreach (var s in Coop.Slots) Coop.As(s, () => what(PlayerData.instance)); }
    static T One<T>() where T : Object => Object.FindObjectsByType<T>(FindObjectsSortMode.None).First();
    static PlayMakerFSM Fsm(string name) => Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None).First(f => f.FsmName == name);
    static IEnumerator Tap(int i, string keys, float x = 0, float y = 0, float time = 0.1f) { Harness.Pads[i].Set(x, y, keys); yield return Wait(time); Harness.Pads[i].Set(0, 0, ""); }

    static void Hurt(Slot s, int hazard) => Coop.As(s, () => { var d = PlayerData.instance; d.isInvincible = false; d.equippedCharm_5 = false; s.Hero.cState.invulnerable = false; s.Hero.TakeDamage(s.Hero.gameObject, CollisionSide.bottom, 1, hazard); });
    static void Heal() { foreach (var s in Coop.Slots) Coop.As(s, () => s.Hero.MaxHealth()); }

    /// Falling into spikes over and over never takes anybody to somebody else.
    static IEnumerator Spikes(int i) {
        yield return Go("Town", "left1");
        Heal(); Stand(1 - i, 165f, 14f); Stand(i, 143f, 14f); yield return Wait(1.5f);
        var s = Coop.Slots[i]; float x = s.Hero.transform.position.x;
        for (int k = 0; k < 3; k++) {
            Coop.As(s, () => s.Hero.SetHazardRespawn(new Vector3(x, s.Hero.transform.position.y, 0), true));
            Hurt(s, 2); yield return Wait(3f);
            Check(Mathf.Abs(s.Hero.transform.position.x - x) < 3f, "P" + (i + 1) + " fall " + (k + 1) + " into spikes puts them back where they were (x " + s.Hero.transform.position.x.ToString("0") + ", was " + x.ToString("0") + ")");
        }
        // A place to come back to that has no floor any more: still not to the other player.
        Coop.As(s, () => s.Hero.SetHazardRespawn(new Vector3(x, 60f, 0), true));
        Hurt(s, 2); yield return Wait(3f);
        Check(Mathf.Abs(s.Hero.transform.position.x - x) < 3f, "P" + (i + 1) + " with nothing under the way back comes back where they stood (x " + s.Hero.transform.position.x.ToString("0") + ", was " + x.ToString("0") + ")");
        Heal();
    }

    /// Somebody else being hit doesn't close what one player has open.
    static IEnumerator Inventory() {
        yield return Go("Town", "left1");
        Heal(); Stand(0, 143f, 14f); Stand(1, 165f, 14f); yield return Wait(1.5f);
        FsmBool open = GameManager.instance.inventoryFSM.FsmVariables.FindFsmBool("Open");
        yield return Tap(0, "K"); yield return Wait(1.5f);
        Check(open.Value, "P1 opens the inventory");
        Hurt(Coop.Slots[1], 1); yield return Wait(1.5f);
        Check(open.Value, "and it stays open when P2 is hit");
        Hurt(Coop.Slots[0], 1); yield return Wait(2f);
        Check(!open.Value, "and closes when P1 is");
        Heal();
    }

    static IEnumerator Early() {
        yield return Go("Town", "left1");
        Heal(); Stand(0, 143f, 14f); yield return Wait(1.5f);
        var one = Coop.Slots[0]; var two = Coop.Slots[1];
        Rules.Hide(two); two.State = Presence.Following; two.Timer = -1f;
        Check(Rules.DiesAlone(one), "P1 going down before P2 is in doesn't count as everybody");
        Coop.As(one, () => PlayerData.instance.health = 1);
        Hurt(one, 1); yield return Wait(4f);
        Check(one.State == Presence.Dead && two.State == Presence.Active, "P1 lies there and P2 arrives (" + one.State + " " + two.State + ")");
        Rules.Appear(one, one.Safe); Heal();
    }

    /// Held by nothing, and pressing buttons.
    static IEnumerator Net() {
        yield return Go("Town", "left1");
        Heal(); Stand(0, 143f, 14f); Stand(1, 148f, 14f); yield return Wait(1f);
        var s = Coop.Slots[1]; int freed = SafetyNet.Freed;
        Coop.As(s, () => s.Hero.RelinquishControl());
        for (int k = 0; k < 55 && s.Hero.controlReqlinquished; k++) { yield return Tap(1, "A"); yield return Wait(0.9f); }
        Check(!s.Hero.controlReqlinquished && SafetyNet.Freed == freed + 1, "the safety net frees who is held by nothing (freed " + (SafetyNet.Freed - freed) + ")");
    }

    /// With the inventory or the map of one player open, another can't pause.
    static IEnumerator NoPause() {
        yield return Go("Town", "left1");
        Heal(); Stand(0, 143f, 14f); Stand(1, 165f, 14f); yield return Wait(1.5f);
        var gm = GameManager.instance;
        yield return Tap(1, "K"); yield return Wait(1.5f);
        var open = gm.inventoryFSM.FsmVariables.FindFsmBool("Open");
        Check(open.Value, "P2 opens the inventory");
        yield return Tap(0, "S"); yield return Wait(1f);
        Check(!gm.isPaused && open.Value, "P1 can't pause over it");
        yield return Tap(1, "K"); yield return Wait(1.5f);
        yield return Tap(0, "S"); yield return Wait(1f);
        Check(gm.isPaused, "and can once it is closed");
        yield return Tap(0, "S"); yield return Wait(1f);
    }

    // ---- spells ----------------------------------------------------------------------------

    /// Each casts in turn, facing away from the other: what flies goes where its caster looks.
    static IEnumerator Spell(string name, int level, bool flukes) {
        yield return Go("Town", "left1");
        ForAll(d => { d.fireballLevel = level; d.hasSpell = true; d.equippedCharm_11 = flukes; });
        Stand(0, 143f, 14f); Stand(1, 148f, 14f); yield return Wait(1f); // away from the doors
        Harness.Pads[0].Set(-1, 0, ""); Harness.Pads[1].Set(1, 0, ""); yield return Wait(0.3f);
        Harness.Pads[0].Set(0, 0, ""); Harness.Pads[1].Set(0, 0, ""); yield return Wait(1f);
        var wrong = new List<string>();
        foreach (int i in new[] { 0, 1, 0, 1, 1, 0 }) {
            Coop.As(Coop.Slots[i], () => PlayerData.instance.MPCharge = 99);
            bool right = Hero(i).cState.facingRight;
            yield return Tap(i, "L");
            float speed = 0, t = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t < 1f) {
                foreach (var b in Object.FindObjectsByType<Rigidbody2D>(FindObjectsSortMode.None))
                    if (speed == 0 && Mathf.Abs(b.linearVelocity.x) > 5 && (flukes ? b.name.StartsWith("Spell Fluke") : b.GetComponents<PlayMakerFSM>().Any(f => f.FsmName == "Fireball Control")))
                        speed = b.linearVelocity.x;
                yield return null;
            }
            if (speed == 0 || speed > 0 != right) wrong.Add("P" + (i + 1) + " faces " + (right ? "right" : "left") + ", " + (speed == 0 ? "nothing flew" : "went the other way"));
            yield return Wait(1.5f);
        }
        ForAll(d => d.equippedCharm_11 = false);
        Check(wrong.Count == 0, name + " goes where its caster looks, 6 casts" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong) : ""));
    }

    // ---- dive floors -----------------------------------------------------------------------

    static PlayMakerFSM floor;
    static IEnumerator DiveFloor() {
        yield return Go("Town", "left1");
        foreach (var p in SceneData.instance.persistentBoolItems) if (p.sceneName == "Waterways_05") p.activated = false;
        yield return Enter("Waterways_05", "right1");
        floor = Fsm("quake_floor");
        ForAll(d => { d.quakeLevel = 1; d.hasSpell = true; d.MPCharge = 99; });
    }
    static IEnumerator Watch(List<string> seen, float time, Func<string> what, Action also = null) {
        float t = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t < time) { var now = what(); if (seen.Count == 0 || seen[seen.Count - 1] != now) seen.Add(now); also?.Invoke(); yield return null; }
    }
    static string FloorState() => floor && floor.gameObject.activeInHierarchy ? floor.ActiveStateName : "gone";

    static IEnumerator Bystander() {
        yield return DiveFloor();
        Rules.Appear(Coop.Slots[1], new Vector2(104f, 7f)); yield return Wait(1.5f);
        var h = Hero(0); h.transform.position = new Vector3(112f, 22f, h.transform.position.z); yield return Wait(0.15f);
        yield return Tap(0, "L", 0, -1);
        float low = At(1).y; var seen = new List<string>();
        yield return Watch(seen, 3f, FloorState, () => low = Mathf.Min(low, At(1).y));
        Check(seen.All(s => s == "Solid") && low > 7f, "a floor someone stands on holds when another dives elsewhere (floor " + string.Join(" > ", seen) + ", lowest " + low.ToString("F1") + ")");
    }

    static IEnumerator TwoDivers() {
        var bad = new List<string>();
        foreach (float lead in new[] { 0f, 0.02f, 0.04f, 0.06f, 0.08f }) {
            yield return DiveFloor();
            var h = Hero(0); h.transform.position = new Vector3(104f, 12f, h.transform.position.z); h.rb2d.linearVelocity = Vector2.zero; yield return null;
            Harness.Pads[1].Set(0, -1, "L"); if (lead > 0) yield return Wait(lead);
            Harness.Pads[0].Set(0, -1, "L"); yield return Wait(0.1f);
            Harness.Pads[0].Set(0, 0, ""); Harness.Pads[1].Set(0, 0, "");
            var seen = new List<string>(); yield return Watch(seen, 2.5f, FloorState);
            if (!seen.Contains("Destroy") && !seen.Contains("gone")) bad.Add(lead + " s apart: " + string.Join(" > ", seen));
        }
        Check(bad.Count == 0, "a dive breaks the floor while another player dives elsewhere, 5 timings" + (bad.Count > 0 ? ": " + string.Join("; ", bad) : ""));
    }

    // ---- things in rooms -------------------------------------------------------------------

    static IEnumerator ShadeGate() {
        yield return Go("Fungus3_44", "right1");
        var gate = One<ShadowGateColliderControl>(); gate.unlocked = true;
        ForAll(d => { d.hasDash = d.canDash = d.hasShadowDash = d.canShadowDash = true; });
        var b = gate.disableCollider.bounds;
        var start = new Vector2(b.min.x - 2f, Physics2D.Raycast(new Vector2(b.min.x - 2f, b.min.y + 4f), Vector2.down, 12f, 1 << 8).point.y + 1.5f);
        for (int i = 0; i < 2; i++) {
            Rules.Appear(Coop.Slots[1 - i], new Vector2(start.x - 4f, start.y)); Rules.Appear(Coop.Slots[i], start); yield return Wait(1.5f);
            yield return Tap(i, "", 1, 0, 0.05f); yield return Tap(i, "D", 1, 0); Harness.Pads[i].Set(1, 0, ""); yield return Wait(0.35f); Harness.Pads[i].Set(0, 0, "");
            yield return Wait(0.5f);
            Check(At(i).x > b.max.x, "P" + (i + 1) + " shadow dashes through a shade gate (ended at x " + At(i).x.ToString("F1") + ", gate ends at " + b.max.x.ToString("F1") + ")");
            yield return Wait(1f);
        }
    }

    static IEnumerator Walking() {
        yield return Go("Town", "left1");
        var b = One<WalkArea>().GetComponent<Collider2D>().bounds;
        var inside = new Vector2(b.center.x, Physics2D.Raycast(new Vector2(b.center.x, b.max.y - 0.2f), Vector2.down, 30f, 1 << 8).point.y + 1.5f);
        var outside = new Vector2(b.max.x + 6f, inside.y);
        Rules.Appear(Coop.Slots[0], outside); Rules.Appear(Coop.Slots[1], outside); yield return Wait(1f);
        foreach (var (who, to, w1, w2, what) in new[] { (1, inside, false, true, "P2 goes in"), (0, inside, true, true, "P1 goes in too"), (1, outside, true, false, "P2 goes out") }) {
            Rules.Appear(Coop.Slots[who], to); yield return Wait(1f);
            Check(Hero(0).cState.inWalkZone == w1 && Hero(1).cState.inWalkZone == w2, "walking area, " + what + ": only those inside walk");
        }
    }

    // ---- cutscenes that hold one Knight ----------------------------------------------------

    static string Held() => string.Join(" ", Coop.Slots.Select(s => s.Hero.controlReqlinquished ? "held" : "free"));
    /// Player 2 set it off: only player 2 is ever held, and is let go again.
    static void OnlySecond(string what, List<string> seen) =>
        Check(seen.Contains("free held") && seen.All(s => s.StartsWith("free")) && seen.Last() == "free free", what + " holds the player who set it off, and only them (P1 P2: " + string.Join(" > ", seen) + ")");

    static IEnumerator Lever() {
        GameManager.instance.playerData.SetBool("cityBridge1", false);
        yield return Go("Fungus2_21", "right1");
        var lever = Object.FindObjectsByType<BridgeLever>(FindObjectsSortMode.None).First(l => l.playerDataBool == "cityBridge1"); var p = (Vector2)lever.transform.position;
        var y = Physics2D.Raycast(p + Vector2.up, Vector2.down, 10f, 1 << 8).point.y + 1.5f;
        Rules.Appear(Coop.Slots[0], new Vector2(p.x - 7f, y)); Rules.Appear(Coop.Slots[1], new Vector2(p.x - 1.6f, y)); yield return Wait(1f);
        yield return Tap(1, "", 1, 0, 0.05f); yield return Wait(0.1f); yield return Tap(1, "X", 0, 0, 0.15f);
        var seen = new List<string>(); yield return Watch(seen, 6f, Held);
        OnlySecond("bridge lever", seen);
    }

    // ---- things a player sets off ------------------------------------------------------------

    static IEnumerator Temple() {
        yield return Enter("Town", "left1"); // the room saves what has happened in it as it is left
        foreach (var p in SceneData.instance.persistentBoolItems) if (p.sceneName == "Crossroads_ShamanTemple") p.activated = false;
        ForAll(d => d.isInvincible = true);
        yield return Enter("Crossroads_ShamanTemple", "left1");
    }

    /// The other player sits on the bench while player i takes Vengeful Spirit: the scene is about player i, and
    /// the other one comes along past the gate that shuts the taker in.
    static IEnumerator Pickup(int i, bool sits = true) {
        ForAll(d => { d.fireballLevel = 0; d.hasSpell = false; d.shaman = 2; });
        yield return Temple();
        var at = (Vector2)Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None).First(f => f.FsmName == "Vengeful Spirit" && f.name == "Vengeful Spirit").transform.position;
        var bench = (Vector2)GameObject.Find("BoneBench").transform.position;
        Stand(1 - i, bench.x, bench.y + 1f); yield return Wait(1f); if (sits) yield return Tap(1 - i, "", 0, 1, 0.3f); yield return Wait(2f);
        var sat = At(1 - i);
        Hero(i).transform.position = new Vector3(at.x, at.y, Hero(i).transform.position.z);
        yield return Wait(16f);
        bool taken = Hero(i).controlReqlinquished && At(i).x > at.x + 10f, along = At(1 - i).x > Gate().position.x && Vector2.Distance(At(1 - i), sat) > 1f;
        yield return Tap(i, "A"); yield return Wait(5f); yield return Tap(i, "X"); yield return Wait(5f); // the message, then getting up
        Check(taken && along && !Hero(i).controlReqlinquished && Hero(i).renderer.enabled, "Vengeful Spirit is about P" + (i + 1) + " who takes it, and the " + (sits ? "sitting" : "standing") + " one comes along (taken " + taken + ", along " + along + ")");
        var from = At(1 - i); yield return Tap(1 - i, "", -1, 0, 0.5f); yield return Wait(0.5f);
        Check(At(1 - i).x < from.x - 1f && !Coop.Slots[1 - i].Hero.controlReqlinquished, "who " + (sits ? "came off the bench" : "was fetched from beside it") + " that way can walk (" + from + " to " + At(1 - i) + ")");
        ForAll(d => { d.isInvincible = false; d.atBench = false; });
    }

    static Transform Gate() => GameObject.Find("Bone Gate").transform;
    static bool Shut() => GameObject.Find("Bone Gate").GetComponent<Collider2D>() is { enabled: true };

    /// The other one is down when the spell is taken: their body comes along.
    static IEnumerator PickupDown(int i) {
        ForAll(d => { d.fireballLevel = 0; d.hasSpell = false; d.shaman = 2; d.isInvincible = false; });
        yield return Temple();
        var at = (Vector2)Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None).First(f => f.FsmName == "Vengeful Spirit" && f.name == "Vengeful Spirit").transform.position;
        Stand(1 - i, 30f, 10f); yield return Wait(1f);
        Coop.As(Coop.Slots[1 - i], () => Hero(1 - i).StartCoroutine(Rules.DieAlone(Coop.Slots[1 - i]))); yield return Wait(1f);
        Hero(i).transform.position = new Vector3(at.x, at.y, Hero(i).transform.position.z);
        yield return Wait(16f);
        Check(Coop.Slots[1 - i].State == Presence.Dead && At(1 - i).x > Gate().position.x, "P" + (2 - i) + ", down when the spell is taken, is taken along and stays down (" + Coop.Slots[1 - i].State + " " + At(1 - i) + ")");
        yield return Tap(i, "A"); yield return Wait(5f); yield return Tap(i, "X"); yield return Wait(5f);
        Rules.Appear(Coop.Slots[1 - i], Coop.Slots[1 - i].Safe);
        ForAll(d => d.isInvincible = false);
    }

    /// A save on which somebody has been left behind the gate, as earlier versions did.
    static IEnumerator LeftBehind() {
        ForAll(d => { d.fireballLevel = 0; d.hasSpell = false; d.shaman = 2; });
        yield return Temple();
        bool before = Shut();
        ForAll(d => { d.fireballLevel = 1; d.hasSpell = true; });
        yield return Temple(); yield return Wait(3f);
        Check(before && !Shut(), "the gate in the Ancestral Mound opens for who has the spell and is on the wrong side (shut without spell " + before + ", now " + Shut() + ")");
    }

    /// From the pause menu, opened by player i.
    static IEnumerator Teleport(int i) {
        yield return Go("Town", "left1");
        Stand(0, 143f, 14f); Stand(1, 165f, 14f); yield return Wait(1f);
        if (i == 0) { yield return Tap(0, "A"); yield return Wait(1.5f); } // so that the controller is player 1's
        var to = At(1 - i);
        yield return Tap(i, "S"); yield return Wait(1.5f);
        MenuButton("Cheats and Fixes"); yield return Wait(0.5f);
        MenuButton("Teleport " + Launch.Name(i) + " to " + Launch.Name(1 - i)); yield return Wait(2f);
        Check(!GameManager.instance.isPaused && Vector2.Distance(At(i), to) < 2f && Vector2.Distance(At(1 - i), to) < 1f, "P" + (i + 1) + " teleports to the other from the pause menu (" + At(i) + " to " + to + ")");
    }
    static void MenuButton(string text) => UIManager.instance.pauseMenuScreen.GetComponentsInChildren<Menu.Entry>(false)
        .First(e => e.GetComponentInChildren<UnityEngine.UI.Text>().text == text).Item(1);

    static int Ghosts() => Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None).Count(f => f.name.StartsWith("Knight Acid Death") || f.name.StartsWith("Knight Spike Death"));

    /// Player i falls into spikes and acid, and goes down. Their look-alikes don't stay.
    static IEnumerator Drown(int i) {
        yield return Go("Town", "left1");
        Stand(0, 143f, 14f); Stand(1, 148f, 14f); yield return Wait(1f);
        var s = Coop.Slots[i];
        foreach (var (hazard, what) in new[] { (2, "spikes"), (3, "acid"), (3, "acid") }) { // as TakeDamage counts them
            Coop.As(s, () => { var d = PlayerData.instance; d.isInvincible = false; d.health = 5; d.equippedCharm_5 = false; s.Hero.cState.invulnerable = false; s.Hero.SetHazardRespawn(s.Hero.transform.position, true);
                s.Hero.TakeDamage(s.Hero.gameObject, CollisionSide.bottom, 1, hazard); });
            yield return Wait(0.2f);
            Check(Ghosts() == 1, "P" + (i + 1) + " falls into " + what + ": one look-alike (" + Ghosts() + ")");
            yield return Wait(4f);
        }
        Check(Ghosts() == 0, "and none is left afterwards (" + Ghosts() + ")");
        Coop.As(s, () => s.Hero.StartCoroutine(Rules.DieAlone(s))); yield return Wait(3f);
        Check(Ghosts() == 0, "nor after going down (" + Ghosts() + ")");
        Rules.Appear(s, s.Safe);
    }

    static IEnumerator Strike(int i, ScuttlerControl seed) {
        for (int k = 0; k < 8 && seed.alive; k++) {
            var to = Hero(i).transform.position + new Vector3(Hero(i).cState.facingRight ? 1.5f : -1.5f, 0, 0);
            seed.transform.position = to; yield return Tap(i, "X"); seed.transform.position = to; if (seed.alive) yield return Wait(0.4f);
        }
    }
    static string Blue() => string.Join(" ", Coop.Slots.Select(s => s.HealthBlue));

    /// Whoever strikes a lifeblood seed gets its mask, also if the room is left before it has arrived.
    static IEnumerator Seed(int i) {
        foreach (bool leave in new[] { false, true }) {
            yield return Temple();
            var c = (Vector2)One<HealthCocoon>().transform.position;
            Stand(1 - i, c.x - 8f, c.y);
            for (int k = 0; k < 6 && Object.FindObjectsByType<ScuttlerControl>(FindObjectsSortMode.None).Length == 0; k++) {
                Hero(i).transform.position = new Vector3(c.x - 1.3f, c.y, Hero(i).transform.position.z); Hero(i).rb2d.linearVelocity = Vector2.zero; Hero(i).FaceRight();
                yield return Tap(i, "X"); yield return Wait(0.6f);
            }
            yield return Wait(1.5f);
            var seed = Object.FindObjectsByType<ScuttlerControl>(FindObjectsSortMode.None).First(x => x.healthScuttler);
            // A cocoon lets out two, and one swing can catch both. An enemy could knock the new mask off again.
            foreach (var other in Object.FindObjectsByType<ScuttlerControl>(FindObjectsSortMode.None)) if (other != seed) other.gameObject.SetActive(false);
            foreach (var enemy in Object.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) enemy.gameObject.SetActive(false);
            ForAll(d => d.healthBlue = 0); // no old mask that could be lost in between
            var before = Coop.Slots.Select(s => s.HealthBlue).ToArray();
            yield return Strike(i, seed);
            if (leave) yield return Enter("Town", "left1");
            yield return Wait(2f);
            var got = Coop.Slots.Select((s, n) => s.HealthBlue - before[n]).ToArray();
            Check(!seed || !seed.alive ? got[i] == 1 && got[1 - i] == 0 : false, "a lifeblood seed struck by P" + (i + 1) + (leave ? " who leaves at once" : "") + " is theirs (masks P1 P2: " + Blue() + ")");
        }
        ForAll(d => d.isInvincible = false);
    }

    static void Tier(int n, bool canUnlock, bool unlocked, bool completed) =>
        GameManager.instance.playerData.SetVariable("bossDoorStateTier" + n, new BossSequenceDoor.Completion { canUnlock = canUnlock, unlocked = unlocked, completed = completed });

    static IEnumerator Cage() {
        for (int n = 1; n <= 3; n++) Tier(n, true, true, true);
        GameManager.instance.playerData.SetBool("bossDoorCageUnlocked", false);
        yield return Go("GG_Atrium", "Door_Workshop");
        Stand(1, 142f, 37f);
        var seen = new List<string>(); yield return Watch(seen, 9f, Held);
        OnlySecond("Godhome's cage", seen);
    }

    static IEnumerator Door() {
        Tier(1, true, false, false); Tier(2, true, true, false); // the second is where the players arrive
        GameManager.instance.playerData.SetBool("bossDoorCageUnlocked", true);
        yield return Go("GG_Atrium", "Door_Workshop");
        Stand(1, 98.3f, 38f);
        var seen = new List<string>(); yield return Watch(seen, 9f, Held);
        OnlySecond("a Godhome boss door", seen);
    }

    // ---- what a room only tells player 1 ---------------------------------------------------

    static IEnumerator Light() {
        PlayerData.instance.hasLantern = true;
        foreach (var (scene, gate) in new[] { ("Mines_29", "left1"), ("Fungus3_44", "right1") }) {
            yield return Go(scene, gate);
            bool dark = GameManager.instance.sm.darknessLevel > 0;
            Check(Hero(0).heroLight.color == Hero(1).heroLight.color && (!dark || Hero(1).wieldingLantern), scene + ": player 2 has the same light" + (dark ? " and the lantern" : ""));
        }
    }

    /// The room has two; always the same one.
    static SlopePlat Platform() => Object.FindObjectsByType<SlopePlat>(FindObjectsSortMode.None).OrderByDescending(p => p.transform.position.x).First();

    static IEnumerator Slope() {
        yield return Go("Crossroads_49", "right1");
        var slope = Platform(); var c = slope.GetComponentInChildren<Collider2D>();
        var bad = new List<string>();
        foreach (var (who, x) in new[] { (1, c.bounds.center.x + 0.2f), (1, c.bounds.center.x - 0.4f), (0, c.bounds.center.x + 0.2f), (0, c.bounds.center.x - 0.4f) }) {
            Rules.Appear(Coop.Slots[1 - who], new Vector2(c.bounds.center.x - 4f, c.bounds.max.y + 1.5f));
            Rules.Appear(Coop.Slots[who], new Vector2(x, c.bounds.max.y + 1.6f)); yield return Wait(1.5f);
            float want = Mathf.Lerp(slope.platYLeft, slope.platYRight, Mathf.InverseLerp(slope.heroXLeft, slope.heroXRight, At(who).x));
            float got = slope.transform.localPosition.y;
            if (!Hero(who).col2d.IsTouching(c) || Mathf.Abs(got - want) > 0.05f) bad.Add("P" + (who + 1) + " at x " + At(who).x.ToString("F1") + ": height " + got.ToString("F2") + ", not " + want.ToString("F2"));
        }
        Check(bad.Count == 0, "a sloping platform goes by who stands on it" + (bad.Count > 0 ? ": " + string.Join("; ", bad) : ""));
    }

    /// Player 2 stands on a platform that carries, and either of them leaves.
    static IEnumerator Carried() {
        foreach (int leaver in new[] { 0, 1 }) {
            yield return Go("Crossroads_49", "right1");
            var c = Platform().GetComponentInChildren<Collider2D>();
            Rules.Appear(Coop.Slots[0], new Vector2(c.bounds.center.x - 4f, c.bounds.max.y + 1.5f));
            Rules.Appear(Coop.Slots[1], new Vector2(c.bounds.center.x - 0.2f, c.bounds.max.y + 1.6f)); yield return Wait(1.5f);
            Coop.As(Coop.Slots[leaver], () => Load("Town", "left1")); yield return Wait(8f);
            bool ok = Coop.Slots.Count == 2 && Coop.Slots.All(s => s.Hero != null) && Coop.Playing;
            Check(ok, "both Knights get to the next room when player " + (leaver + 1) + " leaves while player 2 is on a platform");
            if (!ok) throw new Exception("a Knight is gone, start the game anew");
        }
    }

    static IEnumerator Fight() {
        yield return Go("GG_Workshop", "left1");
        // As if the fight had been chosen at a statue, so that there is a way back.
        var door = Object.FindObjectsByType<TransitionPoint>(FindObjectsSortMode.None).First(t => t.name.StartsWith("door_dreamReturnGG")).name;
        PlayerData.instance.dreamReturnScene = "GG_Workshop"; PlayerData.instance.bossReturnEntryGate = door;
        Load("GG_Vengefly", "door_dreamEnter");
        yield return Wait(8f);
        // The boss out of the way, so that only the hit given here counts.
        foreach (var e in Object.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) e.gameObject.SetActive(false);
        yield return Wait(3f);
        var two = Coop.Slots[1]; BossSequenceController.KnightDamaged = false; int was = two.Health;
        two.Hero.damageMode = DamageMode.FULL_DAMAGE; two.Hero.cState.invulnerable = false;
        Coop.As(two, () => { PlayerData.instance.isInvincible = false; two.Hero.TakeDamage(two.Hero.gameObject, CollisionSide.left, 1, 1); });
        Check(two.Health < was && BossSequenceController.KnightDamaged, "a hit on player 2 counts against a fight without hits");
        yield return Wait(2f);
        ForAll(d => d.health = 2);
        BossSceneController.Instance.DreamReturnEvent = "DREAM RETURN"; // as choosing the fight at a statue does
        BossSceneController.Instance.DoDreamReturn(); // what the end of a fight does
        float t = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t < 30f && !(GameManager.instance.sceneName == "GG_Workshop" && FSMUtility.LocateFSM(Hero(0).gameObject, "Dream Return").ActiveStateName == "Ready")) yield return null;
        yield return Tap(0, "A", 0, 0, 0.2f); yield return Wait(6f); // player 1 gets up
        Check(GameManager.instance.sceneName == "GG_Workshop" && Coop.Slots.TrueForAll(s => s.State == Presence.Active && s.Hero.acceptingInput), "both are back and in control after a fight");
        Check(Coop.Slots.All(s => s.Health == PlayerData.instance.maxHealth), "the heal after a fight reaches both (masks " + string.Join("/", Coop.Slots.Select(s => s.Health)) + ")");
    }

    // ---- the mod itself --------------------------------------------------------------------

    static IEnumerator Notice() {
        var was = SplitScreen.Update.Newer;
        SplitScreen.Update.Newer = null;
        yield return SplitScreen.Update.Check(new Version("999.0"));
        Check(SplitScreen.Update.Newer == null, "no update notice when this version is ahead of GitHub's");
        yield return SplitScreen.Update.Check(new Version("0.0.1"));
        Check(SplitScreen.Update.Newer != null, "update notice for an old version (GitHub has " + SplitScreen.Update.Newer + ")");
        SplitScreen.Update.Newer = was;
    }

    static IEnumerator Joining() {
        yield return Go("Town", "left1");
        while (Harness.Pads.Count < 4) Harness.AddPad();
        yield return Wait(1f);
        var gm = GameManager.instance;
        foreach (var (pad, hold) in new[] { (2, 0.2f), (3, 1.5f) }) {
            yield return Tap(pad, "S", 0, 0, hold); yield return Wait(5f);
            Check(Coop.Slots.Count == pad + 1 && !gm.isPaused, "joining with Start held " + hold + " s doesn't pause");
        }
        yield return Tap(2, "S", 0, 0, 0.2f); yield return Wait(1f);
        bool paused = gm.isPaused;
        yield return Tap(2, "S", 0, 0, 0.2f); yield return Wait(1f);
        Check(paused && !gm.isPaused, "a player who has joined can still pause and go on");
    }
}
