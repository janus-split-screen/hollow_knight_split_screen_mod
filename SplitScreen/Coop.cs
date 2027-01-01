using System;
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using HutongGames.PlayMaker;
using InControl;
using UnityEngine;
using UnityEngine.SceneManagement;
using UScene = UnityEngine.SceneManagement.SceneManager;

namespace SplitScreen;

public enum Presence {
    Active,    // being played
    Dead,      // waiting to respawn
    Waiting,   // at an exit, until everybody has arrived
    Following  // hidden and glued to player 1 (transitions, cutscenes, joining)
}

/// The fields of the shared save data that belong to one Knight.
public struct Vitals {
    public int Health, HealthBlue, Mp, MpReserve, BlockerHits, PrevHealth;
    public bool DamagedBlue, Invincible, DisablePause, AtBench, HazardRight;
    public Vector3 Hazard;

    public static Vitals Read(PlayerData d) => new() {
        Health = d.health, HealthBlue = d.healthBlue, Mp = d.MPCharge, MpReserve = d.MPReserve, BlockerHits = d.blockerHits, PrevHealth = d.prevHealth,
        DamagedBlue = d.damagedBlue, Invincible = d.isInvincible, DisablePause = d.disablePause, AtBench = d.atBench,
        Hazard = d.hazardRespawnLocation, HazardRight = d.hazardRespawnFacingRight };

    public void Write(PlayerData d) {
        d.health = Health; d.healthBlue = HealthBlue; d.MPCharge = Mp; d.MPReserve = MpReserve; d.blockerHits = BlockerHits; d.prevHealth = PrevHealth;
        d.damagedBlue = DamagedBlue; d.isInvincible = Invincible; d.disablePause = DisablePause; d.atBench = AtBench;
        d.hazardRespawnLocation = Hazard; d.hazardRespawnFacingRight = HazardRight;
    }
}

public class Slot {
    public int Index; // position in Coop.Slots
    public int Id;    // which player this is: keeps their number and colour when somebody else leaves
    public InputDevice Pad;
    public bool PadLost, Joining; // Joining: still holding the button they came in with
    public HeroActions Actions;
    public HeroController Hero;
    public Presence State;
    public float Timer;
    public float Help; public Slot Helper; public bool Helping, Sunk; // being revived: how far, and by whom
    public bool Stood = true;              // on firm ground since they last came back from spikes or acid
    public float Back = 1f;                // how much health they get up with
    public Vitals? Before;                 // how they were when they left
    public bool Fallen;                    // was down when they left, or when everybody changed rooms
    public bool Brought; public float Rest, Rest2; // a body from another room, how long until it would get up, and how long laying it down takes
    public float Stuck; public bool Carried; public Vector2 Was;
    public Exit Exit;
    public Vector2 Safe; public bool HasSafe;
    public object Talker; // the scene object that has taken control of this Knight (bench, dialogue)
    // Saved while somebody else is the current player.
    public Vitals Vitals;
    public GameObject GlobalHero, GlobalAcid;
    public PlayMakerFSM Orb, Vessels; // their soul display
    public GameObject Shell;          // and the state of their Baldur Shell
    public int Health => Coop.Cur == Index ? PlayerData.instance.health : Vitals.Health;
    public int HealthBlue => Coop.Cur == Index ? PlayerData.instance.healthBlue : Vitals.HealthBlue;
    public int Mp => Coop.Cur == Index ? PlayerData.instance.MPCharge : Vitals.Mp;

    // Owned by Views.
    public Vector2 Focus, Cam, Vel, View, Lag, LagVel, Step, Site, Aim;
    public Vector2 Steady, Ease, EaseVel;   // where they count as being, and what is left of the glide to new camera rules
    public float Height, Climbing;
    public float Look, Looked, Ahead, Ruled;
    public Vector4? Rules;
    public float Deaf; // how much farther away than they are everything sounds, while they aren't playing
    public Vector2 Heard; // the middle of what they last saw while they were
    public int Mask, Group;
    public bool HasAim;
    public float Weight = 1f, Outside;
    public Vector3 Hazard => Index == Coop.Cur ? PlayerData.instance.hazardRespawnLocation : Vitals.Hazard;
    public Renderer[] Rim; // the darkness around their Knight
    public readonly List<CameraLockArea> Locks = new();

    public bool InPlay => State == Presence.Active || State == Presence.Dead;
    public bool Alive => State == Presence.Active && Hero != null;
}

/// Owns the player slots and the "context": which Knight the rest of the game sees through
/// HeroController.instance, the input actions, the save data and PlayMaker's global variables.
public static class Coop {
    public const int Max = 4;
    public static readonly List<Slot> Slots = new() { new Slot() };
    public static bool Joined => Slots.Count > 1;
    public static int Cur { get; private set; }
    public static Slot Current => Slots[Cur];
    public static Slot Pending; // joining: their Knight is being loaded
    public static Slot Pauser; // who has opened the pause menu

