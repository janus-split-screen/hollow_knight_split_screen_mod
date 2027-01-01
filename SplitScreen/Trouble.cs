using System;
using System.Collections.Generic;
using UnityEngine;

namespace SplitScreen;

/// Says on the title screen that the game is too old for the mod, or that the mod could not load. It leans on
/// nothing that the mod changes in the game, as that may be what is wrong.
public class Trouble : MonoBehaviour {
    /// The oldest game the mod is made for.
    public const string Needed = "1.5.12620";
    private bool failed;
    private string game; // its version, if it is too old
    private GUIStyle text;

    /// The game's version, if it is older than what the mod needs.
    public static string Outdated() {
        try { // read at run time: written into the mod it would be the version it was built with
            var has = typeof(Constants).GetField("GAME_VERSION")?.GetRawConstantValue() as string;
            return Version.TryParse(has, out var v) && v < new Version(Needed) ? has : null;
        } catch (Exception e) { Plugin.Log.LogWarning("Couldn't tell the game's version: " + e); return null; }
    }

    private static bool any;
    /// It is on the screen just now, and says everything there is to say.
    public static bool Showing => any && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Menu_Title";

    public static void Tell(string outdated, bool failed, Version own) {
        var go = new GameObject("SplitScreen Trouble") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        var t = go.AddComponent<Trouble>();
        t.game = outdated; t.failed = failed; any = true;
        // With the mod not loaded, nothing else asks, and a newer one may well be the cure.
        if (failed && Plugin.CheckUpdates?.Value != false) t.StartCoroutine(Update.Check(own));
    }

    private static string Say(string english, params object[] with) {
        try { return Lang.T(english, with); } catch (Exception) { return string.Format(english, with); }
    }

    private void OnGUI() {
        if (Event.current.type != EventType.Repaint || !Showing) return;
        var newer = Update.Newer == null ? null : Say("Split Screen {0} is out. Please update the mod", Update.Newer);
        var lines = new List<string>(failed
            ? new[] { Say("Split Screen could not load"),
                game != null ? Say("Please update the game: it is version {0}, the mod needs {1}", game, Needed) : newer ?? Say("Look for a newer version of the mod, and of the game"),
                Say("Details are in BepInEx/LogOutput.log") }
            : new[] { Say("Your game needs an update: it is version {0}, Split Screen needs {1}", game, Needed),
                Say("The mod may not work properly"),
                Say("Details are in BepInEx/LogOutput.log") });
        if (newer != null && !lines.Contains(newer)) lines.Insert(lines.Count - 1, newer);
        int step = lines.Count > 3 ? 30 : 36; // it has to stay clear of the game's title
        text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset() };
        float unit = Screen.height / 1080f;
        var box = new Rect(Screen.width / 2f - 620 * unit, 4 * unit, 1240 * unit, (14 + step * lines.Count) * unit);
        var was = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.82f); GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.72f, 0.25f); GUI.DrawTexture(new Rect(box.x, box.y, box.width, 4 * unit), Texture2D.whiteTexture);
        GUI.color = was;
        for (int i = 0; i < lines.Count; i++) {
            text.fontSize = Mathf.RoundToInt((i == 0 ? 30 : 22) * unit);
            text.normal.textColor = i == 0 ? new Color(1f, 0.82f, 0.45f) : Color.white;
            GUI.Label(new Rect(box.x, box.y + (8 + i * step) * unit, box.width, (step + 2) * unit), lines[i], text);
        }
    }
}
