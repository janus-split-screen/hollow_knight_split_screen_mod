using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SplitScreen;

/// "Add a Player", "Remove Player 2", the options and the fixes, in the pause menu. All entries are copies of
/// the game's own, so they look and behave like them. Options and fixes are further pages of the same screen.
public static class Menu {
    private class Item { public GameObject Go; public MenuSelectable Select; public Text Text; public Func<string> Label; public Func<bool> Show; public Action<int> Do; public bool Option; }
    private static readonly List<Item> items = new();
    private static List<MenuSelectable> own = new(); // the game's entries
    private static MenuScreen screen;
    private static int page; // 0 the pause menu, 1 the options, 2 the colours, 3 cheats and fixes
    private static Slot Mover => Coop.Pauser != null && Coop.Slots.Contains(Coop.Pauser) ? Coop.Pauser : Coop.Slots[0];
    private static readonly List<RectTransform> places = new();
    private static float step = 110f;
    private static int moved;

    private static void Build(MenuScreen s) {
        if (screen == s && items.All(i => i.Go != null)) return;
        screen = s; items.Clear(); page = 0; places.Clear();
        var buttons = s.GetComponentsInChildren<PauseMenuButton>(true).Where(b => b.GetComponent<Entry>() == null).ToList();
        own = buttons.ConvertAll(b => (MenuSelectable) b);
        // The game's layout would put its own entries first, some time after ours have been placed.
        var group = (RectTransform) buttons[0].transform.parent;
        var outer = group.parent as RectTransform;
        LayoutRebuilder.ForceRebuildLayoutImmediate(outer != null ? outer : group);
        step = group.InverseTransformPoint(buttons[0].transform.position).y - group.InverseTransformPoint(buttons[1].transform.position).y;
        foreach (var t in new[] { group, outer }) if (t != null) {
            foreach (var l in t.GetComponents<LayoutGroup>()) l.enabled = false;
            foreach (var f in t.GetComponents<ContentSizeFitter>()) f.enabled = false;
        }
        foreach (var t in s.GetComponentsInChildren<RectTransform>(true)) if (t.name is "TopFleur" or "BottomFleur") places.Add(t);

        Add(buttons[0], () => Lang.T(Controls.FindFree() != null ? "Add a Player" : "Add a Player (no free controller)"), () => page == 0 && Coop.Slots.Count < Coop.Max, _ => {
            if (Controls.FindFree() is { } pad) { Controls.Wanted = pad; UIManager.instance.TogglePauseGame(); }
        });
        for (int i = 1; i < Coop.Max; i++) { int id = i; Add(buttons[0], () => Lang.T("Remove {0}", Launch.Name(id)), () => page == 0 && Coop.ById(id) != null, _ => { Coop.Leave(Coop.ById(id)); Refresh(0); }); }
        Add(buttons[0], () => Lang.T("Split Screen Options"), () => page == 0, _ => { page = 1; Refresh(0); });
        Add(buttons[0], () => Lang.T("Cheats and Fixes"), () => page == 0 && Coop.Joined, _ => { page = 3; Refresh(0); });
        fixes = items.Count - 1;
        for (int i = 0; i < Coop.Max; i++) {
            int id = i;
            Add(buttons[0], () => Lang.T("Teleport {0} to {1}", Launch.Name(Mover.Id), Launch.Name(id)), () => page == 3 && Coop.ById(id) is { } to && Rules.CanTeleport(Mover, to), _ => {
                Rules.Teleport(Mover, Coop.ById(id)); UIManager.instance.TogglePauseGame();
            });
        }

        Cycle(() => "When a player dies", Plugin.Death, new[] { "Others revive them", "They return after a while", "They return at a bench", "Everybody dies" }, () => page == 1);
        Cycle(() => "Rooms that lock for a fight", Plugin.Arenas, new[] { "Wait for everybody", "Bring everybody" }, () => page == 1);
        Cycle(() => "Tougher enemies", Plugin.Enemies, new[] { "Off", "Light", "Normal", "Hard" }, () => page == 1);
        Cycle(() => "Leaving a room", Plugin.Exits, new[] { "All together", "The first one decides" }, () => page == 1);
        Toggle("Split the camera", Plugin.Split);
        Cycle(() => "Dividing line", Plugin.Line, new[] { "Diagonal", "Straight" }, () => page == 1);
        Toggle("Zoom out automatically", Plugin.DynamicZoom);
        Add(buttons[0], () => Lang.T("Player colours"), () => page == 1, _ => { page = 2; Refresh(0); });
        colours = items.Count - 1;
        Toggle("Player 1 uses keyboard only", Plugin.KeyboardOnly, () => Controls.Waiting ? Lang.T(" (no free controller)") : "");
        for (int i = 0; i < Coop.Max; i++) { int id = i; Cycle(() => Launch.Name(id), Plugin.Tints[id], Enum.GetNames(typeof(Tint)), () => page == 2 && Coop.ById(id) != null); }
        Add(buttons[0], () => Lang.T("Back"), () => page > 0, _ => Back());

        void Toggle(string name, BepInEx.Configuration.ConfigEntry<bool> e, Func<string> more = null) => Add(buttons[0], () => Lang.T("{0}: {1}", Lang.T(name), Lang.T(e.Value ? "On" : "Off")) + more?.Invoke(), () => page == 1, _ => { e.Value = !e.Value; Refresh(-1); }, true);
        void Cycle<T>(Func<string> name, BepInEx.Configuration.ConfigEntry<T> e, string[] words, Func<bool> show) where T : struct, Enum {
            Add(buttons[0], () => Lang.T("{0}: {1}", Lang.T(name()), Lang.T(words[(int) (object) e.Value])), show, d => { e.Value = (T) Enum.ToObject(typeof(T), ((int) (object) e.Value + d + words.Length) % words.Length); Refresh(-1); }, true);
        }
    }

