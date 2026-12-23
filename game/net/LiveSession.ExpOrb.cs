using Godot;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    ExpOrbLayer expOrbs;
    static readonly NodePath ExpOrbModelPath = "Model";

    /// <summary>The field's exp orbs (for the live checks).</summary>
    public ExpOrbLayer ExpOrbs => expOrbs;

    /// <summary>The commonResource keys of the exp orb (CExpEffectInfo::Create / Finish, getexp.cpp).</summary>
    public const string GetExpEffectKey = "EFFECT_GET_EXP", GetExpEndEffectKey = "EFFECT_GET_EXP_END";

    Ms2.Formats.Pack.PackSet ExpPacks => Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);

    string CommonEffect(string key)
    {
        try { return Ms2.Ui.GameTables.Shared(ExpPacks, GameOptions.StringLanguage).CommonResource(key) ?? ""; }
        catch (Exception ex) { GD.PushWarning($"common effect {key}: {ex.Message}"); return ""; }
    }

    /// <summary>
    /// The exp orb layer of a field (CGetExp, getexp.cpp:227-470): MyPC::FUN_1415294f0 hands the death sequence's exp to
    /// CGetExp::AddEffect, whose orb flies from the npc to the player's GetExpTargetPCDummyName dummy.
    /// </summary>
    ExpOrbLayer BuildExpOrbs(Node field)
    {
        ExpOrbConstants constants;
        try { constants = ExpOrbConstants.From(Ms2.Ui.FeatureElements.Constants(ExpPacks)); }
        catch (Exception ex) { GD.PushWarning($"exp orb constants: {ex.Message}"); constants = new ExpOrbConstants(); }
        var layer = new ExpOrbLayer(constants);
        string orbPath = null, endPath = null;
        IReadOnlyList<EffectDummy> dummies = null;
        int dummyGender = -1;
        Node3D model = null;
        layer.EffectPath = () => orbPath ??= CommonEffect(GetExpEffectKey);
        layer.SpawnEffect = (path, node, kind) => SpawnKeptEffect(path, node, kind);
        layer.StopEffect = id => StopKeptEffect(id);
        layer.ObjectKind = id => remote?.ObjectKind(id, selfObject) ?? 0;
        layer.Target = () =>
        {
            if (player == null || !IsInstanceValid(player)) return null;
            if (dummyGender != player.Gender || dummies == null)
            {
                dummyGender = player.Gender;
                dummies = EffectDummyTable.Load(ExpPacks).Pc(player.Gender);
            }
            if (model == null || !IsInstanceValid(model)) model = player.Visual?.GetNodeOrNull<Node3D>(ExpOrbModelPath);
            var at = World.DummyAnchor.Point(dummies, constants.TargetDummy, model, player.RootName);
            if (at is { } g) return new System.Numerics.Vector3(g.X, -g.Z, g.Y);
            return ClientPositionOf(player);
        };
        layer.PlayEnd = () =>
        {
            if (player == null || !IsInstanceValid(player) || player.Visual == null) return;
            endPath ??= CommonEffect(GetExpEndEffectKey);
            if (endPath.Length == 0) return;
            int end = SpawnKeptEffect(endPath, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
            if (end > 0) layer.EndEffectsSpawned++;
            ReleaseKeptEffect(end);
        };
        // GameObject::GetScale (m_fScaleA4): the buff scale's eased ratio times m_fScaleAC (1 for a PC), which OwnBody.SetScale writes
        // to the visual's scale (pcbase.cpp:1067-1080)
        layer.PlayerScale = () => player != null && IsInstanceValid(player) && player.Visual is { } v ? v.Scale.X : 1f;
        layer.AddPlayerBoost = (scale, duration, ratio) => { if (player != null && IsInstanceValid(player)) player.AddColorBoost(scale, duration, ratio); };
        layer.PlayerBoostScale = () => player != null && IsInstanceValid(player) ? player.HitFlashScale : 1f;
        field.AddChild(layer);
        layer.TreeExiting += () => { if (expOrbs == layer) expOrbs = null; };
        return layer;
    }

    /// <summary>An npc's death sequence ended with <paramref name="exp"/>: its orb leaves the npc's node.</summary>
    void StartExpOrb(FieldNpcs.Placed npc, long exp)
    {
        if (expOrbs == null || npc?.Root == null || ClientPositionOf(npc.Root) is not { } at) return;
        expOrbs.Add(npc.ObjectId, exp, at);
    }
}
