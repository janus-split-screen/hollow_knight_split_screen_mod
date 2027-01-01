using System;
using System.Collections.Generic;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SplitScreen;

/// One view while the players are close, several when they aren't.
///
/// Players who fit in half a screen form a group, and every group gets one view. With two groups,
/// each camera aims at a point shifted towards the other group, by at most a quarter of the screen.
/// Up to that distance both aim at the same spot and there is nothing to split. Past it they drift
/// apart from zero, so the two halves come out of the shared picture without a jump. With more
/// groups the screen is divided like a map of where they are, evened out so nobody gets a sliver.
///
/// Every player owns the part of the screen closest to their "site" (a Voronoi diagram). Between
/// players who see the same picture the border is invisible.
///
/// Places on the screen are measured from its middle, in the units of the level at normal zoom.
public static class Views {
    public const float HY = 8.1f;                 // half the height of the normal picture
    public static float HX { get; private set; } = 14.4f;
    private static float ShiftX => HX / 2f;
    private static float ShiftY => HY / 2f;
    private const float Tolerance = 0.7f, Margin = 1.4f, Gone = 490f, Same = 0.03f;
    private const float Footing = 2.6f; // the margin for whoever has the line below them, so that they see where they stand

    private class Group {
        public readonly List<Slot> Members = new();
        public float L, R, B, T;
        public Vector2 Center => new((L + R) / 2f, (T + B) / 2f);
        public Vector2 Site, View;
        public Rect Cell; // straight dividers with three groups or more
        public Group(Slot s) { Members.Add(s); L = R = s.Steady.x; T = B = s.Steady.y; }
        public float Union(Group o) => Mathf.Max((Mathf.Max(R, o.R) - Mathf.Min(L, o.L)) / (2 * ShiftX), (Mathf.Max(T, o.T) - Mathf.Min(B, o.B)) / (2 * ShiftY)) / Zoom.Now;
        public void Add(Group o) { Members.AddRange(o.Members); L = Mathf.Min(L, o.L); R = Mathf.Max(R, o.R); B = Mathf.Min(B, o.B); T = Mathf.Max(T, o.T); }
    }

    private static readonly List<Group> groups = new();
    private static readonly List<Slot> shown = new(); // one player for every different picture on the screen
    private static bool grid, vertical = true;
    private static float angle, slide, sliding, settle;
    private static int lastCount;
    public static bool Visible { get; private set; }
    public static int Count => Visible ? shown.Count : 1;
    public static bool Rendering { get; private set; }
    public static bool Ours { get; private set; } // we are placing the camera
    public static bool Watching => Ours && !empty; // and it is on the players
    public static Vector2 Middle(Slot s) => holder == null ? s.Focus : s.View + (Vector2) holder.position;

    private static GameManager gm => GameManager.UnsafeInstance;
    private static Camera main, hud;
    private static Transform holder;
    private static Vector3 game; private static bool moved; // where the game has its camera
    private static Compositor compositor;

    public static void Reset() {
        Visible = false; slide = 0f; groups.Clear(); shown.Clear(); Zoom.Reset();
        foreach (var s in Coop.Slots) { s.Lag = s.LagVel = Vector2.zero; s.HasAim = false; Unrule(s); s.Group = s.Mask = 0; s.Locks.Clear(); }
        Find();
        if (main != null && Coop.Slots[0].Hero != null) { var s = Coop.Slots[0]; s.Cam = s.View = main.transform.position - holder.position; s.Focus = s.Steady = s.Hero.transform.position; s.Height = s.Focus.y; }
        var cc = GameCameras.instance.cameraController;
        if (cc.lockZoneList != null) Coop.Slots[0].Locks.AddRange(cc.lockZoneList);
    }

    /// Begin with what somebody else sees.
    public static void StartAt(Slot s, Slot other) {
        s.Cam = other.Cam; s.View = other.View; s.Vel = other.Vel; s.Lag = other.Lag; s.LagVel = other.LagVel; s.Look = other.Look; s.Ahead = other.Ahead; Unrule(s); s.Site = other.Site; s.Weight = 0f; s.Mask = 0;
        s.Focus = other.Focus; s.Steady = other.Steady; s.Height = other.Height; s.Locks.Clear(); s.Locks.AddRange(other.Locks);
    }

    private static void Find() {
        var gc = GameCameras.instance;
        if (gc == null || main != null) return;
        main = gc.mainCamera; holder = main.transform.parent; hud = gc.hudCamera;
        var go = new GameObject("SplitScreenCompositor");
        UnityEngine.Object.DontDestroyOnLoad(go);
        compositor = go.AddComponent<Compositor>();
    }

    // ---- who is where ----------------------------------------------------------------------

    private static List<Slot> Viewers() {
        if (!Coop.Playing && gm.gameState != GameState.PAUSED) return new();
        if (Rules.Star is { Alive: true } star && Coop.Slots.Contains(star)) return new() { star };
        var list = Coop.Slots.FindAll(s => s.Alive);
        return list.Count > 0 ? list : Coop.Slots.FindAll(s => s.State == Presence.Waiting);
    }

