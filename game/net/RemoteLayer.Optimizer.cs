using System.Collections.Generic;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// COptimizer's hiding of the other players (PlayerOptimizer): the "optimalHide" game option over this field's PCs, the boss
// npcs' suppressors (OptimizerUpdate.SuppressedChanged) and each PC's hide (RemotePc.ApplyOptimal).
public sealed partial class RemoteLayer : PlayerOptimizer.IWorld
{
    PlayerOptimizer playerHide;
    /// <summary>The field's optimizer's player hide (COptimizer, one per world: a new field starts as COptimizer::Reset leaves
    /// it); its update switch and boss set are <see cref="Optimizer"/>.</summary>
    public PlayerOptimizer PlayerHide => playerHide ??= new PlayerOptimizer(this);
    Ms2.Formats.Options.GameOption.Optimizer optimizerOption;
    bool optimizerLoaded;

    /// <summary>COptimizer::FUN_14161ce60 for the object: true for another PC the option hides now.</summary>
    public bool OptimalHidden(int objectId) => playerHide?.OptimalHidden(objectId) == true;

    bool PlayerOptimizer.IWorld.Loaded => magicPlayer != null && IsInstanceValid(magicPlayer);

    bool PlayerOptimizer.IWorld.LocalInParty => LiveSession.Instance?.Party is { PartyId: not 0 };

    void PlayerOptimizer.IWorld.Players(PlayerOptimizer.PcList into)
    {
        into.Clear();
        if (magicPlayer == null || !IsInstanceValid(magicPlayer)) return;
        var me = magicPlayer.GlobalPosition;
        var party = LiveSession.Instance?.Party is { PartyId: not 0 } p ? p : null;
        var guild = LiveSession.Instance?.Guilds.Info?.Members;
        foreach (var (id, r) in users)
        {
            if (r.Root == null || !IsInstanceValid(r.Root)) continue;
            into.Add(new(id, r.CharacterId, r.Root.GlobalPosition.DistanceTo(me), party?.Find(r.CharacterId) != null, GuildMember(guild, r.Name)));
        }
    }

    /// <summary>CGuildManager::FindMemberByName (case-insensitive) without a closure: the selection asks every 0.05 s.</summary>
    static bool GuildMember(List<Ms2.Net.Packets.GuildMember> members, string name)
    {
        if (members == null || string.IsNullOrEmpty(name)) return false;
        foreach (var m in members)
            if (string.Equals(m.Name, name, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    void PlayerOptimizer.IWorld.Applied(int id, bool hidden, bool model)
    {
        if (!users.TryGetValue(id, out var r)) return;
        r.Pc?.ApplyOptimal(hidden, model);
        r.Ridee?.ApplyOptimal(hidden, model);   // ApplyFlagsToPlayer's ridee (optimizer.cpp:820-824): Ridee::vfunc_24, the rider's hide
        if (LiveSession.LiveCheck)
            GD.Print($"live: optimizer pc {id} hidden {hidden} model {model} flags {playerHide?.Flags} shown {r.Pc?.Visual.Visible}");
    }

    /// <summary>A PC added to the field (PC::vfunc_10's ApplyModeToPlayer, pc.cpp:862).</summary>
    void OptimizerAdded(int id, Remote r)
    {
        var o = PlayerHide;
        if (magicPlayer == null || !IsInstanceValid(magicPlayer) || r.Root == null) return;
        var party = LiveSession.Instance?.Party is { PartyId: not 0 } p ? p : null;
        o.PlayerAdded(new PlayerOptimizer.Pc(id, r.CharacterId, r.Root.GlobalPosition.DistanceTo(magicPlayer.GlobalPosition),
            party?.Find(r.CharacterId) != null, GuildMember(LiveSession.Instance?.Guilds.Info?.Members, r.Name)));
    }

    /// <summary>The option applied when it changes (the options dialog's save stores a new block: FUN_14125ef90), then
    /// COptimizer::Update's player part.</summary>
    void TickOptimizer(float dt)
    {
        var option = GameOptions.Current.OptimizerOption;
        bool loaded = UpdateMagicPlayerPos() != null;
        // the PCs this field added before the local player was there take the flags once it is (the client adds no PC before)
        if (!ReferenceEquals(option, optimizerOption) || loaded != optimizerLoaded)
        {
            optimizerOption = option;
            optimizerLoaded = loaded;
            PlayerHide.Configure(option.OptimalHide, option.ShowParty, option.ShowGuild, option.ShowCustom, option.CustomCount,
                option.HideBossBattle);
        }
        playerHide.Update(dt);
    }
}
