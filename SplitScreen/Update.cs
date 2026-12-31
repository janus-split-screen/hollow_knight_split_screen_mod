using System;
using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine.Networking;

namespace SplitScreen;

/// Asks GitHub once, at the start, whether there is a newer release than this one. Nothing is downloaded.
public static class Update {
    public const string Repo = "janus-split-screen/hollow_knight_split_screen_mod";
    public static string Newer; // its version, or null

    public static IEnumerator Check(Version own, string url = "https://api.github.com/repos/" + Repo + "/releases/latest") {
        using var ask = UnityWebRequest.Get(url);
        ask.timeout = 10;
        ask.SetRequestHeader("User-Agent", "hollow-knight-split-screen"); // GitHub wants one
        yield return ask.SendWebRequest();
        if (ask.result != UnityWebRequest.Result.Success) { Plugin.Log.LogInfo("Couldn't look for a newer version: " + ask.error); yield break; }
        var tag = Regex.Match(ask.downloadHandler.text, "\"tag_name\"\\s*:\\s*\"v?([0-9.]+)\"");
        if (!tag.Success || !Version.TryParse(tag.Groups[1].Value, out var latest)) { Plugin.Log.LogInfo("Couldn't read what the newest version is"); yield break; }
        if (latest <= own) yield break;
        Newer = latest.ToString();
        Plugin.Log.LogInfo($"Version {Newer} is out, this is {own}");
    }
}