    private static void Arrange(List<Slot> viewers) {
        groups.Clear();
        foreach (var s in viewers) groups.Add(new Group(s));
        while (groups.Count > 1) {
            // Join the closest two, as long as they fit. Existing groups of three or four get some slack.
            float best = float.MaxValue; int a = 0, b = 0;
            for (int i = 0; i < groups.Count; i++)
                for (int j = i + 1; j < groups.Count; j++) {
                    float u = groups[i].Union(groups[j]);
                    int key = groups[i].Members[0].Group;
                    if (viewers.Count > 2 && key > 0 && groups[i].Members.TrueForAll(s => s.Group == key) && groups[j].Members.TrueForAll(s => s.Group == key)) u /= 1.12f;
                    if (u < best) { best = u; a = i; b = j; }
                }
            if (best > 1f && Plugin.Split.Value) break;
            groups[a].Add(groups[b]);
            groups.RemoveAt(b);
        }
        // A third of the screen is small: a pair has to be close to share one.
        if (groups.Count == 3 && Plugin.Split.Value && groups.Find(g => g.Members.Count == 2) is { } pair) {
            float slack = (pair.Members[0].Group > 0 && pair.Members[0].Group == pair.Members[1].Group ? 1.2f : 1f) * Zoom.Now;
            if (pair.R - pair.L > ShiftX * slack || pair.T - pair.B > 0.8f * ShiftY * slack) {
                int at = groups.IndexOf(pair);
                groups[at] = new Group(pair.Members[0]);
                groups.Add(new Group(pair.Members[1]));
            }
        }
        for (int i = 0; i < groups.Count; i++) foreach (var s in groups[i].Members) s.Group = i + 1;

        grid = groups.Count > 2 && Plugin.Line.Value == Divider.Straight;
        if (grid) Grid(); else if (groups.Count > 2) Spread();
        float sx = ShiftX * Zoom.Now, sy = ShiftY * Zoom.Now;
        Vector2 half = groups.Count == 2 ? (groups[1].Center - groups[0].Center) / 2f : Vector2.zero;
        // Mostly side by side, each has the whole height of the screen, and belongs in the middle of it as when alone: pulled
        // up or down towards the other, they would see little of what they climb into, or drop onto.
        float across = Mathf.Abs(half.x) / sx, along = Mathf.Abs(half.y) / sy;
        float level = Mathf.Clamp01((across - 1f) * 2f) * Mathf.Clamp01((across / Mathf.Max(along, 0.01f) - 1f) * 2f);
        half = new Vector2(Mathf.Clamp(half.x, -sx, sx), Mathf.Clamp(half.y, -sy, sy) * (1f - 0.8f * level));
        for (int i = 0; i < groups.Count; i++) {
            var g = groups[i];
            Vector2 aim = groups.Count > 2 ? g.Center - g.Site * Zoom.Now : g.Center + (i == 0 ? half : -half);
            foreach (var s in g.Members) { s.Aim = aim; s.HasAim = true; }
        }
    }

    /// Two rows, or as many as it takes, in the order of the player numbers, from the top left.
    private static void Grid() {
        int rows = Mathf.RoundToInt(Mathf.Sqrt(groups.Count)), at = 0;
        for (int r = 0; r < rows; r++) {
            int n = (groups.Count - at + rows - r - 1) / (rows - r);
            for (int c = 0; c < n; c++, at++) {
                float w = 2 * HX / n, h = 2 * HY / rows;
                groups[at].Cell = new Rect(-HX + c * w, HY - (r + 1) * h, w, h);
                groups[at].Site = groups[at].Cell.center;
            }
        }
    }

    private static readonly Vector2[] sum = new Vector2[Coop.Max]; private static readonly int[] hits = new int[Coop.Max];

    /// Three sites or more: a shrunken map of the groups, then a few rounds of moving every site to
    /// the middle of its part, which makes the parts similar in size and keeps their arrangement.
    private static void Spread() {
        Vector2 mid = Vector2.zero;
        foreach (var g in groups) mid += g.Center / groups.Count;
        float ex = 0.1f, ey = 0.1f;
        foreach (var g in groups) { ex = Mathf.Max(ex, Mathf.Abs(g.Center.x - mid.x)); ey = Mathf.Max(ey, Mathf.Abs(g.Center.y - mid.y)); }
        float scale = Mathf.Min(0.62f * HX / ex, 0.62f * HY / ey);
        // Nearly in a row or column: make it exactly that, so the dividers are straight. Not if two would coincide.
        float flatY = Flat(ey / ex, scale, g => g.Center.x), flatX = Flat(ex / ey, scale, g => g.Center.y);
        foreach (var g in groups) { var d = (g.Center - mid) * scale; g.Site = new Vector2(d.x * flatX, d.y * flatY); }
        int count = groups.Count;
        for (int round = 0; round < 8; round++) {
            Array.Clear(sum, 0, count); Array.Clear(hits, 0, count);
            for (float y = -0.96f; y < 1f; y += 0.08f)
                for (float x = -0.975f; x < 1f; x += 0.05f) {
                    var p = new Vector2(x * HX, y * HY);
                    int near = 0; float best = float.MaxValue;
                    for (int i = 0; i < count; i++) { float d = (groups[i].Site - p).sqrMagnitude; if (d < best) { best = d; near = i; } }
                    sum[near] += p; hits[near]++;
                }
            for (int i = 0; i < count; i++) if (hits[i] > 0) groups[i].Site = sum[i] / hits[i];
        }
    }

    private static float Flat(float ratio, float scale, Func<Group, float> along) {
        float gap = float.MaxValue;
        for (int i = 0; i < groups.Count; i++)
            for (int j = i + 1; j < groups.Count; j++) gap = Mathf.Min(gap, Mathf.Abs(along(groups[i]) - along(groups[j])) * scale);
        return Mathf.Max(Mathf.Clamp01((ratio - 0.27f) / 0.27f), Mathf.Clamp01((2.2f - gap) / 1.1f));
    }

    // ---- where the cameras aim -----------------------------------------------------------

    private const float Hop = 5.5f;

    /// Far from the others, a hop must not count: it would move their views too, and tilt and shift the line. The
    /// height to go by is where the player last stood, until they are a jump away from it. Near the others, where all
    /// share a view, it is simply where they are.
    private static void Steadied(Slot s, List<Slot> viewers, float dt) {
        float far = 0f;
        foreach (var o in viewers) { var gap = o.Focus - s.Focus; far = Mathf.Max(far, Mathf.Max(Mathf.Abs(gap.x) / (2 * ShiftX), Mathf.Abs(gap.y) / (2 * ShiftY)) / Zoom.Now); }
        s.Height = Mathf.Clamp(s.Height, s.Focus.y - Hop, s.Focus.y + Hop);
        var c = s.Hero.cState;
        // A wall is climbed in leaps, off it and back.
        s.Climbing = c.touchingWall || c.wallSliding || c.wallJumping ? 0.7f : s.Climbing - dt;
        if (c.onGround || s.Climbing > 0f) s.Height = Mathf.Lerp(s.Height, s.Focus.y, 1f - Mathf.Pow(0.01f, dt));
        s.Steady = new(s.Focus.x, Mathf.Lerp(s.Focus.y, s.Height, Mathf.InverseLerp(0.4f, 0.75f, far)));
    }

    private static CameraLockArea Area(Slot s) {
        CameraLockArea area = null;
        for (int i = s.Locks.Count - 1; i >= 0; i--) {
            var l = s.Locks[i];
            if (l == null || !l.isActiveAndEnabled) { s.Locks.RemoveAt(i); continue; }
            if (area == null || l.maxPriority && !area.maxPriority) area = l;
        }
        return area;
    }