    /// How players who have left were doing. Forgotten when somebody rests.
    public static readonly Dictionary<int, Vitals> Left = new();

    private static GameManager gm => GameManager.UnsafeInstance;
    private static FsmGameObject globalHero, globalAcid, globalShell;
    private static GameCameras cams;

    // ---- context -------------------------------------------------------------------------

    public static void Use(int i) {
        if (i == Cur || i < 0 || i >= Slots.Count) return;
        if (gm == null || gm.inputHandler == null) return; // going back to the title
        var d = PlayerData.instance; var ih = gm.inputHandler;
        globalHero ??= FsmVariables.GlobalVariables.FindFsmGameObject("Hero");
        globalAcid ??= FsmVariables.GlobalVariables.FindFsmGameObject("Acid Armour");
        var a = Slots[Cur]; var b = Slots[i];
        a.Vitals = Vitals.Read(d);
        a.Actions = ih.inputActions; // the game replaces player 1's set now and then
        a.GlobalHero = globalHero.Value; a.GlobalAcid = globalAcid.Value;
        b.Vitals.Write(d);
        ih.inputActions = b.Actions;
        globalHero.Value = b.Hero != null ? b.Hero.gameObject : b.GlobalHero; globalAcid.Value = b.GlobalAcid;
        HeroController._instance = b.Hero;
        if (b.Hero != null) gm.hero_ctrl = b.Hero;
        var shown = b.Orb != null ? b : Slots[0];
        if (shown.Orb != null && cams != null) { gm.soulOrb_fsm = cams.soulOrbFSM = shown.Orb; gm.soulVessel_fsm = cams.soulVesselFSM = shown.Vessels; globalShell.Value = shown.Shell; }
        Cur = i;
    }

    public static void As(Slot s, Action what) {
        int was = Cur;
        Use(s.Index);
        try { what(); } finally { Use(was); }
    }

    /// Runs a coroutine of somebody's Knight in their context.
    public static IEnumerator Wrap(Slot s, IEnumerator e) {
        while (true) {
            if (!Slots.Contains(s)) yield break;
            int was = Cur, sender = Routing.Sender;
            bool more;
            Use(s.Index); Routing.Sender = s.Index;
            try { more = e.MoveNext(); } finally { Routing.Sender = sender; Use(was); }
            if (!more) yield break;
            yield return e.Current;
        }
    }

    public static Slot Of(HeroController h) { foreach (var s in Slots) if (s.Hero == h && h != null) return s; return null; }

    /// Whose Knight this object is part of, or null. Knights can be parented to moving platforms, so walk up.
    public static Slot Of(Transform t) {
        for (; t != null; t = t.parent) foreach (var s in Slots) if (s.Hero != null && (object) s.Hero.transform == t) return s;
        return null;
    }

    public static Slot ById(int id) { foreach (var s in Slots) if (s.Id == id) return s; return null; }

    /// The nearest player who is playing; "keep" gets a head start so targets don't flicker.
    public static Slot Nearest(Vector2 at, Slot keep = null, float head = 0f) {
        Slot best = null; float d = float.MaxValue;
        foreach (var s in Slots) {
            if (!s.Alive) continue;
            float x = Vector2.Distance(at, s.Hero.transform.position) - (s == keep ? head : 0f);
            if (x < d) { d = x; best = s; }
        }
        return best ?? Slots[0];
    }

    // ---- joining and leaving ---------------------------------------------------------------

    public static bool Playing => gm != null && gm.gameState == GameState.PLAYING && !gm.IsInSceneTransition && HeroController.UnsafeInstance != null && gm.IsGameplayScene();

    public static bool Join(InputDevice pad) {
        var hero = HeroController.UnsafeInstance;
        if (Pending != null || Slots.Count >= Max || hero == null) return false;
        if (!Joined) {
            // Player 1 may be sitting on a bench. Otherwise wait until nothing is going on.
            if (hero.controlReqlinquished && !PlayerData.instance.atBench || hero.cState.dead || hero.cState.hazardDeath || hero.cState.transitioning) return false;
            Slots[0].Talker = hero.controlReqlinquished ? Routing.BenchOf(hero) : null;
        }
        if (!Joined) { cams = GameCameras.instance; Slots[0].Orb = cams.soulOrbFSM; Slots[0].Vessels = cams.soulVesselFSM;
            globalShell = FsmVariables.GlobalVariables.FindFsmGameObject("Blocker HUD"); Slots[0].Shell = globalShell.Value; }
        if (!Joined) { Slots[0].Hero = HeroController.UnsafeInstance; Slots[0].State = Presence.Active; Slots[0].Safe = Slots[0].Hero.transform.position; Slots[0].HasSafe = true; Views.Reset(); }
        int id = 1;
        while (ById(id) != null) id++;
        Pending = new Slot { Id = id, Pad = pad, State = Presence.Following };
        EarlyDriver.Instance.StartCoroutine(Load(Pending));
        return true;
    }

