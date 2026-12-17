using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Net;

// The combat effects of the scene: InvincibleEffect 0x83, OneTimeEffect 0xF1, TimeScale 0xF3, ChangeBackground 0xFE, and the own player's invincible
// time after a revival.
public partial class LiveSession
{
    /// <summary>The field's OnOneTimeEffect messages in order, for a <see cref="RegionSkills"/> node made after them; cleared on
    /// a new field.</summary>
    public readonly List<OneTimeEffect> OneTimeEffectLog = new();
    /// <summary>An OnOneTimeEffect message of the current field.</summary>
    public event Action<OneTimeEffect> OneTimeEffectReceived;
    /// <summary>WorldService's time scale change; its scale drives Engine.TimeScale.</summary>
    public readonly TimeScaleRamp TimeScaleRamp = new();
    /// <summary>The own player's invincible time (PC m_n1054 .. m_b1070 of MyPC).</summary>
    public readonly InvincibleBlink Invincible = new();
    /// <summary>The own player's invincible time started (true: FUN_141661370(1, ..) spawns the effect again, the old handle
    /// overwritten) or ended (false: the effect removed).</summary>
    public event Action<bool> InvincibleChanged;
    /// <summary>The own player's node was bound (<see cref="OwnPlayer"/> set).</summary>
    public event Action OwnPlayerBound;
    /// <summary>FUN_141661370's custom buff icon of MyPC (pc.cpp:3388-3406): the running timer id to remove (0 = none), the new
    /// timer id (0 on the end) and its end server tick (0 = no icon).</summary>
    public event Action<int, int, int> InvincibleBuffChanged;
    /// <summary>The running timer's icon end tick, for a HUD made after the start.</summary>
    public int InvincibleBuffEnd { get; private set; }
    /// <summary>The field's effect service (its <see cref="RegionSkills"/> node) while it is in the tree; null otherwise.</summary>
    public RegionSkills FieldEffects { get; set; }
    /// <summary>The own player's node, once the field is built.</summary>
    public Player OwnPlayer => player;

    /// <summary>GetTickCountMs2: the real clock, not the scaled game clock.</summary>
    static uint TickMs => (uint)Time.GetTicksMsec();

    static ClientConstants Constants()
    {
        try { return FieldContents.Constants(PackSet.Shared(Settings.DataDir)); } catch { return null; }
    }

    /// <summary>PC::vfunc_137's PvP slow motion for a PC that ran the dying, the own one or another
    /// (<see cref="TimeScaleRamp.PcDied"/>), with the TimeScalePCScale / TimeScalePCDuration constants.</summary>
    internal void PcDied(Ms2.Ui.Skills.PvpInfo pvp)
    {
        if (!(pvp.IsMode1 || pvp.IsMode10)) return;
        var c = Constants();
        float scale = c?.Float("TimeScalePCScale", TimeScaleRamp.DefaultPcDeathScale) ?? TimeScaleRamp.DefaultPcDeathScale;
        float seconds = c?.Float("TimeScalePCDuration", TimeScaleRamp.DefaultPcDeathSeconds) ?? TimeScaleRamp.DefaultPcDeathSeconds;
        if (TimeScaleRamp.PcDied(pvp, scale, seconds, TickMs)) GameClock.SetScale(TimeScaleRamp.Scale);
    }

    void ClearFieldEffects() { OneTimeEffectLog.Clear(); pendingBackground = null; pendingHomeSetting = null; FittingDolls.Clear(); PolledFittingDollUid = 0; }

    /// <summary>A ChangeBackground that came before the field was built; null when none.</summary>
    string pendingBackground;

    /// <summary>The trigger's background on the field (<see cref="Field.ChangeBackground"/>).</summary>
    void ShowBackground(Field field, string name)
    {
        string entry = field.ChangeBackground(name);
        if (LiveCheck) GD.Print($"live: background '{name}' -> {(entry ?? (string.IsNullOrEmpty(name) ? "nothing (empty name)" : "no picture"))}");
    }

    bool HandleCombatEffect(Ms2.Net.Wire.RawPacket p)
    {
        if (game.Is(p, Inbound.InvincibleEffect))
        {
            // OnInvincibleEffect @0x1417316d0 (scenestategame.cpp:4280): no body; MyPC's FUN_141661370(1,
            // UserPortalInvincibleTick, 100000005)
            if (selfObject >= 0) StartInvincible(InvincibleBlink.PortalTimer);
        }
        else if (game.Is(p, Inbound.OneTimeEffect))
        {
            // OnOneTimeEffect @0x14173a420 (scenestategame.cpp:8453): CTriggerService::FUN_141863630; the field's RegionSkills
            // node keeps the handles
            var m = OneTimeEffect.Read(p.Reader());
            LogOneTime(m);
            OneTimeEffectReceived?.Invoke(m);
        }
        else if (game.Is(p, Inbound.TimeScale))
        {
            // OnTimeScale @0x14173a5e0 (scenestategame.cpp:8465): StartTimeScale or FUN_141bd9380
            var t = TimeScale.Read(p.Reader());
            bool set = t.Start ? TimeScaleRamp.Start(t.From, t.To, t.DurationMs, t.Curve, TickMs) : TimeScaleRamp.Stop();
            if (set) GameClock.SetScale(TimeScaleRamp.Scale);
        }
        else if (game.Is(p, Inbound.ChangeBackground))
        {
            // OnChangeBackground @0x14173b380 (scenestategame.cpp:6675): CUIService::LoadBackground of the name
            var m = ChangeBackground.Read(p.Reader());
            if (triggerField != null && GodotObject.IsInstanceValid(triggerField)) ShowBackground(triggerField, m.Name);
            else pendingBackground = m.Name;      // the field is not built yet: it shows once it is (OnFieldBuilt)
        }
        else return false;
        return true;
    }

