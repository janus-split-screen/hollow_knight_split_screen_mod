using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace SplitScreen;

/// A player's health and soul display. Player 1 has the game's own; the others get a working copy of
/// it in another corner. Routing runs the copy in its player's context, so the game animates it by itself.
public class Panel {
    private static readonly List<Panel> all = new();

    private Slot slot;
    private GameObject mount; // null for the game's own
    public GameObject root;
    public PlayMakerFSM slide, orb, vessels;
    public readonly List<(PlayMakerFSM Fsm, int Number)> masks = new();
    private tk2dSprite frame; private Renderer bowl, liquid; private MaterialPropertyBlock block;
    private float offset, born, orbWrong; private readonly Dictionary<PlayMakerFSM, float> wrong = new();

    public static Slot OwnerOf(Transform t) {
        foreach (var p in all) if (p.mount != null && t.IsChildOf(p.mount.transform)) return p.slot;
        return null;
    }
    public static Panel Of(Slot s) { foreach (var p in all) if (p.slot == s && p.root != null) return p; return null; }

    /// The middle of somebody's soul vessel on the screen, for OnGUI.
    public static bool Vessel(Slot s, out Vector2 at) {
        at = default;
        var p = Of(s); var cam = GameCameras.instance.hudCamera;
        if (p == null || p.bowl == null || cam == null) return false;
        var v = cam.WorldToScreenPoint(p.bowl.bounds.center);
        at = new Vector2(v.x, Screen.height - v.y);
        return true;
    }

