using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using BepInEx;
using InControl;
using UnityEngine;

namespace SplitScreenHarness;

/// Development only. Does nothing unless $HKSS_PORT is set. Takes one command per line on a
/// localhost socket: the path of a compiled snippet, whose static Run() is called in the game.
/// Run may return a value, or an IEnumerator that runs as a coroutine and calls Harness.Reply.
[BepInPlugin("splitscreen.harness", "Split Screen Harness", "0.1.0")]
public class Harness : BaseUnityPlugin {
    public static Harness Instance;
    public static readonly List<FakePad> Pads = new();
    public static bool AllowRealPads = Environment.GetEnvironmentVariable("HKSS_REAL") == "1";
    public static readonly List<string> Errors = new(); // exceptions the game logged
    private static readonly BlockingCollection<(string line, Action<string> reply)> queue = new();
    private static Action<string> replyTo;
    private const char LineBreak = (char) 1; // stands for a line break inside a reply

    private void Awake() {
        Instance = this;
        if (!int.TryParse(Environment.GetEnvironmentVariable("HKSS_PORT"), out int port)) { enabled = false; return; }
        DontDestroyOnLoad(gameObject);
        Application.runInBackground = true;
        AudioListener.volume = 0f;
        StateError.Install();
        Application.logMessageReceived += (msg, stack, type) => {
            if (type == LogType.Exception && Errors.Count < 200) Errors.Add(msg + "\n" + stack);
        };
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        new Thread(() => { while (true) { var c = listener.AcceptTcpClient(); new Thread(() => Serve(c)) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start();
        Logger.LogInfo("harness listening on " + port);
    }

    private static void Serve(TcpClient client) {
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream);
        using var writer = new StreamWriter(stream) { AutoFlush = true };
        string line;
        while ((line = reader.ReadLine()) != null) {
            using var done = new ManualResetEventSlim();
            string answer = null;
            queue.Add((line, r => { answer = r; done.Set(); }));
            done.Wait();
            writer.WriteLine((answer ?? "null").Replace("\r", "").Replace('\n', LineBreak));
        }
    }

    public static void Reply(object o) { var r = replyTo; replyTo = null; r?.Invoke(o?.ToString()); }

    private void Update() {
        AudioListener.volume = 0f;
        InputManager.SuspendInBackground = false;
        if (!AllowRealPads) foreach (var d in new List<InputDevice>(InputManager.Devices)) if (d is not FakePad) InputManager.DetachDevice(d);
        if (replyTo != null || !queue.TryTake(out var item)) return;
        replyTo = item.reply;
        try {
            var asm = Assembly.Load(File.ReadAllBytes(item.line));
            MethodInfo run = null;
            foreach (var t in asm.GetTypes()) run ??= t.GetMethod("Run", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var r = run.Invoke(null, null);
            if (r is IEnumerator e) StartCoroutine(Guard(e)); else Reply(r);
        } catch (Exception e) { Reply("EXCEPTION " + (e.InnerException ?? e)); }
    }

    private static IEnumerator Guard(IEnumerator e) {
        while (true) {
            object cur;
            try { if (!e.MoveNext()) break; cur = e.Current; }
            catch (Exception x) { Reply("EXCEPTION " + x); yield break; }
            yield return cur;
        }
        Reply("done");
    }

    public static FakePad AddPad() { var p = new FakePad(Pads.Count); Pads.Add(p); InputManager.AttachDevice(p); return p; }

    /// Screenshot of the finished frame. Use as: yield return Harness.Shot(path);
    public static IEnumerator Shot(string path) {
        // Fails when something else, like the live view, takes one in the same frame.
        for (int i = 0; i < 10; i++) {
            yield return new WaitForEndOfFrame();
            byte[] png = null;
            try { var t = ScreenCapture.CaptureScreenshotAsTexture(); if (t != null) { png = ImageConversion.EncodeToPNG(t); Destroy(t); } } catch (ArgumentException) { }
            if (png == null) continue;
            File.WriteAllBytes(path, png);
            yield break;
        }
    }
}

/// A virtual controller. Buttons: A jump, X attack, B cast, RT dash, LT super dash, Y dream nail, S start, K back, L quick cast, M map
public class FakePad : InputDevice {
    public float X, Y, RX, RY; public string Held = "";
    private static readonly (char c, InputControlType t)[] map = {
        ('A', InputControlType.Action1), ('B', InputControlType.Action2), ('X', InputControlType.Action3), ('Y', InputControlType.Action4),
        ('D', InputControlType.RightTrigger), ('U', InputControlType.LeftTrigger), ('L', InputControlType.RightBumper), ('M', InputControlType.LeftBumper),
        ('S', InputControlType.Start), ('K', InputControlType.Back), ('R', InputControlType.RightStickButton), ('8', InputControlType.DPadUp), ('2', InputControlType.DPadDown) };

    public FakePad(int n) : base("Test Pad " + n) {
        DeviceClass = InputDeviceClass.Controller; DeviceStyle = InputDeviceStyle.Xbox360;
        foreach (var (_, t) in map) AddControl(t, t.ToString());
        AddControl(InputControlType.LeftStickLeft, "LL"); AddControl(InputControlType.LeftStickRight, "LR");
        AddControl(InputControlType.LeftStickUp, "LU"); AddControl(InputControlType.LeftStickDown, "LD");
        AddControl(InputControlType.RightStickLeft, "RL"); AddControl(InputControlType.RightStickRight, "RR");
        AddControl(InputControlType.RightStickUp, "RU"); AddControl(InputControlType.RightStickDown, "RD");
    }

    public void Set(float x, float y, string held = "") { X = x; Y = y; Held = held; }

    public override void Update(ulong tick, float dt) {
        foreach (var (c, t) in map) UpdateWithState(t, Held.IndexOf(c) >= 0, tick, dt);
        UpdateLeftStickWithValue(new Vector2(X, Y), tick, dt);
        UpdateRightStickWithValue(new Vector2(RX, RY), tick, dt);
    }
}
