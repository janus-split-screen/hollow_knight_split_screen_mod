using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SplitScreen;

/// The game has one ear, on its camera. Sounds in the level should be as loud as they are for
/// whoever is nearest to them.
///
/// The ear can't be in several places, so instead a source that is nearer to a player than to the ear
/// gets its range stretched by the same factor, and one that is farther away gets it shrunk. It then sounds as if the
/// ear were with that player, and where the ear really is doesn't matter: it moves far in an instant when a view goes.
public static class Ears {
    private class Range { public float Min, Max, SetMin, SetMax; }
    private static readonly Dictionary<AudioSource, Range> stretched = new();
    private static readonly List<AudioSource> gone = new();
    private static Transform ear;

    private static Transform Ear() {
        var gc = GameCameras.instance;
        if (ear == null && gc != null) { var l = gc.mainCamera.GetComponentInChildren<AudioListener>(); ear = l != null ? l.transform : gc.mainCamera.transform; }
        return ear;
    }

    private const float Out = 80f; // nothing is heard from so much farther away
    private static float astray; // the same as Deaf, for the camera when it isn't on the players

    /// Who starts or stops playing starts or stops hearing, but not from one moment to the next.
    private static void Listen() {
        float step = Mathf.Min(Time.unscaledDeltaTime, 0.1f) * Out;
        bool nobody = !Views.Watching;
        foreach (var s in Coop.Slots) { s.Deaf = Mathf.MoveTowards(s.Deaf, s.Alive ? 0f : Out, step); if (s.Alive) s.Heard = Views.Middle(s); }
        astray = Mathf.MoveTowards(astray, nobody ? 0f : Out, step);
    }

    private static float From(Vector3 ear, Vector3 at, float farther) {
        float flat = Vector2.Distance(ear, at) + farther, deep = Ear().position.z - at.z;
        return Mathf.Sqrt(flat * flat + deep * deep);
    }

    /// How far it is from the nearest player or the middle of their view, whichever is nearer, for an ear as high as the real one.
    private static float Nearest(Vector3 at) {
        float d = float.MaxValue;
        foreach (var s in Coop.Slots) {
            if (s.Hero == null || s.Deaf >= Out) continue;
            d = Mathf.Min(d, Mathf.Min(From(s.Hero.transform.position, at, s.Deaf), From(s.Heard, at, s.Deaf)));
        }
        if (astray < Out) d = Mathf.Min(d, From(Ear().position, at, astray));
        return d;
    }

    /// After the camera has been placed.
    public static void Frame() {
        if (!Coop.Joined || Ear() == null) { Release(); return; }
        Listen();
        gone.Clear();
        foreach (var p in stretched) if (p.Key == null || !p.Key.isActiveAndEnabled) gone.Add(p.Key);
        foreach (var a in gone) { Restore(a, stretched[a]); stretched.Remove(a); }
        foreach (var a in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) Fit(a);
    }

    private static void Fit(AudioSource a) {
        if (a.spatialBlend <= 0f) return;
        if (!stretched.TryGetValue(a, out var r)) stretched[a] = r = new Range { Min = a.minDistance, Max = a.maxDistance };
        // The game has given it another range in the meantime.
        else if (a.minDistance != r.SetMin || a.maxDistance != r.SetMax) { r.Min = a.minDistance; r.Max = a.maxDistance; }
        Vector3 at = a.transform.position;
        float near = Nearest(at), k = near > 0.01f && near < float.MaxValue ? Mathf.Max(0.01f, Vector3.Distance(Ear().position, at) / near) : 1f;
        // The near one can't pass the far one.
        if (r.Max * k >= a.maxDistance) { a.maxDistance = r.Max * k; a.minDistance = r.Min * k; } else { a.minDistance = r.Min * k; a.maxDistance = r.Max * k; }
        r.SetMin = a.minDistance; r.SetMax = a.maxDistance;
    }

    private static void Restore(AudioSource a, Range r) {
        if (a == null) return;
        a.minDistance = r.Min; a.maxDistance = r.Max;
    }

    private static void Release() {
        foreach (var p in stretched) Restore(p.Key, p.Value);
        stretched.Clear();
    }
}