    /// Left, right, bottom and top.
    private static Vector4 Limits(CameraLockArea area) {
        var cc = GameCameras.instance.cameraController;
        if (area == null) return new Vector4(14.6f, cc.xLimit, 8.3f, cc.yLimit);
        return new Vector4(area.cameraXMin < 0f ? 14.6f : area.cameraXMin, area.cameraXMax < 0f ? cc.xLimit : area.cameraXMax, area.cameraYMin < 0f ? 8.3f : area.cameraYMin, area.cameraYMax < 0f ? cc.yLimit : area.cameraYMax);
    }
    private static Vector2 Within(Vector2 at, Vector4 l) => Inside(new Vector2(Mathf.Clamp(at.x, l.x, l.y), Mathf.Clamp(at.y, l.z, l.w)));

    /// When other rules apply the camera takes its time to follow them, as it does in the game. Not on arrival in a room.
    private static void Settle(Slot s, float dt) {
        var now = Limits(Area(s));
        s.Ruled += dt;
        if (s.Rules is { } was && was != now && s.Ruled > 0.6f) s.Ease += Within(s.Aim, was) - Within(s.Aim, now);
        s.Rules = now;
        s.Ease.x = Mathf.SmoothDamp(s.Ease.x, 0f, ref s.EaseVel.x, Mathf.Abs(s.Ease.x) > 9f ? 0.75f : 0.5f, float.MaxValue, dt);
        s.Ease.y = Mathf.SmoothDamp(s.Ease.y, 0f, ref s.EaseVel.y, Mathf.Abs(s.Ease.y) > 9f ? 0.75f : 0.5f, float.MaxValue, dt);
    }
    private static void Unrule(Slot s) { s.Rules = null; s.Ruled = 0f; s.Ease = s.EaseVel = Vector2.zero; }

    private static Vector2 Allowed(Slot s, Vector2 at, Slot looker) {
        var area = Area(s);
        var l = Limits(area);
        if (area != null) at = new Vector2(Mathf.Clamp(at.x, l.x, l.y), Mathf.Clamp(at.y, l.z, l.w));
        at = Inside(at);
        // As in the game, a look up or down goes to so far above or below the Knight, not so far from where the camera was.
        float look = looker.Look > 0f ? Mathf.Max(0f, looker.Focus.y + 6f - at.y) * looker.Look / 6f : looker.Look < 0f ? Mathf.Min(0f, looker.Focus.y - 6f - at.y) * -looker.Look / 6f : 0f;
        // It may leave the area, unless that says otherwise.
        if (area != null && look > 0f && area.preventLookUp) look = Mathf.Max(0f, Mathf.Min(look, l.w - at.y));
        if (area != null && look < 0f && area.preventLookDown) look = Mathf.Min(0f, Mathf.Max(look, l.z - at.y));
        at.y += look;
        return Inside(at) + s.Ease;
    }

    private static Vector2 Inside(Vector2 at) {
        var cc = GameCameras.instance.cameraController;
        return new Vector2(Mathf.Clamp(at.x, 14.6f, Mathf.Max(14.6f, cc.xLimit)), Mathf.Clamp(at.y, 8.3f, Mathf.Max(8.3f, cc.yLimit)));
    }

    /// The enlarged picture shows as little as possible from outside the room.
    private static Vector2 Fit(Vector2 at) {
        if (Zoom.Now <= 1.001f) return at;
        var cc = GameCameras.instance.cameraController;
        return new Vector2(Axis(at.x, 14.6f, cc.xLimit, HX), Axis(at.y, 8.3f, cc.yLimit, HY));
    }
    private static float Axis(float at, float min, float max, float half) {
        float extra = half * (Zoom.Now - 1f);
        return min + extra > max - extra ? (min + max) / 2f : Mathf.Clamp(at, min + extra, max - extra);
    }

    private static Vector2 Target(Slot s) {
        // While a view is shared its cameras must agree, so they average what each player's surroundings ask for.
        Vector2 ahead = Ahead(s); float total = 1f, far = 0f;
        mates.Clear();
        foreach (var o in Coop.Slots) {
            if (o == s || !o.HasAim) continue;
            Vector2 gap = o.Steady - s.Steady;
            float ratio = Mathf.Max(Mathf.Abs(gap.x) / (2 * ShiftX), Mathf.Abs(gap.y) / (2 * ShiftY)) / Zoom.Now;
            far = Mathf.Max(far, ratio);
            float w = 1f - Mathf.Clamp01((ratio - 1f) * 2f);
            if (w <= 0f) continue;
            ahead += Ahead(o) * w; total += w; mates.Add((o, w));
        }
        var aim = s.Aim + ahead / total * (1f - 0.7f * Mathf.Clamp01(far));
        // Only their own look up or down: where the screen is split, nobody else's should move it. One shared screen shows
        // the mean of these, which has everybody's look in it all the same.
        var target = Allowed(s, aim, s); float sum = 1f;
        foreach (var (o, w) in mates) { target += Allowed(o, aim, s) * w; sum += w; }
        return Fit(target / sum); // to come to rest at the edge of the room, not run into it
    }
    private static readonly List<(Slot, float)> mates = new();
    private static Vector2 Ahead(Slot s) => new(s.Ahead, 0f);

    // ---- combining them ------------------------------------------------------------------

    private static bool Differ(Slot a, Slot b) => (a.View - b.View).sqrMagnitude >= Same * Same;

    private static string leaving; // the room whose way out is being taken