    private static PlayMakerFSM Find(Component c, string name) => c.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == name);

    private Panel(Slot s, GameObject hud, GameObject holder) {
        slot = s; root = hud; mount = holder; born = Time.time;
        var o = hud.transform.Find("Soul Orb");
        slide = Find(hud.transform, "Slide Out"); orb = Find(o, "Soul Orb Control"); vessels = Find(o.Find("Vessels"), "Update Vessels");
        frame = o.Find("HUD_frame").GetComponent<tk2dSprite>();
        bowl = o.Find("SoulOrb_fill/mask").GetComponent<Renderer>(); liquid = o.Find("SoulOrb_fill/Liquid").GetComponent<Renderer>();
        foreach (Transform t in hud.transform.Find("Health"))
            if (t.name.StartsWith("Health ") && int.TryParse(t.name.Substring(7), out int n) && Find(t, "health_display") is { } f) masks.Add((f, n));
        all.Add(this);
    }

    private static void Create(Slot s, GameObject hud) {
        var outer = hud.transform.parent;
        var holder = new GameObject("Player Hud " + (s.Id + 1)) { layer = hud.layer };
        holder.SetActive(false);
        bool right = s.Id != 2, bottom = s.Id != 1; // 2: top right, 3: bottom left, 4: bottom right
        float middle = hud.transform.Find("Soul Orb/SoulOrb_fill/mask").GetComponent<Renderer>().bounds.center.y;
        holder.transform.SetParent(outer, false);
        holder.transform.localScale = new Vector3(right ? -1f : 1f, 1f, 1f);
        holder.transform.position = new Vector3(right ? -outer.position.x : outer.position.x, outer.position.y - (bottom ? 2f * middle : 0f), outer.position.z);
        var copy = Object.Instantiate(hud, holder.transform, false);
        copy.name = "Hud Canvas";
        // Geo and the rest are shared, and only one may call itself the HUD.
        if (copy.transform.Find("Geo Counter") is { } geo) Object.DestroyImmediate(geo.gameObject);
        var extras = copy.transform.Find("Extras");
        for (int i = extras.childCount - 1; i >= 0; i--) if (extras.GetChild(i).name != "Blocker HUD Icon") Object.DestroyImmediate(extras.GetChild(i).gameObject);
        var shell = extras.Find("Blocker HUD Icon");
        if (bottom && shell != null) shell.localPosition = new Vector3(shell.localPosition.x, 1.9f, shell.localPosition.z); // no room below
        foreach (var f in copy.GetComponentsInChildren<PlayMakerFSM>(true)) {
            if (f.FsmName == "Globalise") Object.DestroyImmediate(f);
            else if (f.FsmName == "blue_health_display" && f.name != "Joni Health") Object.DestroyImmediate(f.gameObject);
        }
        foreach (var t in copy.GetComponentsInChildren<iTween>(true)) Object.DestroyImmediate(t);
        var p = new Panel(s, copy, holder) { offset = outer.position.x };
        foreach (var (f, _) in p.masks) Clear(f, false); // they come as player 1's are right now
        s.Orb = p.orb; s.Vessels = p.vessels; s.Shell = shell?.gameObject;
        holder.SetActive(true);
        // At the start of the game it takes its time to appear.
        if (Find(p.frame, "Load Animation")?.FsmStates.FirstOrDefault(x => x.Name == "pause")?.Actions.OfType<Wait>().FirstOrDefault() is { } w) w.time = 0.1f;
    }

    /// The names of bosses and places appear at the bottom, left or right. Where a display is, they stand above it.
    [HarmonyPatch(typeof(SetPosition), nameof(SetPosition.OnEnter))]
    private static class TitlePatch {
        private const float Height = 2.9f;
        private static void Postfix(SetPosition __instance) {
            if (!Coop.Joined || __instance.y.IsNone || __instance.Fsm.Name != "Area Title Control") return;
            var title = __instance.Fsm.GetOwnerDefaultTarget(__instance.gameObject);
            if (title == null || title.name != "Title Small") return;
            int corner = __instance.Fsm.Variables.GetFsmBool("Display Right").Value ? 3 : 2;
            if (all.Exists(p => p.mount != null && p.slot.Id == corner)) title.transform.localPosition += new Vector3(0f, Height, 0f);
        }
    }

    private void Remove() {
        all.Remove(this);
        if (mount == null) { if (liquid != null) liquid.SetPropertyBlock(null); return; }
        slot.Orb = slot.Vessels = null; slot.Shell = null;
        Object.Destroy(mount);
    }

    public static void Tick() {
        var cams = GameCameras.instance;
        for (int i = all.Count - 1; i >= 0; i--) {
            var p = all[i];
            if (p.root == null || !Coop.Joined || !Coop.Slots.Contains(p.slot) || p.mount != null && Mathf.Abs(p.offset - p.mount.transform.parent.position.x) > 0.01f) p.Remove();
        }
        if (!Coop.Joined || cams == null || cams.hudCanvas == null) return;
        var own = Of(Coop.Slots[0]) ?? new Panel(Coop.Slots[0], cams.hudCanvas, null);
        bool there = own.slide.ActiveStateName is "Idle" or "In";
        if (there && Coop.Playing) foreach (var s in Coop.Slots) if (s.Index > 0 && s.State is Presence.Active or Presence.Dead && Of(s) == null) { Create(s, cams.hudCanvas); break; }
        foreach (var p in all) p.Update(own);
    }

    /// Takes the full mask off the screen. Normally breaking it does that.
    private static void Clear(PlayMakerFSM mask, bool empty) {
        foreach (var n in new[] { "Idle", "Idle Hive" }) if (mask.transform.Find(n) is { } t && t.GetComponent<Renderer>() is { } r) r.enabled = false;
        if (empty) mask.GetComponent<Renderer>().enabled = true;
    }

    private static bool IsOut(PlayMakerFSM f) => f.ActiveStateName is "Out" or "Go Out" or "Go Out Instant";

    /// The liquid is cut to the round vessel by numbers in its material, which all displays share.
    private void Clip() {
        block ??= new MaterialPropertyBlock();
        var t = bowl.transform; var m = bowl.sharedMaterial; var size = t.lossyScale; var at = t.position;
        if (size.x == 0f || size.y == 0f) return;
        float x = m.mainTextureScale.x / size.x, y = m.mainTextureScale.y / size.y;
        liquid.GetPropertyBlock(block);
        block.SetVector("_AlphaTex_ST", new Vector4(x, y, 0.5f * m.mainTextureScale.x - at.x * x + m.mainTextureOffset.x, 0.5f * m.mainTextureScale.y - at.y * y + m.mainTextureOffset.y));
        liquid.SetPropertyBlock(block);
    }

    private void Update(Panel own) {
        Clip();
        if (mount != null) {
            if (slide.ActiveStateName is "Idle" or "In" or "Out" && IsOut(slide) != IsOut(own.slide)) slide.SendEvent(IsOut(own.slide) ? "OUT" : "IN");
            var c = Look.Of(slot.Id);
            if (frame.color != c) frame.color = c;
            if (Time.time < born + 3f) foreach (var (f, n) in masks) if (f.ActiveStateName == "Load Animation?" && f.FsmVariables.GetFsmFloat("Appear Pause") is { Value: > 2f } wait) wait.Value = 0.3f + 0.12f * n;
        }
        if (!Coop.Playing || slot.State == Presence.Following) return;
        // The display follows announcements. If one went missing, put it right.
        foreach (var (f, n) in masks) {
            int most = PlayerData.instance.maxHealth;
            bool many = f.ActiveStateName is "Idle" or "Empty" && n > most, few = f.ActiveStateName == "Inactive" && n <= most; // a charm that breaks takes masks away
            bool bad = many || few || f.ActiveStateName == "Idle" && slot.Health < n || f.ActiveStateName == "Empty" && slot.Health >= n;
            wrong.TryGetValue(f, out float since);
            wrong[f] = since = bad ? since + Time.deltaTime : 0f;
            if (since > (Time.time < born + 6f ? 0.1f : 1f)) { wrong[f] = 0f; Plugin.Log.LogDebug($"Mask {n} of player {slot.Id + 1} was {f.ActiveStateName} at health {slot.Health}"); Routing.Run(f, slot, () => f.SetState(many ? "Inactive" : "Check if Full")); if (f.ActiveStateName == "Empty") Clear(f, true); }
        }
        int shows = orb.FsmVariables.GetFsmInt("MP").Value;
        orbWrong = orb.ActiveStateName == "Idle" && shows != slot.Mp ? orbWrong + Time.deltaTime : 0f;
        if (orbWrong > 0.7f) { orbWrong = 0f; Plugin.Log.LogDebug($"Soul of player {slot.Id + 1} showed {shows} instead of {slot.Mp}"); orb.SendEvent(shows > slot.Mp ? "MP LOSE" : "MP SET"); }
    }

    /// The soul vessel empties its Knight when it starts. A copy has no business doing that.
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.ClearMP))]
    private static class ClearPatch { private static bool Prefix() => !Coop.Joined || Routing.Running?.GameObject is not { } go || OwnerOf(go.transform) == null; }
}