    private static IEnumerator Load(Slot s) {
        void Loaded(Scene scene, LoadSceneMode mode) {
            if (scene.name != "Knight_Pickup") return;
            UScene.sceneLoaded -= Loaded;
            Use(0);
            if (s.Hero == null) return;
            s.Hero.transform.position = Slots[0].Hero.transform.position; // its Start stores where it is as safe ground
            s.Hero.gameObject.name = "Knight"; // FSMs look it up by name
        }
        UScene.sceneLoaded += Loaded;
        yield return UScene.LoadSceneAsync("Knight_Pickup", LoadSceneMode.Additive);
        if (Pending != s || s.Hero == null) { UScene.sceneLoaded -= Loaded; Plugin.Log.LogError("Could not load a Knight"); Pending = null; yield break; }
        Pending = null;
        UScene.UnloadSceneAsync("Knight_Pickup");
        Views.StartAt(s, Slots[0]);
        yield return null; yield return null; // Start
        if (!Slots.Contains(s)) yield break;
        // Starting up, a Knight heals itself.
        if (s.Before is { } was) As(s, () => { var d = PlayerData.instance; d.health = was.Health; d.healthBlue = was.HealthBlue; d.damagedBlue = was.DamagedBlue; d.MPCharge = was.Mp; d.MPReserve = was.MpReserve; d.blockerHits = was.BlockerHits; });
        Routing.Tell(s);
        Rules.Hide(s);
        Plugin.Log.LogInfo($"Player {s.Id + 1} joined on {s.Pad?.Name ?? "no controller"}");
    }

    /// Called from HeroController.Awake of a Knight that is being loaded: from here on it is the current one.
    public static void Arrive(HeroController hero) {
        var s = Pending;
        s.Hero = hero;
        s.Index = Slots.Count;
        s.Vitals = Cur == 0 ? Vitals.Read(PlayerData.instance) : Slots[0].Vitals;
        s.Vitals.Health = PlayerData.instance.CurrentMaxHealth; s.Vitals.BlockerHits = 4;
        s.Vitals.Mp = s.Vitals.MpReserve = s.Vitals.HealthBlue = 0; s.Vitals.DamagedBlue = false;
        if (Left.TryGetValue(s.Id, out var v)) { // back again: as they were
            s.Vitals.Health = Mathf.Min(v.Health, s.Vitals.Health); s.Vitals.HealthBlue = v.HealthBlue; s.Vitals.DamagedBlue = v.DamagedBlue;
            s.Vitals.Mp = Mathf.Min(v.Mp, PlayerData.instance.maxMP); s.Vitals.MpReserve = v.MpReserve; s.Vitals.BlockerHits = v.BlockerHits;
            s.Before = s.Vitals;
            if (v.Health <= 0) { s.Fallen = true; s.Back = 0f; }
        }
        s.Vitals.PrevHealth = s.Vitals.Health;
        s.Vitals.AtBench = s.Vitals.Invincible = s.Vitals.DisablePause = false;
        s.Actions = Controls.Build(s.Pad);
        s.Joining = true;
        Slots.Add(s);
        Routing.Adopt(hero);
        Use(s.Index);
        HeroController._instance = null; // or it would think it's a duplicate
    }

    public static void Leave(Slot s) {
        if (s.Index == 0 || !Slots.Contains(s)) return;
        Use(0);
        Left[s.Id] = s.Vitals;
        s.State = Presence.Following;
        Routing.Forget(s);
        Slots.Remove(s);
        for (int i = 0; i < Slots.Count; i++) Slots[i].Index = i;
        if (s.Hero != null) UnityEngine.Object.Destroy(s.Hero.gameObject);
        s.Actions?.Destroy();
        Plugin.Log.LogInfo($"Player {s.Id + 1} left");
        if (!Joined) {
            // A lone player can't wait for anybody.
            if (Slots[0].State == Presence.Waiting) EarlyDriver.Instance.StartCoroutine(GoOn());
            else if (Slots[0].State != Presence.Active) Rules.Appear(Slots[0], Slots[0].Safe);
            Controls.Release(); Views.Reset();
        } else if (!Slots.Exists(t => t.State == Presence.Active || t.State == Presence.Waiting)) {
            var t = Slots.Find(x => x.State == Presence.Dead);
            if (t != null) Rules.Appear(t, t.Safe);
        }
    }