    private static void Solve() {
        // On the way out the picture stays as it is while it fades. The game's own camera may well be somewhere else.
        if (gm.gameState == GameState.EXITING_LEVEL && leaving == null) leaving = gm.sceneName;
        if (leaving != null) {
            if (gm.gameState == GameState.EXITING_LEVEL && gm.sceneName == leaving) return;
            if (gm.gameState != GameState.EXITING_LEVEL) leaving = null;
        }
        var viewers = Viewers();
        empty = viewers.Count == 0;
        float dt = Time.deltaTime, raw = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        foreach (var s in Coop.Slots) {
            if (!viewers.Contains(s)) { s.HasAim = false; s.Group = 0; } else s.Focus = s.Hero.transform.position;
            float look = s.Alive ? s.Hero.cState.lookingUp ? 6f : s.Hero.cState.lookingDown ? -6f : 0f : 0f;
            s.Look = Mathf.MoveTowards(s.Look, look, dt * 60f);
            s.Looked = s.Look != 0f ? 1f : Mathf.MoveTowards(s.Looked, 0f, dt / 1.5f); // the camera takes a while to come back
            s.Ahead = Mathf.MoveTowards(s.Ahead, !s.Alive ? 0f : s.Hero.cState.facingRight ? 1f : -1f, dt * 6f);
            if (!s.HasAim) Unrule(s);
        }
        foreach (var s in viewers) Steadied(s, viewers, dt);
        Zoom.Update(viewers);
        var lead = viewers.Count > 0 ? viewers[0] : Coop.Slots[0];
        if (viewers.Count == 0 || viewers.Count == 1 && lead.Index == 0) {
            // Nobody to share with: the game's own camera.
            groups.Clear();
            foreach (var s in Coop.Slots) s.HasAim = false;
            lead = Coop.Slots[0];
            lead.Cam = game - holder.position; lead.Vel = Vector2.zero;
            See(lead, viewers.Count == 0 ? lead.Cam : Fit(lead.Cam), viewers.Count == 0 ? 0 : Alone, raw);
            settle = 0f;
        } else {
            Arrange(viewers);
            if (dt > 0f) {
                foreach (var s in viewers) Settle(s, dt);
                foreach (var s in viewers) {
                    var to = Target(s);
                    s.Cam.x = Mathf.SmoothDamp(s.Cam.x, to.x, ref s.Vel.x, 0.16f, 200f, dt);
                    // Up and down it takes its time over a hop, or it would bob with every one. The further behind, the quicker.
                    s.Cam.y = Mathf.SmoothDamp(s.Cam.y, to.y, ref s.Vel.y, Mathf.Lerp(0.35f, 0.12f, Mathf.InverseLerp(1.5f, 4.5f, Mathf.Abs(to.y - s.Cam.y))), 200f, dt);
                }
                foreach (var g in groups) {
                    var v = Vector2.zero;
                    foreach (var s in g.Members) v += s.Cam / g.Members.Count;
                    foreach (var s in g.Members) s.Cam += (v - s.Cam) * (1f - Mathf.Pow(0.001f, dt));
                }
            }
            foreach (var g in groups) { g.View = Vector2.zero; foreach (var s in g.Members) g.View += s.Cam / g.Members.Count; g.View = Fit(g.View); }
            float[] xs = Together(0, groups.ConvertAll(g => g.View.x), dt), ys = Together(1, groups.ConvertAll(g => g.View.y), dt);
            for (int i = 0; i < groups.Count; i++) groups[i].View = new Vector2(xs[i], ys[i]);
            PlaceGroups(raw);
        }

        // Parts of players who stop or start being shown shrink and grow.
        foreach (var s in Coop.Slots) s.Weight = Mathf.MoveTowards(s.Weight, viewers.Contains(s) || viewers.Count == 0 && s == lead ? 1f : 0f, 3.5f * raw);
        bool apart = false;
        foreach (var s in Coop.Slots) if (s != lead && (viewers.Contains(s) || Visible && s.Weight > 0f) && Differ(s, lead)) apart = true;
        if (viewers.Count == 0) apart = false;
        if (!apart) {
            Visible = false; slide = 0f; shown.Clear(); shown.Add(lead);
            foreach (var s in Coop.Slots) { s.View = lead.View; s.Weight = viewers.Contains(s) || s == lead ? 1f : 0f; }
        }
        foreach (var s in Coop.Slots)
            if (!viewers.Contains(s) && s != lead && (!Visible || s.Weight <= 0f)) { s.View = lead.View; s.Cam = lead.Cam; s.Vel = lead.Vel; s.Lag = lead.Lag; s.Mask = 0; s.Weight = 0f; }
        if (!apart) return;
        if (groups.Count > 0) PlaceSites(raw);
        Visible = true;
        shown.Clear();
        foreach (var s in Coop.Slots) if (s.Weight > 0f && !shown.Exists(o => !Differ(o, s))) shown.Add(s);
    }

    /// Shows a view. After a change of company the old one glides over instead of jumping.
    private static void See(Slot s, Vector2 view, int mask, float dt) {
        // With nobody to look at there is nothing to glide: what is left over from the last room would hold the camera near
        // where the player stood there.
        if (s.Mask != mask || mask == 0) { if (mask != 0 && (s.Mask != 0 || Visible)) s.Lag = s.View + (s.Step.sqrMagnitude < 4f ? s.Step : Vector2.zero) - view; else s.Lag = Vector2.zero; s.LagVel = Vector2.zero; s.Mask = mask; }
        if (dt > 0f) s.Lag = Vector2.SmoothDamp(s.Lag, Vector2.zero, ref s.LagVel, 0.2f, float.MaxValue, dt);
        if (s.Lag.sqrMagnitude < 0.0001f) s.Lag = s.LagVel = Vector2.zero;
        else {
            // Never so far behind that the player isn't in it.
            var p = OnScreen(s.Focus, view + s.Lag);
            s.Lag += new Vector2(p.x - Mathf.Clamp(p.x, -HX + 0.8f, HX - 0.8f), p.y - Mathf.Clamp(p.y, -HY + 0.8f, HY - 0.8f)) * Zoom.Now;
        }
        s.Step = view + s.Lag - s.View;
        s.View = view + s.Lag;
    }

    private const int Alone = 1 << Coop.Max; // the game's camera shows player 1 at another place than their part of a split screen would
    private static readonly float[,,] near = new float[2, Coop.Max, Coop.Max]; // how much two cameras are being held together, by axis and player

