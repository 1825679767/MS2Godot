using System;
using System.Globalization;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Ui;

/// <summary>
/// Gamepad vibration controller matching MS2InputService::StartRumbleFor / StartRumble / StopRumble / UpdateRumble
/// (@0x140d8b3e0, @0x140d8b470, @0x140d8b560, @0x140d8c230; ms2inputservice.cpp:157, :213-214, :460-494, :764-782)
/// and Unk_SkillPauseEvent::StartPause's vibration trigger (stateskill.cpp:258-266, feature 0xc3,
/// <c>GamePadRumbleMultiple</c> default 3.0f at unit_1402ab440_constantsblocks.cpp:1144).
/// <para>Shared across <c>Ms2.Ui</c> and <c>game/</c> so any skill-pause or combat caller can invoke
/// <see cref="StartForSkillShake"/> / <see cref="StartRumbleFor"/> while the host wires <see cref="StartSink"/>,
/// <see cref="StopSink"/>, <see cref="ActiveDevice"/>, and <see cref="Clock"/> to Godot's joypad API.</para>
/// Zero allocations per frame when idle.
/// </summary>
public sealed class PadRumble
{
    /// <summary>Process-wide rumble state (TSingleton&lt;MS2InputService&gt;).</summary>
    public static readonly PadRumble Shared = new();

    /// <summary>Feature flag 0xc3 gating gamepad vibration options and rumble (ms2inputservice.cpp:462, stateskill.cpp:258).</summary>
    public const int VibrationFeature = 0xc3;

    /// <summary>Client::Constants default for GamePadRumbleMultiple (unit_1402ab440_constantsblocks.cpp:1144).</summary>
    public const float DefaultRumbleMultiple = 3.0f;

    /// <summary>GamePadRumbleMultiple from table/constants.xml (defaults to 3.0f).</summary>
    public float RumbleMultiple = DefaultRumbleMultiple;

    /// <summary>Feature 0xc3 enabled (IsFeatureEnabled(0xc3)).</summary>
    public bool FeatureEnabled;

    /// <summary>Gamepad input enabled (m_nPadEnabled).</summary>
    public bool PadEnabled;

    /// <summary>Gamepad vibration option enabled (GameOptions.GamePad.Vibration / m_bVibration).</summary>
    public bool VibrationEnabled;

    /// <summary>Application window has focus (g_bAppActive).</summary>
    public bool AppActive = true;

    /// <summary>Port extension: the rumble strength option's motor magnitude (0..1, <see cref="Ms2.Formats.Options.PadOptions.RumbleOf"/>);
    /// 1 is the client's weak and strong 1.0f, 0 starts no rumble.</summary>
    public float Strength = 1f;

    /// <summary>Rumble timer active (m_nRumbleActive).</summary>
    public bool Active { get; private set; }

    /// <summary>Motors currently engaged (m_nRumbling).</summary>
    public bool Rumbling { get; private set; }

    /// <summary>Device currently rumbling, or -1 when idle.</summary>
    public int RumblingDevice { get; private set; } = -1;

    /// <summary>Game-time deadline when the current rumble ends (m_dRumbleEnd).</summary>
    public double EndTime { get; private set; }

    /// <summary>Host sink: (device, weakMagnitude, strongMagnitude, durationSeconds) -> Input.StartJoyVibration.</summary>
    public Action<int, float, float, float> StartSink;

    /// <summary>Host sink: (device) -> Input.StopJoyVibration.</summary>
    public Action<int> StopSink;

    /// <summary>Returns the currently active joypad device id, or -1 when none.</summary>
    public Func<int> ActiveDevice = () => -1;

    /// <summary>Returns current game time in seconds (CMainSystem::GetGameTime).</summary>
    public Func<double> Clock;

    /// <summary>Reads GamePadRumbleMultiple from table/constants.xml in <paramref name="packs"/>, returning
    /// <see cref="DefaultRumbleMultiple"/> when absent.</summary>
    public static float ReadRumbleMultiple(PackSet packs)
    {
        if (packs == null) return DefaultRumbleMultiple;
        try
        {
            var x = PackXml.Parse(packs.Read("Xml", "table/constants.xml"));
            foreach (var v in x.Root?.Elements("v") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            {
                if ((string)v.Attribute("key") == "GamePadRumbleMultiple"
                    && float.TryParse((string)v.Attribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out float mult))
                    return mult;
            }
        }
        catch (Exception) { }
        return DefaultRumbleMultiple;
    }

    /// <summary>
    /// MS2InputService::StartRumbleFor (@0x140d8b3e0, ms2inputservice.cpp:460-481): starts weak/strong 1.0f vibration on
    /// the active joypad for <paramref name="seconds"/> when feature 0xc3, gamepad use, vibration option, and window focus
    /// are all active. Returns true when rumble started.
    /// </summary>
    public bool StartRumbleFor(double seconds)
    {
        if (!FeatureEnabled || !PadEnabled || !VibrationEnabled || !AppActive || !(seconds > 0.0) || !(Strength > 0f)) return false;
        int dev = ActiveDevice?.Invoke() ?? -1;
        if (dev < 0) return false;
        if (Rumbling && RumblingDevice >= 0 && RumblingDevice != dev)
            StopSink?.Invoke(RumblingDevice);
        double now = Clock?.Invoke() ?? 0.0;
        bool finite = double.IsFinite(seconds) && seconds < float.MaxValue;
        float dur = finite ? (float)seconds : 0f;   // Godot StartJoyVibration uses 0f for indefinite (e.g. DBL_MAX)
        Active = true;
        EndTime = finite ? now + seconds : double.PositiveInfinity;
        Rumbling = true;
        RumblingDevice = dev;
        StartSink?.Invoke(dev, Strength, Strength, dur);   // 1.0f, 1.0f at full strength
        return true;
    }

    /// <summary>
    /// Unk_SkillPauseEvent::StartPause's vibration call (stateskill.cpp:258-266): rumbles for
    /// <c>shakeDuration * RumbleMultiple</c> seconds when <paramref name="shakeDuration"/> is positive.
    /// </summary>
    public bool StartForSkillShake(float shakeDuration) =>
        shakeDuration > 0f && StartRumbleFor(shakeDuration * RumbleMultiple);

    /// <summary>MS2InputService::StopRumble (@0x140d8b560, ms2inputservice.cpp:485-493): stops active vibration on the
    /// rumbling device and clears rumble state.</summary>
    public void StopRumble()
    {
        if (Rumbling && RumblingDevice >= 0) StopSink?.Invoke(RumblingDevice);
        Active = false;
        Rumbling = false;
        RumblingDevice = -1;
        EndTime = 0.0;
    }

    /// <summary>MS2InputService::UpdateRumble (@0x140d8c230, ms2inputservice.cpp:764-782) and OnTick's pad-off stop (:213-214):
    /// stops vibration once expired, unfocused, disabled, or disconnected. 0 B when idle.</summary>
    public void Update(double now)
    {
        if (!Active && !Rumbling) return;
        if (!FeatureEnabled || !PadEnabled || !VibrationEnabled || !AppActive || !(Strength > 0f) || (ActiveDevice?.Invoke() ?? -1) < 0 || now >= EndTime)
            StopRumble();
    }
}