    /// Whoever is left at an exit goes through it, but not behind the pause menu in which the other one was removed.
    private static IEnumerator GoOn() {
        while (gm != null && gm.gameState != GameState.PLAYING && gm.gameState != GameState.MAIN_MENU) yield return null;
        if (Joined || Slots[0].State != Presence.Waiting) yield break;
        if (Playing) Rules.CheckExits(); else Slots[0].State = Presence.Active;
    }

    public static void LeaveAll() {
        while (Joined) Leave(Slots[Slots.Count - 1]);
        Slots[0].Hero = null; Slots[0].State = Presence.Active; Slots[0].Talker = null;
    }

    /// On the way to the title screen the game destroys its own Knight and everything a Knight needs. The others go
    /// first: they would run on without it until the title screen is there.
    [HarmonyLib.HarmonyPatch(typeof(QuitToMenu), "Start")]
    private static class QuitPatch { private static void Prefix() => LeaveAll(); }
    // ---- every frame -----------------------------------------------------------------------

    public static void Tick() {
        if (gm == null) return;
        Views.GiveBack();
        if (gm.gameState == GameState.MAIN_MENU) Left.Clear();
        if (Cur != 0) Use(0); // only after an exception
        Routing.Sender = -1;
        if (!Joined) return;
        if (gm.gameState == GameState.MAIN_MENU || Slots[0].Hero == null && HeroController.UnsafeInstance == null) { LeaveAll(); return; }
        if (Slots[0].Hero == null) Slots[0].Hero = HeroController.UnsafeInstance;
        Rules.Tick();
    }

}

public enum Tint { White, Red, Orange, Gold, Lime, Green, Teal, Blue, Purple, Pink, Grey }

/// Player colours. The sprite's own colour is used by the game (invulnerability pulse), so the
/// tint is multiplied in right before drawing and taken out afterwards.
public static class Look {
    private static readonly Color[] colours = { Color.white, new(1f, 0.55f, 0.5f), new(1f, 0.7f, 0.42f), new(1f, 0.85f, 0.4f), new(0.8f, 0.95f, 0.4f), new(0.5f, 1f, 0.6f), new(0.4f, 0.95f, 0.88f), new(0.5f, 0.7f, 1f), new(0.74f, 0.58f, 1f), new(1f, 0.6f, 0.92f), new(0.55f, 0.55f, 0.58f) };
    private static readonly Dictionary<tk2dSprite, Color> own = new();

    /// For the Knight, their texts and their display.
    public static Color Of(int id) => colours[(int) Plugin.Tints[id].Value];

    public static void Paint() {
        foreach (var s in Coop.Slots) if (s.Hero != null && s.Hero.TryGetComponent<tk2dSprite>(out var sprite)) Paint(sprite, s);
        for (int i = doubles.Count - 1; i >= 0; i--) {
            var d = doubles[i];
            if (d.Sprite == null) { doubles.RemoveAt(i); continue; }
            if (!d.Sprite.gameObject.activeInHierarchy) { d.Slot = null; continue; }
            if (d.Slot == null || !Coop.Slots.Contains(d.Slot)) {
                var t = d.Sprite.transform;
                d.Slot = Coop.Of(t) ?? Routing.OwnerOf(t) ?? Coop.Slots.Find(Routing.Pinned) ?? Routing.Talking ?? Coop.Nearest(t.position);
            }
            if (d.Slot != null) Paint(d.Sprite, d.Slot);
        }
    }

    private static void Paint(tk2dSprite sprite, Slot s) {
        if (Plugin.Tints[s.Id].Value == Tint.White || own.ContainsKey(sprite)) return;
        own[sprite] = sprite.color;
        sprite.color *= Of(s.Id);
    }

    public static void Restore() {
        foreach (var p in own) if (p.Key != null) p.Key.color = p.Value;
        own.Clear();
    }

    /// Now and then the game hides the Knight and shows another object that looks like them, as when they fall into spikes.
    private class Double { public tk2dSprite Sprite; public Slot Slot; }
    private static readonly List<Double> doubles = new();

    [HarmonyLib.HarmonyPatch(typeof(tk2dSprite), "Awake")]
    private static class DoublePatch {
        private static void Postfix(tk2dSprite __instance) {
            if (__instance.Collection == null || !__instance.Collection.name.StartsWith("Knight") || !Knight(__instance.name)) return;
            doubles.Add(new Double { Sprite = __instance });
        }
    }
    /// Dashes, slashes and the like are in the same collections, and so is somebody who only pretends to be a Knight.
    private static bool Knight(string name) {
        foreach (var n in doublesOf) if (name.StartsWith(n)) return true;
        return false;
    }
    private static readonly string[] doublesOf = { "Knight Spike Death", "Knight Acid Death", "Hero Death", "Knight Dream Arrival", "Knight Cutscene", "Knight Lift" };
}