    /// Cameras that differ by very little along an axis are brought together on it. One never moves faster for it
    /// than it would by itself: whoever jumps would see the picture leap after them, and so would the other one.
    private static float[] Together(int axis, List<float> cams, float dt) {
        var order = new int[cams.Count]; var at = new float[cams.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => cams[a].CompareTo(cams[b]));
        float shift = 0f;
        if (!Plugin.Split.Value) { float mean = 0f; foreach (float c in cams) mean += c / cams.Count; for (int i = 0; i < at.Length; i++) at[i] = mean; return at; }
        for (int k = 1; k < order.Length; k++) {
            int a = groups[order[k - 1]].Members[0].Id, b = groups[order[k]].Members[0].Id;
            float gap = cams[order[k]] - cams[order[k - 1]];
            ref float held = ref near[axis, Mathf.Min(a, b), Mathf.Max(a, b)];
            held = Visible ? Mathf.MoveTowards(held, gap < Tolerance ? 1f : 0f, 3f * dt) : 1f;
            at[order[k]] = at[order[k - 1]] + gap - held * (gap < 2f * Tolerance ? gap - gap * gap / (4f * Tolerance) : Tolerance);
        }
        // Whoever looks up or down does the giving way, so the others stay where they are.
        float all = 0f;
        for (int i = 0; i < at.Length; i++) {
            float w = 1f;
            if (axis == 1) foreach (var s in groups[i].Members) w = Mathf.Min(w, 1f - s.Looked);
            w = Mathf.Max(w, 0.001f); shift += (cams[i] - at[i]) * w; all += w;
        }
        shift /= all;
        for (int i = 0; i < at.Length; i++) at[i] += shift;
        return at;
    }

    /// Where the groups' parts of the screen go, and what they show.
    private static void PlaceGroups(float dt) {
        if (groups.Count != lastCount) settle = 0f;
        lastCount = groups.Count;
        settle = Mathf.MoveTowards(settle, 1f, 3f * dt);
        foreach (var g in groups) {
            // Whatever the room's camera rules say, players must be on the screen.
            float l = 0, r = 0, b = 0, t = 0, ex = HX - 1f, ey = HY - 1f;
            foreach (var s in g.Members) { var p = OnScreen(s.Focus, g.View); l = Mathf.Min(l, p.x + ex); r = Mathf.Max(r, p.x - ex); b = Mathf.Min(b, p.y + ey); t = Mathf.Max(t, p.y - ey); }
            g.View += new Vector2(l + r, t + b) * Zoom.Now;
        }
        if (groups.Count == 1) groups[0].Site = Vector2.zero;
        if (groups.Count == 2) {
            var a = groups[0]; var b = groups[1];
            float want = Plugin.Line.Value == Divider.Straight ? Straight(b.View - a.View) : Diagonal(b.Center - a.Center);
            angle = Visible && settle > 0.2f ? Mathf.MoveTowardsAngle(angle * Mathf.Rad2Deg, want * Mathf.Rad2Deg, dt * 520f) * Mathf.Deg2Rad : want;
            var n = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            // Near the edge of a room a camera can't centre its player. Give way with the divider first.
            float low = float.MinValue, high = float.MaxValue, lowA = float.MaxValue, highB = float.MinValue;
            float ma = Mathf.Lerp(Margin, Footing, -n.y), mb = Mathf.Lerp(Margin, Footing, n.y); // n points from a to b
            foreach (var s in a.Members) { float d = Vector2.Dot(OnScreen(s.Focus, a.View), n); low = Mathf.Max(low, Mathf.Max(d + Margin, Vector2.Dot(OnScreen(s.Steady, a.View), n) + ma)); lowA = Mathf.Min(lowA, d); }
            foreach (var s in b.Members) { float d = Vector2.Dot(OnScreen(s.Focus, b.View), n); high = Mathf.Min(high, Mathf.Min(d - Margin, Vector2.Dot(OnScreen(s.Steady, b.View), n) - mb)); highB = Mathf.Max(highB, d); }
            float to = Mathf.Clamp(low <= high ? Mathf.Clamp(0f, low, high) : (low + high) / 2f, -HY, HY);
            // But leave both sides wide enough for everybody in them.
            float edge = HX * Mathf.Abs(n.x) + HY * Mathf.Abs(n.y) - 0.6f, least = low - lowA - edge, most = edge - (highB - high);
            to = least <= most ? Mathf.Clamp(to, least, most) : (least + most) / 2f;
            // Not far off the middle, or one of them is left with a strip, and gently: it is the views that give way then.
            float off = (edge + 0.6f) * 0.15f;
            to = Mathf.Clamp(to, -off, off);
            slide = Visible ? Mathf.SmoothDamp(slide, to, ref sliding, 0.3f, float.MaxValue, Mathf.Max(dt, 0.0001f)) : to;
            if (!Visible) sliding = 0f;
            a.Site = n * (slide - 5.4f); b.Site = n * (slide + 5.4f);
        }
        // And only then with the view.
        for (int round = 0; round < 8 && groups.Count > 1; round++) foreach (var g in groups) {
            Vector2 push = Vector2.zero;
            foreach (var s in g.Members) {
                Vector2 p = OnScreen(s.Focus, g.View), need = Vector2.zero;
                if (grid) need = new Vector2(p.x - Mathf.Clamp(p.x, g.Cell.xMin + Margin, g.Cell.xMax - Margin), p.y - Mathf.Clamp(p.y, g.Cell.yMin + Margin, g.Cell.yMax - Margin));
                else foreach (var o in groups) {
                    if (o == g) continue;
                    float apart = (o.Site - g.Site).magnitude;
                    if (apart <= 0.1f) continue;
                    float least = groups.Count == 2 ? Mathf.Lerp(Margin, Footing, (g.Site.y - o.Site.y) / apart) : Margin;
                    Vector2 q = OnScreen(s.Steady, g.View); // the footing is for where they stand: a hop must not drag the view along
                    float lack = Mathf.Max(Margin - Inside(p), least - Inside(q));
                    float Inside(Vector2 at) => ((at - o.Site).sqrMagnitude - (at - g.Site).sqrMagnitude) / (2f * apart);
                    if (lack > need.magnitude) need = (o.Site - g.Site) / apart * lack;
                }
                if (need.sqrMagnitude > push.sqrMagnitude) push = need;
            }
            g.View += push * Zoom.Now;
        }
        foreach (var g in groups) {
            int mask = 0;
            foreach (var s in g.Members) mask |= 1 << s.Id;
            foreach (var s in g.Members) See(s, g.View, mask, dt);
        }
    }

