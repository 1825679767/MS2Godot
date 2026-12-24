using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/handheld_preset.tscn, in a user folder of its own: it writes user://settings.cfg) of the
/// handheld preset and the idle frame cap through the store the options page uses.
/// The preset puts its values in force at once, leaves the stored ones as they are, locks the rows it holds, keeps holding
/// after a save of another row and after a reload from disk, and gives every value back when it goes off.
/// The idle cap comes after the minutes, leaves with the first key, mouse or pad event before the next frame, is not lifted
/// by a pad stick at rest, and goes when the option goes off.
/// Quits with 0 when all of that holds, else 1.
/// </summary>
public partial class HandheldPresetCheck : Node
{
    int failures;
    long clock;

    void Want<T>(string what, T got, T want)
    {
        if (EqualityComparer<T>.Default.Equals(got, want)) return;
        failures++;
        GD.Print($"handheld preset: FAIL {what}: {got}, want {want}");
    }

    static string Stored(string key)
    {
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        return cfg.GetValue("render", key, "missing").AsString();
    }

    public override void _Ready()
    {
        Fresh();
        try { Preset(); Idle(); }
        catch (Exception e) { failures++; GD.Print("handheld preset: FAIL " + e); }
        IdleFrameCapHost.TestClock = null;
        GD.Print($"handheld preset: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    /// <summary>Nothing stored by a run before this one: a stored idle cap of 0 is the player's own "off".</summary>
    static void Fresh()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(Settings.UserConfig) != Error.Ok || !cfg.HasSection("render")) return;
        cfg.EraseSection("render");
        cfg.Save(Settings.UserConfig);
        Settings.ReloadFromDisk();
    }

    static KeyValuePair<string, bool>[] Bool(string key, bool on) => new KeyValuePair<string, bool>[] { new(key, on) };
    static KeyValuePair<string, int>[] Int(string key, int v) => new KeyValuePair<string, int>[] { new(key, v) };

    void Preset()
    {
        var store = new ExperimentalOptions { PathTracingDevice = () => true, RayQueryDevice = () => true };
        store.SaveInts(Int("frame_limit", 144));
        store.SaveInts(Int("view_distance", 200));
        store.SaveInts(Int("screen_aa", RenderFilterOptions.ScreenAaFxaa));
        store.SaveInts(Int("bg_frame_limit", 60));
        store.Save(Bool("rt_ao", true));
        store.Save(Bool("path_tracing", true));
        store.SaveChoiceValues(new KeyValuePair<string, string>[] { new("fsr", "off") });
        float own = Settings.Fsr;
        int lamps = Settings.LampShadows;

        void Off(string when)
        {
            Want(when + ": MaxFps", Engine.MaxFps, 144);
            Want(when + ": view distance", Settings.ViewDistance, 200);
            Want(when + ": screen AA", Settings.ScreenAaMode, RenderFilterOptions.ScreenAaFxaa);
            Want(when + ": background limit", Settings.BgFrameLimit, 60);
            Want(when + ": background limit on", Settings.BgFrameLimitOn, false);
            Want(when + ": rt_ao", Settings.RtAo, true);
            Want(when + ": path tracing next start", Settings.PathTracingNextStart, true);
            Want(when + ": fsr", Settings.Fsr, own);
            Want(when + ": 3D scale", GetTree().Root.Scaling3DScale, own);
            Want(when + ": lamp shadows", Settings.LampShadows, lamps);
            Want(when + ": idle cap", Settings.IdleFrameCap, 0);
            Want(when + ": lock", store.Lock("frame_limit"), null);
        }
        void On(string when)
        {
            Want(when + ": MaxFps", Engine.MaxFps, 30);
            Want(when + ": view distance", Settings.ViewDistance, 100);
            Want(when + ": screen AA", Settings.ScreenAaMode, 0);
            Want(when + ": background limit", Settings.BgFrameLimit, 15);
            Want(when + ": background limit on", Settings.BgFrameLimitOn, true);
            Want(when + ": rt_ao", Settings.RtAo, false);
            Want(when + ": path tracing next start", Settings.PathTracingNextStart, false);
            Want(when + ": fsr is smaller", Settings.Fsr < own, true);
            Want(when + ": 3D scale", GetTree().Root.Scaling3DScale, Settings.Fsr);
            Want(when + ": lamp shadows", Settings.LampShadows, 0);
            Want(when + ": idle cap", Settings.IdleFrameCap, HandheldPreset.IdleMinutes);
            foreach (var key in HandheldPreset.Keys)
                if (key != "lamp_shadows") Want($"{when}: lock of {key}", store.Lock(key), HandheldPreset.LockNote);   // lamp shadows have no row
            Want(when + ": the switch itself is free", store.Lock(HandheldPreset.Key), null);
            Want(when + ": stored frame limit", Stored("frame_limit"), "144");
            Want(when + ": stored fsr", Stored("fsr"), "off");
            Want(when + ": stored view distance", Stored("view_distance"), "200");
        }

        Off("before");
        store.Save(Bool(HandheldPreset.Key, true));
        On("on");
        store.SaveInts(Int("anisotropic", 8));
        On("another row stored");
        Settings.ReloadFromDisk();
        On("reloaded");
        store.Save(Bool(HandheldPreset.Key, false));
        Off("off again");
    }

