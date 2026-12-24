using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Look;
using Ms2Godot.Net;

namespace Ms2Godot.Ui.Create;

public sealed partial class CreateLook
{
    /// <summary>The root node's name in the last built body's file (the effect dummies' "Scene Root" parent).</summary>
    public string RootName { get; private set; }

    /// <summary>What dressed the last built body: a drag of a worn part redraws that part on it.</summary>
    public EquipApplier DressedBy { get; private set; }

    /// <summary>The sequences the preview stands in beside its idle: state 0xe's (StateWaitingSelect::vfunc_2, 0x4d and 0x52).</summary>
    static readonly string[] FittingPoses =
        { WaitingSelectState.AnimationName(WaitingSelectState.SubIdle), WaitingSelectState.AnimationName(WaitingSelectState.SubMantle) };

    // the body's clips by entry: every colour or item change builds the body again
    readonly Dictionary<string, Animation> clips = new();

    string BodyDir => Gender == 0 ? "male" : "female";

    /// <summary>The body KFM's transition between two of the preview's sequences ("idle": Idle_A).</summary>
    public Ms2.Formats.Model.KfmFile.Transition Transition(string from, string to) =>
        Movement.ActionAnims.TransitionOf(packs, BodyDir, from == "idle" ? "Idle_A" : from, to == "idle" ? "Idle_A" : to);

    Animation Clip(ModelBuilder builder, string entry, Ms2.Formats.Model.ModelData md)
    {
        if (!clips.TryGetValue(entry, out var a))
            clips[entry] = a = builder.HasKf(entry) ? ModelBuilder.BuildAnimation(builder.LoadKf(entry), md) : null;
        return a;
    }

    /// <summary>The preview body: the gender's body NIF with idle and the fitting poses, dressed through EquipApplier with the skin
    /// colour.</summary>
    public (Node3D Visual, AnimationPlayer Anim) Build(ModelBuilder builder)
    {
        string dir = BodyDir;
        Movement.ActionAnims.WarmBody(packs, dir);   // the transitions, asked for when the page opens
        var md = builder.LoadModel($"{dir}/{(Gender == 0 ? "m_body.nif" : "f_body.nif")}");
        RootName = md.RootName;
        var visual = builder.Build(md, Gender == 0 ? "Male" : "Female");
        var anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        var lib = anim.GetAnimationLibrary("");
        lib.AddAnimation("idle", Clip(builder, $"{dir}/idle_a.kf", md));
        foreach (var pose in FittingPoses)
            if (Clip(builder, $"{dir}/{pose.ToLowerInvariant()}.kf", md) is { } clip) lib.AddAnimation(pose, clip);
        try
        {
            var equip = DressedBy = new EquipApplier(packs, builder) { Palettes = palettes };
            var skin = Skin;
            equip.Apply(visual, md, Gender, Equips(), skin?.Primary, skin?.Secondary);
            FaceRest.Attach(visual, builder, packs, Gender, equip.FaceItem(visual));      // the face item's rest face (FUN_14166f380)
        }
        catch (Exception ex) { GD.PushWarning("create look: " + ex.Message); }
        return (visual, anim);
    }
}