    private static void PlaceSites(float dt) {
        float follow = !Visible ? 1f : 1f - Mathf.Pow(1f - (groups.Count > 2 ? 0.12f + 0.13f * settle : 0.15f + 0.84f * settle * settle), dt * 60f);
        foreach (var g in groups) {
            // While members still see different pictures, each needs a part of their own.
            float spread = 0f;
            foreach (var s in g.Members) spread = Mathf.Max(spread, (s.View - g.Members[0].View).magnitude);
            foreach (var s in g.Members) s.Site += (g.Site + (s.Steady - g.Center) / Zoom.Now * Mathf.Clamp01(spread / 2.2f) - s.Site) * follow;
        }
    }

    private static Vector2 OnScreen(Vector2 at, Vector2 view) => (at - view) / Zoom.Now;
    private static float Handicap(Slot s) => (1f - s.Weight) * Gone;

    /// How far a point of the screen is on s's side of the border between s and o; negative on the other.
    private static float Side(Slot s, Slot o, Vector2 p) {
        float apart = (s.Site - o.Site).magnitude;
        if (apart < 0.001f) return 99f;
        return ((p - o.Site).sqrMagnitude + Handicap(o) - (p - s.Site).sqrMagnitude - Handicap(s)) / (2f * apart);
    }

    /// How far a player is inside a part of the screen that shows them; negative when they can't be seen anywhere.
    public static float Room(Slot s) {
        float best = float.MinValue;
        Vector2 at = s.Hero.transform.position;
        foreach (var o in Coop.Slots) if (o == s || Visible && o.Weight > 0f) {
            Vector2 p = OnScreen(at, o.View);
            float room = Mathf.Min(HX - Mathf.Abs(p.x), HY - Mathf.Abs(p.y));
            if (Visible) {
                if (grid) { if (groups.Find(g => g.Members.Contains(o)) is { } g) room = Mathf.Min(room, Mathf.Min(Mathf.Min(p.x - g.Cell.xMin, g.Cell.xMax - p.x), Mathf.Min(p.y - g.Cell.yMin, g.Cell.yMax - p.y))); }
                else foreach (var x in Coop.Slots) if (x != o && x.Weight > 0f && Differ(o, x)) room = Mathf.Min(room, Side(o, x, p));
            }
            best = Mathf.Max(best, room);
        }
        return best;
    }

    private static float Straight(Vector2 diff) {
        float ax = Mathf.Abs(diff.x) / ShiftX, ay = Mathf.Abs(diff.y) / ShiftY;
        if (!Visible) vertical = ax >= ay;
        else if (vertical ? ay > ax * 1.4f : ax > ay * 1.4f) vertical = !vertical;
        return vertical ? (diff.x >= 0 ? 0f : Mathf.PI) : (diff.y >= 0 ? Mathf.PI / 2f : -Mathf.PI / 2f);
    }

    /// The divider is perpendicular to the direction from one player to the other, so it always
    /// says where the partner is. Around the axes there is a dead zone of 15 degrees; the angles between
    /// are stretched to fill the rest, so the line leaves and enters it without a jump.
    private static float Diagonal(Vector2 gap) {
        const float quarter = Mathf.PI / 2f, snap = Mathf.PI / 12f;
        float dir = Mathf.Atan2(gap.y, gap.x), axis = Mathf.Round(dir / quarter) * quarter;
        float off = dir - axis, over = Mathf.Abs(off) - snap;
        return over <= 0f ? axis : axis + Mathf.Sign(off) * over * (quarter / 2f) / (quarter / 2f - snap);
    }

    // ---- drawing -------------------------------------------------------------------------

    /// The game's own scripts should find the camera where they left it.
    public static void GiveBack() {
        // If it isn't where we put it, the game has placed it anew in the meantime, as it does once for cutscenes.
        if (moved && main != null && (Vector2) main.transform.position == placed) main.transform.position = game;
        moved = false;
    }
    private static Vector2 placed;
    private static bool empty; // nobody to look at

    private static readonly List<RenderTexture> pictures = new();
    private static Vector3 vignette = Vector3.zero; // its normal size

    public static void Frame() {
        Look.Restore();
        if (!Coop.Joined || gm == null || GameCameras.instance == null) { Release(); return; }
        Find();
        if (main == null || Coop.Slots[0].Hero == null) return;
        HX = HY * main.aspect;
        if (!moved) game = main.transform.position;
        Solve();
        Look.Paint();
        Lights();
        Ours = true;
        var gc = GameCameras.instance;
        gc.tk2dCam.ZoomFactor = Zoom.Factor;
        Camera blur = null, dark = null;
        foreach (Transform t in main.transform) {
            var c = t.GetComponent<Camera>();
            if (c == null) continue;
            c.fieldOfView = Zoom.Fov;
            if (t.name == "BlurCamera") blur = c; else if (c.GetComponent<DarknessCameraEffect>() != null) dark = c;
        }
        if (Visible) {
            int w = main.pixelWidth, h = main.pixelHeight;
            var was = main.targetTexture;
            Rendering = true;
            try {
                for (int i = 1; i < shown.Count; i++) {
                    while (pictures.Count < i) pictures.Add(null);
                    var p = pictures[i - 1];
                    if (p == null || p.width != w || p.height != h) {
                        if (p != null) { p.Release(); UnityEngine.Object.Destroy(p); }
                        pictures[i - 1] = p = new RenderTexture(w, h, 24, RenderTextureFormat.Default) { name = "SplitScreen" + i };
                    }
                    Place(shown[i]);
                    if (dark != null && dark.isActiveAndEnabled) dark.Render();
                    if (blur != null && blur.isActiveAndEnabled) blur.Render();
                    main.targetTexture = p;
                    main.Render();
                }
            } finally { main.targetTexture = was; Rendering = false; }
        }
        Place(shown.Count > 0 ? shown[0] : Coop.Slots[0]);
        compositor.Follow(main, hud);
    }

    /// The room sets the brightness of player 1's light only. The others' follow it, and don't add up in a crowd.
    private static void Lights() {
        var first = Coop.Slots[0].Hero.heroLight;
        if (first == null) return;
        for (int i = 1; i < Coop.Slots.Count; i++) {
            var s = Coop.Slots[i];
            if (s.Hero == null || s.Hero.heroLight == null) continue;
            float alone = s.InPlay || s.State == Presence.Waiting ? 1f : 0f;
            for (int j = 0; j < i; j++) if (Coop.Slots[j].Hero != null && Coop.Slots[j].State is Presence.Active or Presence.Waiting) alone = Mathf.Min(alone, Mathf.Clamp01((Vector2.Distance(Coop.Slots[j].Hero.transform.position, s.Hero.transform.position) - 2f) / 8f));
            var c = first.color;
            s.Hero.heroLight.color = new Color(c.r, c.g, c.b, c.a * alone);
        }
    }