    void Idle()
    {
        var store = new ExperimentalOptions();
        IdleFrameCapHost.TestClock = () => clock;
        IdleFrameCapHost.Ensure(this);
        var host = GetNode<IdleFrameCapHost>("IdleFrameCap");
        void Later(int minutes) { clock += minutes * 60_000L; host.Look(); }
        void Send(InputEvent e) { Input.ParseInputEvent(e); Input.FlushBufferedEvents(); }

        host.Look();
        Later(30);
        Want("option off", IdleFrameCapHost.IsIdle, false);
        store.SaveInts(Int(IdleFrameCap.Key, 5));
        host.Look();
        Later(4);
        Want("after 4 minutes", Engine.MaxFps, 144);
        Later(1);
        Want("after 5 minutes", Engine.MaxFps, IdleFrameCap.Fps);

        var events = new (string What, InputEvent Down, InputEvent Up)[]
        {
            ("key", new InputEventKey { Keycode = Key.F13, PhysicalKeycode = Key.F13, Pressed = true }, new InputEventKey { Keycode = Key.F13, PhysicalKeycode = Key.F13 }),
            ("mouse move", new InputEventMouseMotion { Position = new(5, 5), Relative = new(1, 0) }, null),
            ("pad button", new InputEventJoypadButton { ButtonIndex = JoyButton.Misc1, Pressed = true }, new InputEventJoypadButton { ButtonIndex = JoyButton.Misc1 }),
            ("touch", new InputEventScreenTouch { Position = new(5, 5), Pressed = true }, new InputEventScreenTouch { Position = new(5, 5) }),
        };
        foreach (var (what, down, up) in events)
        {
            Send(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.08f });
            Want(what + ": a stick at rest", Engine.MaxFps, IdleFrameCap.Fps);
            Send(down);
            Want(what, Engine.MaxFps, 144);
            if (up != null)
            {
                Later(6);
                Want(what + " held", Engine.MaxFps, 144);
                Send(up);
            }
            host.Look();
            Later(5);
            Want(what + ": idle again", Engine.MaxFps, IdleFrameCap.Fps);
        }
        Send(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.9f });
        Want("stick", Engine.MaxFps, 144);
        Send(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0f });
        Later(5);
        Want("before the option goes off", Engine.MaxFps, IdleFrameCap.Fps);
        store.SaveInts(Int(IdleFrameCap.Key, 0));
        host.Look();
        Want("option switched off", Engine.MaxFps, 144);
    }
}