    private static void Add(PauseMenuButton like, Func<string> label, Func<bool> show, Action<int> act, bool option = false) {
        var go = UnityEngine.Object.Instantiate(like.gameObject, like.transform.parent);
        var old = go.GetComponent<PauseMenuButton>();
        var flash = old.flashEffect;
        foreach (var l in go.GetComponentsInChildren<AutoLocalizeTextUI>(true)) UnityEngine.Object.DestroyImmediate(l);
        var entry = go.AddComponent<Entry>();
        var item = new Item { Go = go, Select = old, Text = go.GetComponentInChildren<Text>(true), Label = label, Show = show, Do = act, Option = option };
        entry.Item = act; entry.Flash = flash; entry.Option = option;
        go.name = "SplitScreen " + items.Count;
        items.Add(item);
    }

    private static int colours, fixes; // the entries that open their pages
    private static void Back() {
        int from = page == 3 ? fixes : colours;
        page = page == 2 ? 1 : 0;
        // Back on the entry that led there. On the pause menu the game's "Continue" comes first.
        Refresh(page == 1 ? items.Take(from).Count(i => i.Show()) : from == fixes ? 1 + items.Take(from).Count(i => i.Show()) : 0);
    }

    /// Lays out what applies right now. "select": which entry to highlight, or -1 for no change.
    private static void Refresh(int select) {
        if (screen == null) return;
        var rows = new List<MenuSelectable>();
        foreach (var i in items) { bool on = i.Show(); i.Go.SetActive(on); if (on) i.Text.text = i.Label(); }
        // Continue, ours, Options, Quit
        if (page > 0) foreach (var b in own) b.gameObject.SetActive(false);
        else foreach (var b in own) b.gameObject.SetActive(true);
        if (page == 0) rows.Add(own[0]);
        rows.AddRange(items.Where(i => i.Go.activeSelf).Select(i => i.Select));
        if (page == 0) rows.AddRange(own.Skip(1));
        float gap = Mathf.Min(step, 1040f / (rows.Count - 1)), first = (rows.Count - 1) * gap / 2f + 12f;
        for (int i = 0; i < rows.Count; i++) {
            var r = (RectTransform) rows[i].transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = new Vector2(0f, first - i * gap);
            rows[i].navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = rows[(i + rows.Count - 1) % rows.Count], selectOnDown = rows[(i + 1) % rows.Count] };
        }
        foreach (var p in places) if (p != null) {
            float y = p.name == "TopFleur" ? first + 133f : first - (rows.Count - 1) * gap - 109f;
            p.position = new Vector3(p.position.x, rows[0].transform.parent.TransformPoint(new Vector3(0f, y, 0f)).y, p.position.z);
        }
        if (select >= 0) { EventSystem.current.SetSelectedGameObject(null); rows[select].Select(); }
    }

    /// Controllers come and go while the menu is open.
    public static void Tick() {
        if (screen == null || !screen.isActiveAndEnabled) return;
        foreach (var i in items) if (i.Go != null && i.Go.activeSelf && i.Label() is var l && i.Text.text != l) i.Text.text = l;
    }

    public class Entry : MonoBehaviour { public Action<int> Item; public Animator Flash; public bool Option; }

    [HarmonyPatch(typeof(PauseMenuButton), nameof(PauseMenuButton.OnSubmit))]
    private static class SubmitPatch {
        private static bool Prefix(PauseMenuButton __instance) {
            if (__instance.GetComponent<Entry>() is not { } e) return true;
            if (e.Flash != null) { e.Flash.ResetTrigger("Flash"); e.Flash.SetTrigger("Flash"); }
            __instance.PlaySubmitSound();
            e.Item(1);
            return false;
        }
    }

    /// Left and right change an option, too.
    [HarmonyPatch(typeof(Selectable), nameof(Selectable.OnMove))]
    private static class MovePatch {
        private static bool Prefix(Selectable __instance, AxisEventData eventData) {
            if (eventData.moveDir is not (MoveDirection.Left or MoveDirection.Right) || __instance.GetComponent<Entry>() is not { Option: true } e) return true;
            if (Time.frameCount - moved > 5) e.Item(eventData.moveDir == MoveDirection.Left ? -1 : 1);
            moved = Time.frameCount;
            return false;
        }
    }

    [HarmonyPatch(typeof(PauseMenuButton), nameof(PauseMenuButton.OnCancel))]
    private static class CancelPatch {
        private static bool Prefix() {
            if (page == 0) return true;
            Back();
            return false;
        }
    }

    /// Worn directional pads let go for a moment while they are held. The menus would take that for a second press and skip an entry.
    /// Nobody presses twice that quickly.
    [HarmonyPatch(typeof(InControl.HollowKnightInputModule), "UpdateInputState")]
    private static class BouncePatch {
        private static Vector2 held;
        private static int told;
        private static void Prefix(InControl.HollowKnightInputModule __instance, out (float repeat, float pressed) __state) {
            if (__instance.thisVectorState != Vector2.zero) { held = __instance.thisVectorState; repeat = __instance.nextMoveRepeatTime; }
            __state = (repeat, __instance.lastVectorPressedTime);
        }
        private static float repeat;
        private static void Postfix(InControl.HollowKnightInputModule __instance, (float repeat, float pressed) __state) {
            var m = __instance;
            if (m.lastVectorState != Vector2.zero || m.thisVectorState == Vector2.zero || m.thisVectorState != held) return;
            float gap = Time.realtimeSinceStartup - __state.pressed;
            if (gap > 0.06f) return;
            m.lastVectorState = m.thisVectorState; m.nextMoveRepeatTime = __state.repeat;
            if (told++ < 5) Plugin.Log.LogInfo($"A direction let go for {gap * 1000f:0} ms in a menu; counted as one press");
        }
    }

    [HarmonyPatch(typeof(MenuButtonList), nameof(MenuButtonList.SetupActive))]
    private static class SetupPatch {
        private static void Postfix(MenuButtonList __instance) {
            var ui = UIManager.instance;
            if (ui == null || ui.pauseMenuScreen == null || __instance.gameObject != ui.pauseMenuScreen.gameObject) return;
            page = 0;
            try { Build(ui.pauseMenuScreen); Refresh(-1); } catch (Exception e) { Plugin.Log.LogError("Pause menu: " + e); }
        }
    }
}