    private static void Place(Slot s) {
        main.transform.position = new Vector3(s.View.x + holder.position.x, s.View.y + holder.position.y, game.z);
        moved = true; placed = main.transform.position;
        // The dark rim around a Knight is a picture the size of the screen. One per view, in the middle of those who share it.
        Vector2 low = s.Focus, high = s.Focus; int n = 0;
        foreach (var o in Coop.Slots) if (o.Weight > 0f) {
            if (!Differ(o, s)) n++;
            // As the pictures part it draws in little by little: half of the screen would go dark at once.
            var at = Vector2.Lerp(o.Focus, s.Focus, Differ(o, s) ? (o.View - s.View).magnitude / HX : 0f);
            low = Vector2.Min(low, at); high = Vector2.Max(high, at);
        }
        var mid = (low + high) / 2f;
        foreach (var o in Coop.Slots) {
            if (o.Hero == null || o.Hero.vignette == null) continue;
            var t = o.Hero.vignette.transform;
            if (vignette == Vector3.zero) vignette = t.localScale;
            if (o.Index > 0) {
                // With the black frame that surrounds it far out: it would cover the others' views.
                if (o.Rim == null || o.Rim.Length == 0 || o.Rim[0] == null) o.Rim = t.GetComponentsInChildren<Renderer>(true);
                foreach (var r in o.Rim) if (r != null) r.enabled = false;
                continue;
            }
            bool alone = !Coop.Joined || n == 0 || empty; // in cutscenes it stays with the Knight, who is far away
            t.position = alone ? new Vector3(o.Hero.transform.position.x, o.Hero.transform.position.y, t.position.z) : new Vector3(mid.x, mid.y, t.position.z);
            t.localScale = vignette * Zoom.Now;
        }
    }

    private static void Release() {
        if (!Ours) return;
        Ours = Visible = false;
        GiveBack();
        if (GameCameras.instance != null) GameCameras.instance.tk2dCam.ZoomFactor = 1f;
        if (main != null) foreach (Transform t in main.transform) if (t.GetComponent<Camera>() is { } c) c.fieldOfView = Zoom.BaseFov;
        var h = HeroController.UnsafeInstance;
        if (h != null && h.vignette != null && vignette != Vector3.zero) { h.vignette.transform.localScale = vignette; h.vignette.transform.position = new Vector3(h.transform.position.x, h.transform.position.y, h.vignette.transform.position.z); }
        foreach (var p in pictures) if (p != null) { p.Release(); UnityEngine.Object.Destroy(p); }
        pictures.Clear();
    }

    /// Lays the other views' parts and the dividers over the first view, below the HUD.
    private class Compositor : MonoBehaviour {
        private Camera cam; private Material picture, plain;
        private readonly List<Vector2> shape = new(), next = new();

        private void Awake() {
            cam = gameObject.AddComponent<Camera>();
            cam.cullingMask = 0; cam.clearFlags = CameraClearFlags.Nothing; cam.orthographic = true; cam.depth = 60; cam.enabled = false; cam.useOcclusionCulling = false;
            picture = new Material(Shader.Find("Hidden/BlitCopy")) { hideFlags = HideFlags.HideAndDontSave };
            plain = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            plain.SetInt("_Cull", 0); plain.SetInt("_ZWrite", 0); plain.SetInt("_ZTest", 8);
        }

        public void Follow(Camera main, Camera hud) { cam.rect = main.rect; cam.targetTexture = main.targetTexture; cam.enabled = Visible; }

        private static Vector2 Unit(Vector2 p) => new((p.x / HX + 1f) / 2f, (p.y / HY + 1f) / 2f);

        private void OnPostRender() {
            if (!Visible || shown.Count < 2) return;
            GL.PushMatrix(); GL.LoadOrtho();
            if (grid) foreach (var g in groups) { Box(g.Cell); Fill(shown.FindIndex(o => !Differ(o, g.Members[0]))); }
            else foreach (var s in Coop.Slots) if (s.Weight > 0f) { Part(s); Fill(shown.FindIndex(o => !Differ(o, s))); }
            plain.SetPass(0);
            GL.Begin(GL.TRIANGLES);
            if (grid) foreach (var g in groups) {
                if (g.Cell.xMax < HX - 0.1f) Line(new Vector2(g.Cell.xMax, g.Cell.yMin), new Vector2(g.Cell.xMax, g.Cell.yMax), 1f);
                if (g.Cell.yMin > -HY + 0.1f) Line(new Vector2(g.Cell.xMin, g.Cell.yMin), new Vector2(g.Cell.xMax, g.Cell.yMin), 1f);
            } else foreach (var s in Coop.Slots) if (s.Weight > 0f) {
                Part(s);
                foreach (var o in Coop.Slots) if (o.Index > s.Index && o.Weight > 0f && Differ(s, o))
                    for (int i = 0; i < shape.Count; i++) {
                        var a = shape[i]; var b = shape[(i + 1) % shape.Count];
                        if ((a - b).sqrMagnitude > 1e-6f && Mathf.Abs(Side(s, o, a)) < 0.01f && Mathf.Abs(Side(s, o, b)) < 0.01f) Line(a, b, Mathf.Clamp01((s.View - o.View).magnitude / 2.2f));
                    }
            }
            GL.End();
            GL.PopMatrix();
        }

        private void Box(Rect r) { shape.Clear(); shape.Add(new(r.xMin, r.yMin)); shape.Add(new(r.xMax, r.yMin)); shape.Add(new(r.xMax, r.yMax)); shape.Add(new(r.xMin, r.yMax)); }

        /// The screen, cut down to the points closest to this player's site.
        private void Part(Slot s) {
            Box(new Rect(-HX, -HY, 2 * HX, 2 * HY));
            foreach (var o in Coop.Slots) {
                if (o == s || o.Weight <= 0f) continue;
                if ((s.Site - o.Site).magnitude < 0.001f) continue;
                next.Clear();
                for (int i = 0; i < shape.Count; i++) {
                    var a = shape[i]; var b = shape[(i + 1) % shape.Count];
                    float da = Side(s, o, a), db = Side(s, o, b);
                    if (da >= 0f) next.Add(a);
                    if (da > 0f && db < 0f || da < 0f && db > 0f) next.Add(Vector2.Lerp(a, b, da / (da - db)));
                }
                shape.Clear(); shape.AddRange(next);
            }
        }

