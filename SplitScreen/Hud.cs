using System.Collections.Generic;
using System.Linq;
using GlobalEnums;
using UnityEngine;

namespace SplitScreen;

/// What the game's HUD doesn't know about: when the dead come back, and who is waiting for whom.
public class Hud : MonoBehaviour {
    private GUIStyle text;
    private PlayMakerFSM slide; private float shown;

    private bool plain; // the lettering in use is the computer's own
    private void Setup() {
        if (text != null && plain == Lang.OwnLetters) return;
        plain = Lang.OwnLetters;
        var font = plain ? null : Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f => f.name == "TrajanPro-Bold");
        text = new GUIStyle { font = font, alignment = TextAnchor.MiddleCenter, wordWrap = false };
        text.normal.textColor = Color.white;
    }

    private void Update() => Panel.Tick();

    private float told;

    /// On the title screen, or in the game for those whom a launcher takes straight there.
    private void News() {
        if (SplitScreen.Update.Newer == null || told > 20f || Trouble.Showing) return;
        var gm = GameManager.UnsafeInstance;
        if (gm == null || gm.gameState is not (GameState.MAIN_MENU or GameState.PLAYING)) return;
        Setup();
        told += Time.unscaledDeltaTime;
        var c = new Color(1f, 1f, 1f, Mathf.Clamp01((20f - told) / 2f));
        Label(new Rect(0, 24 * Unit, Screen.width, 36 * Unit), Lang.T("Split Screen {0} is out. Please update the mod", SplitScreen.Update.Newer), 28, c);
        Label(new Rect(0, 62 * Unit, Screen.width, 28 * Unit), Lang.T("Run the installer again, or get it from {0}", "github.com/" + SplitScreen.Update.Repo + "/releases"), 20, c);
    }

    private static float Unit => Screen.height / 1080f;

    private void Label(Rect r, string s, int size, Color c, TextAnchor at = TextAnchor.MiddleCenter) {
        text.fontSize = Mathf.RoundToInt(size * Unit); text.alignment = at;
        float o = 2f * Unit;
        text.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.8f);
        foreach (var d in new[] { new Vector2(o, 0), new Vector2(-o, 0), new Vector2(0, o), new Vector2(0, -o) }) GUI.Label(new Rect(r.position + d, r.size), s, text);
        text.normal.textColor = c;
        GUI.Label(r, s, text);
    }

    private void OnGUI() {
        if (Event.current.type != EventType.Repaint) return;
        News();
        if (Launch.Missing != null) { Setup(); Label(new Rect(0, Screen.height - 140 * Unit, Screen.width, 40 * Unit), Launch.Missing, 28, Color.white); }
        if (!Coop.Joined) return;
        var gm = GameManager.UnsafeInstance;
        if (gm == null || gm.gameState != GameState.PLAYING && gm.gameState != GameState.PAUSED || PlayerData.instance == null) return;
        Setup();
        if (gm.inventoryFSM != null && gm.inventoryFSM.FsmVariables.FindFsmBool("Open") is { Value: true }) return;
        // Comes and goes with the game's own.
        if (slide == null) slide = GameCameras.instance.hudCanvas.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Slide Out");
        bool on = Coop.Playing && (slide == null || slide.ActiveStateName is not ("Out" or "Go Out" or "Go Out Instant"));
        shown = Mathf.MoveTowards(shown, on ? 1f : 0f, Time.unscaledDeltaTime * 4f);
        if (shown > 0f && gm.gameState == GameState.PLAYING) foreach (var s in Coop.Slots)
            if (s.State == Presence.Dead && Panel.Vessel(s, out var at)) Label(new Rect(at.x - 50 * Unit, at.y - 50 * Unit, 100 * Unit, 100 * Unit), Left(s), 40, Color.white);
        if (Coop.Slots.Find(s => s.PadLost) is { } lost) Label(new Rect(0, Screen.height - 140 * Unit, Screen.width, 40 * Unit), Lang.T("{0} has lost their controller. Press Start on any free one", Launch.Name(lost.Id)), 28, Look.Of(lost.Id));
        if (gm.gameState == GameState.PLAYING && Plugin.Death.Value is DeathRule.Revive or DeathRule.Respawn && Coop.Slots.Exists(s => s.Alive && s.Health > 0) && Coop.Slots.Find(s => s.State == Presence.Dead && s.Helper != null) is var now && (now ?? Coop.Slots.Find(s => s.State == Presence.Dead)) is { } down) {
            var near = now?.Helper ?? Coop.Slots.Find(o => Rules.Beside(down, o));
            string line = now != null ? Lang.T("{0} shares their masks with {1}", Launch.Name(near.Id), Other(down)) : near == null ? Lang.T("{0} is down", Launch.Name(down.Id))
                : near.Health < Rules.HelpCosts ? Lang.T("{0} needs two masks to help {1}", Launch.Name(near.Id), Other(down)) : Lang.T("Hold Up: share your masks with {0}", Other(down));
            var at = new Rect(0, Screen.height - 236 * Unit, Screen.width, 40 * Unit);
            Label(at, line, 28, Look.Of(down.Id));
            if (now != null) {
                var all = new Rect(Screen.width / 2f - 280 * Unit, at.yMax - 2 * Unit, 560 * Unit, 47 * Unit);
                Ornament(all, 1f, new Color(1f, 1f, 1f, 0.25f));
                Ornament(all, Mathf.Clamp01(now.Help), Color.white);
            }
        }
        var waiting = Coop.Slots.FindAll(s => s.State == Presence.Waiting);
        if (waiting.Count > 0 && gm.gameState == GameState.PLAYING) {
            bool named = waiting.Exists(s => Launch.Name(s.Id) != Lang.T("Player {0}", s.Id + 1));
            string who = named ? string.Join(", ", waiting.ConvertAll(s => Launch.Name(s.Id))) : Lang.T(waiting.Count > 1 ? "Players {0}" : "Player {0}", string.Join(", ", waiting.ConvertAll(s => (s.Id + 1).ToString())));
            string line = Lang.T(waiting.TrueForAll(s => s.Exit.Fight) ? (waiting.Count > 1 ? "{0} wait for the others before the fight" : "{0} waits for the others before the fight")
                : waiting.Exists(s => s.Exit.Fight) ? "{0} wait in different places"
                : waiting.Exists(s => s.Exit.Key != waiting[0].Exit.Key) ? "{0} wait at different exits"
                : waiting.Count > 1 ? "{0} wait at the exit" : "{0} waits at the exit", who);
            Label(new Rect(0, Screen.height - 96 * Unit, Screen.width, 40 * Unit), line, 30, waiting.Count > 1 ? Color.white : Look.Of(waiting[0].Id));
            Label(new Rect(0, Screen.height - 56 * Unit, Screen.width, 32 * Unit), Lang.T("Jump: go back"), 22, new Color(1f, 1f, 1f, 0.8f));
        }
    }

    /// The flourish of the game's own questions, from the middle to both sides.
    private void Ornament(Rect r, float part, Color c) {
        if (fleur == null) fleur = Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s.name == "Warning_Fleur0008");
        if (fleur == null || part <= 0f) return;
        var t = fleur.texture; var on = fleur.textureRect; var off = fleur.textureRectOffset; var size = fleur.rect.size;
        // Empty borders were cut off when the pictures were packed.
        var whole = new Rect(r.x + off.x / size.x * r.width, r.y + (size.y - off.y - on.height) / size.y * r.height, on.width / size.x * r.width, on.height / size.y * r.height);
        float mid = r.center.x, half = r.width / 2f * part, x0 = Mathf.Max(whole.x, mid - half), x1 = Mathf.Min(whole.xMax, mid + half);
        if (x1 <= x0) return;
        GUI.color = c;
        GUI.DrawTextureWithTexCoords(new Rect(x0, whole.y, x1 - x0, whole.height), t, new Rect((on.x + (x0 - whole.x) / whole.width * on.width) / t.width, on.y / t.height, (x1 - x0) / whole.width * on.width / t.width, on.height / t.height));
        GUI.color = Color.white;
    }
    private Sprite fleur;

    /// In the middle of a sentence.
    private static string Other(Slot s) => Launch.Name(s.Id).Replace("Player " + (s.Id + 1), "player " + (s.Id + 1)); // only English writes it small

    private static string Left(Slot s) => Plugin.Death.Value == DeathRule.Respawn ? Mathf.CeilToInt(Mathf.Max(0f, s.Timer)).ToString() : "-";
}