    /// <summary>PC::FUN_141661370(1, the timer's constant, timerId) of the own player: the old timer's icon removed and the new
    /// one's added (ending at <see cref="InvincibleBlink.BuffEnd"/>), then the times and the effect.</summary>
    void StartInvincible(int timerId)
    {
        var c = Constants();
        int old = Invincible.TimerId;
        InvincibleBuffEnd = InvincibleBlink.BuffEnd(timerId, ServerTick, c);
        Invincible.Start(InvincibleBlink.TickFor(timerId, c), timerId, TickMs);
        InvincibleBuffChanged?.Invoke(old, timerId, InvincibleBuffEnd);
        InvincibleChanged?.Invoke(true);
    }

    /// <summary>The field's one-time effect log keeps what a node made now has to replay: a remove leaves no effect of its id
    /// (CTriggerService drops the handle), so it drops the id's logged adds and is not kept itself.</summary>
    void LogOneTime(OneTimeEffect m)
    {
        if (m.Add) { OneTimeEffectLog.Add(m); return; }
        for (int i = OneTimeEffectLog.Count - 1; i >= 0; i--)
            if (OneTimeEffectLog[i].Id == m.Id) OneTimeEffectLog.RemoveAt(i);
    }

    /// <summary>The field's region skill log keeps what a RegionSkills node made now has to replay: a remove leaves no region
    /// skill object of its id, so it drops the id's logged add and loop stops and is not kept itself (else a long fight in one
    /// field grows the log by every region skill cast in it).</summary>
    void LogRegionSkill(Ms2.Net.Packets.RegionSkillMessage m)
    {
        if (m is not Ms2.Net.Packets.RegionSkillMessage.Remove) { RegionSkillLog.Add(m); return; }
        for (int i = RegionSkillLog.Count - 1; i >= 0; i--)
            if (RegionSkillLog[i].Id == m.Id) RegionSkillLog.RemoveAt(i);
    }

    /// <summary>The world tick's time scale ramp (worldservice_1.cpp:9883), each frame whether or not a game link is up, so a
    /// ramp the game started still ends after the link went.</summary>
    void TickTimeScale()
    {
        if (TimeScaleRamp.Running && TimeScaleRamp.Tick(TickMs)) GameClock.SetScale(TimeScaleRamp.Scale);
    }

    /// <summary>PC::FUN_1416615f0's invincible end and blink, each frame of the game: the blink's 0.5 / 0.9 through
    /// vfunc_42 (SetNodeAlpha on the own player's tree, <see cref="NodeFade"/>), then 1.0 forced at the end. The tree is walked
    /// every frame of the blink as FUN_1416616a0 (pc.cpp:3609-3624) calls vfunc_42 every frame, so a mesh shown mid-blink takes
    /// the factor on the next frame.
    /// STILL-OPEN: vfunc_42 also hands the factor to the tails (CTailEffectObject::SetAlpha, taileffectobject.cpp:372-386:
    /// SetNodeAlpha on each link node) and to the random target (FUN_140aab3c0 -> CRandomTargetEffect::SetScale,
    /// randomtargeteffect.cpp:243-250, kept and applied by SetNodeAlpha only at its next Create, :175). Both land on effect
    /// parts, which <see cref="NodeFade"/> does not mark (see <see cref="PcTails"/>), so they wait on effect-part alpha.</summary>
    void TickCombatEffects()
    {
        uint now = TickMs;
        int timer = Invincible.TimerId;
        if (!Invincible.Active || !Invincible.Tick(now, out float alpha, out bool ended)) return;
        if (ended)
        {
            EndInvincible(timer);
            return;
        }
        if (IsInstanceValid(player)) NodeFade.Set(player, alpha, false);
    }

    /// <summary>FUN_141661370(0, 0, 0): the running timer's icon removed, then the effect; vfunc_42(1.0, true).</summary>
    void EndInvincible(int timer)
    {
        Invincible.Stop();
        InvincibleBuffEnd = 0;
        InvincibleBuffChanged?.Invoke(timer, 0, 0);
        InvincibleChanged?.Invoke(false);
        if (IsInstanceValid(player)) NodeFade.Set(player, 1f, true);
    }

    /// <summary>The own PC goes with its field (SetMyPC(0) on a field change or GameToGame, <see cref="DropOwnPc"/>): ~PC
    /// removes the kept effect and the new field's MyPC starts with m_n105c 0, so a running invincible ends here without its
    /// blink carrying over to the new PC. The custom buff icon is not removed: ~PC leaves it, and it goes at its own end tick.
    /// <see cref="InvincibleBuffEnd"/> keeps its value: its only reader (a HUD made later) checks Invincible.Active first.</summary>
    void DropOwnPcInvincible()
    {
        if (!Invincible.Active) return;
        Invincible.Stop();
        InvincibleChanged?.Invoke(false);
        if (IsInstanceValid(player)) NodeFade.Set(player, 1f, true);
    }

    /// <summary>The game went (the link lost, back to the login server, the quit, the session's end): a running time scale
    /// change ends with it, as the game scene state's WorldService does, and so does a running invincible with its blink (the
    /// own PC goes with the field, so its icon and dimmed alpha must not outlive it).</summary>
    void StopCombatEffects()
    {
        if (TimeScaleRamp.Stop()) GameClock.SetScale(1);
        if (Invincible.Active) EndInvincible(Invincible.TimerId);
    }
}