        private void Fill(int view) {
            if (view <= 0 || shape.Count < 3) return; // the first view is already there
            picture.mainTexture = pictures[view - 1];
            picture.SetPass(0);
            GL.Begin(GL.TRIANGLES);
            for (int i = 1; i + 1 < shape.Count; i++) foreach (var p in new[] { shape[0], shape[i], shape[i + 1] }) { var u = Unit(p); GL.TexCoord2(u.x, u.y); GL.Vertex3(u.x, u.y, 0f); }
            GL.End();
        }

        private static void Line(Vector2 a, Vector2 b, float alpha) {
            var d = (b - a).normalized; var n = new Vector2(-d.y, d.x) * 0.06f;
            a -= d * 0.06f; b += d * 0.06f;
            GL.Color(new Color(0f, 0f, 0f, alpha));
            foreach (var p in new[] { a - n, b - n, b + n, a - n, b + n, a + n }) { var u = Unit(p); GL.Vertex3(u.x, u.y, 0f); }
        }
    }

    // ---- the game's side -------------------------------------------------------------------

    [HarmonyPatch(typeof(CameraRenderScaled), "OnPreCull")]
    private static class ScaledPatch { private static bool Prefix() => !Rendering; }

    /// Areas with camera rules count for whoever is in them.
    [HarmonyPatch(typeof(CameraLockArea), nameof(CameraLockArea.OnTriggerEnter2D))]
    private static class LockEnter { private static bool Prefix(CameraLockArea __instance, Collider2D otherCollider) => Enter(__instance, otherCollider); }
    [HarmonyPatch(typeof(CameraLockArea), nameof(CameraLockArea.OnTriggerStay2D))]
    private static class LockStay { private static bool Prefix(CameraLockArea __instance, Collider2D otherCollider) => Enter(__instance, otherCollider); }
    [HarmonyPatch(typeof(CameraLockArea), nameof(CameraLockArea.OnTriggerExit2D))]
    private static class LockExit {
        private static bool Prefix(CameraLockArea __instance, Collider2D otherCollider) {
            if (!Coop.Joined || !otherCollider.CompareTag("Player") || Coop.Of(otherCollider.transform) is not { } s) return true;
            s.Locks.Remove(__instance);
            return s.Index == 0;
        }
    }
    private static bool Enter(CameraLockArea area, Collider2D other) {
        if (!Coop.Joined || !other.CompareTag("Player") || Coop.Of(other.transform) is not { } s) return true;
        if (!s.Locks.Contains(area) && area.IsInApplicableGameState()) { area.ValidateBounds(); s.Locks.Add(area); }
        return s.Index == 0;
    }
}

/// How much of the level is visible. All views share one zoom, so players look the same size
/// everywhere and a shared view can still split without a jump.
public static class Zoom {
    public const float Max = 2.5f, BaseFov = 24f;
    public static float Now { get; private set; } = 1f;
    private static float auto = 1f, manual = 1f, hold;

    public static float Fov => 2f * Mathf.Atan(Now * Mathf.Tan(BaseFov / 2f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
    public static float Factor => BaseFov / Fov;
    public static void Reset() { auto = manual = Now = 1f; hold = 0f; }

    public static void Update(List<Slot> viewers) {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (GameManager.UnsafeInstance.gameState == GameState.PAUSED) return;
        if (viewers.Count > 0) Control(dt);
        float need = Plugin.DynamicZoom.Value ? Need(viewers) : 1f;
        // Out at once, since somebody is about to leave the picture. Back in late and slowly, so it doesn't pump with every jump.
        if (need >= auto) { auto = Mathf.MoveTowards(auto, need, 2.5f * dt); hold = 0.6f; }
        else if ((hold -= dt) <= 0f || viewers.Count < 2) auto = Mathf.MoveTowards(auto, need, Mathf.Max((auto - need) * (1f - Mathf.Pow(0.15f, dt)), 0.08f * dt));
        float want = viewers.Count == 0 ? 1f : Mathf.Clamp(auto * manual, 1f, Max);
        Now = Mathf.Abs(want - Now) > 0.1f ? Mathf.MoveTowards(Now, want, 4f * dt) : want;
    }

    /// The zoom that keeps everybody in one view, or as far as it goes before the view splits.
    private static float Need(List<Slot> viewers) {
        if (viewers.Count < 2) return 1f;
        float l = float.MaxValue, r = float.MinValue, b = float.MaxValue, t = float.MinValue;
        foreach (var s in viewers) { l = Mathf.Min(l, s.Steady.x); r = Mathf.Max(r, s.Steady.x); b = Mathf.Min(b, s.Steady.y); t = Mathf.Max(t, s.Steady.y); }
        // Along an axis where the whole room is visible there is nothing to gain.
        var cc = GameCameras.instance.cameraController;
        float x = Mathf.Min((r - l) * 1.04f / Views.HX, cc.sceneWidth / (2 * Views.HX)), y = Mathf.Min((t - b) * 1.04f / Views.HY, cc.sceneHeight / (2 * Views.HY));
        return Mathf.Clamp(Mathf.Max(x, y), 1f, !Plugin.Split.Value ? Max : viewers.Count > 2 ? 2f : 1.5f);
    }

    private static void Control(float dt) {
        if (Input.GetKeyDown(Plugin.ZoomReset.Value)) manual = 1f;
        float dir = (Input.GetKey(Plugin.ZoomOut.Value) ? 1f : 0f) - (Input.GetKey(Plugin.ZoomIn.Value) ? 1f : 0f);
        foreach (var d in Controls.Used()) {
            if (d.RightStickButton.WasPressed) manual = 1f;
            if (Mathf.Abs(d.RightStick.Y) > 0.6f && Mathf.Abs(d.RightStick.X) < 0.5f) dir -= Mathf.Sign(d.RightStick.Y);
        }
        // Stay where it has an effect, so turning back works at once.
        if (dir != 0f) manual = Mathf.Clamp(manual * Mathf.Pow(2.2f, Mathf.Clamp(dir, -1f, 1f) * dt), 1f / auto, Max / auto);
    }
}
