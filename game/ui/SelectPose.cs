using System.Globalization;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2Godot.Ui;

/// <summary>
/// The select screen's job pose: the job group's CHARACTER_SELECT_BORE and CHARACTER_SELECT_BORE_IDLE actions
/// (ActionType 73 and 74, actioncontainer.cpp; the names from table/pcactiondata.xml), and each sequence's keys in
/// anikeyinfo/male.xml or female.xml: "effect_&lt;effect xml&gt;" keys start an effect at their time, "end" is the
/// sequence's end.
/// </summary>
public sealed class SelectPose
{
    public sealed class Sequence
    {
        public string Name;                                  // e.g. Ranger_CharacterSelect_Bore_A (the kf file name, lower case)
        public float End;                                    // the "end" key, seconds
        public readonly List<(float Time, string EffectXml)> Effects = new();
    }

    public Sequence Bore, BoreIdle;

    static XDocument actions;
    static readonly Dictionary<int, XDocument> keys = new();

    /// <summary>The pose of a job group for a gender (0 male, 1 female); null when the group has none.</summary>
    public static SelectPose For(PackSet packs, int jobGroup, int gender)
    {
        actions ??= Xml(packs, "table/pcactiondata.xml");
        var group = actions?.Root.Elements("group").FirstOrDefault(g => (string)g.Attribute("groupID") == jobGroup.ToString(CultureInfo.InvariantCulture));
        string Name(string type) => ((string)group?.Elements("v").FirstOrDefault(v => (string)v.Attribute("type") == type)?.Attribute("names"))?.Split(',')[0].Trim();
        string bore = Name("CHARACTER_SELECT_BORE"), idle = Name("CHARACTER_SELECT_BORE_IDLE");
        if (bore == null || idle == null) return null;
        if (!keys.TryGetValue(gender, out var doc)) keys[gender] = doc = Xml(packs, gender == 0 ? "anikeyinfo/male.xml" : "anikeyinfo/female.xml");
        return new SelectPose { Bore = Seq(doc, bore), BoreIdle = Seq(doc, idle) };
    }

    static Sequence Seq(XDocument doc, string name)
    {
        var s = new Sequence { Name = name };
        var seq = doc?.Root.Elements("seq").FirstOrDefault(e => string.Equals((string)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
        foreach (var k in seq?.Elements("key") ?? Enumerable.Empty<XElement>())
        {
            string key = (string)k.Attribute("name") ?? "";
            float.TryParse((string)k.Attribute("time"), NumberStyles.Float, CultureInfo.InvariantCulture, out float t);
            if (key == "end") s.End = t;
            else if (key.StartsWith("effect_", StringComparison.Ordinal)) s.Effects.Add((t, key["effect_".Length..]));
        }
        return s;
    }

    static XDocument Xml(PackSet packs, string entry) => packs.Exists("Xml", entry)
        ? PackXml.Parse(packs.Read("Xml", entry))
        : null;
}

/// <summary>
/// Plays a <see cref="SelectPose"/> on a preview character, as the client's idle state does it:
/// <list type="bullet">
/// <item>when the preview has loaded, sub state 0xe plays action 0x49 (UISceneLobbySelect::vfunc_12 ->
/// UICharacterListDialog::FUN_1418f1f10 -> PCBase::FUN_14166cc40(0xe); StateIdle::vfunc_9 -> FUN_1417ce9b0);</item>
/// <item>its end moves to sub state 0x15 and plays action 0x4a (StateIdle::EndOfSequence), which has no end branch:
/// FUN_1417cee90 plays it again whenever it is not playing, so it loops for good (a looping kf by its own cycle);</item>
/// <item>every start of a sequence runs its keys again: an effect key builds the effect's nif under the character's
/// scene root ("Scene Root" parent node) after its startDelay and removes it after its duration.</item>
/// </list>
/// </summary>
public sealed partial class SelectPosePlayer : Node
{
    public const string Bore = "bore", BoreIdle = "bore_idle";

    readonly SelectPose pose;
    readonly AnimationPlayer anim;
    readonly Node3D sceneRoot;
    readonly ModelBuilder builder;
    readonly PackSet packs;
    readonly Ms2.Formats.World.EffectTable effects;

    public SelectPosePlayer(SelectPose pose, AnimationPlayer anim, Node3D sceneRoot, ModelBuilder builder, PackSet packs)
    {
        Name = "SelectPose";
        this.pose = pose; this.anim = anim; this.sceneRoot = sceneRoot; this.builder = builder; this.packs = packs;
        effects = new Ms2.Formats.World.EffectTable(packs);
    }

    /// <summary>Adds the two sequences to the player's library; false when a kf is missing (the caller keeps its idle).</summary>
    public static bool AddSequences(SelectPose pose, AnimationPlayer anim, ModelBuilder builder, ModelData md, string dir)
    {
        try
        {
            var lib = anim.GetAnimationLibrary("");
            foreach (var (key, seq) in new[] { (Bore, pose.Bore), (BoreIdle, pose.BoreIdle) })
            {
                lib.AddAnimation(key, ClipCache.Build(builder.LoadKf($"{dir}/{seq.Name.ToLowerInvariant()}.kf", seq.Name), md));
            }
            return true;
        }
        catch (Exception ex) { GD.PushWarning("select pose: " + ex.Message); return false; }
    }

    public override void _Ready()
    {
        anim.AnimationStarted += OnStarted;
        anim.Play(Bore);
        anim.Seek(0, true);   // evaluate the select pose immediately so frame 1 never renders in bind/A-pose (LobbyFieldScene.cs:88)
        pass.Start();
    }

    /// <summary>The pass of the playing sequence: each runs by its kf's cycle (<see cref="ClipCache"/>), so the end of a looping
    /// one is its next pass, which throws its keys again (NiControllerSequence.cpp:542-589).</summary>
    SequencePass pass;
    bool othersPlay;

    public override void _Process(double delta)
    {
        if (othersPlay || !pass.Ended(anim)) return;
        string cur = anim.AssignedAnimation;
        if (cur != Bore && cur != BoreIdle) { othersPlay = true; return; }    // the preview plays something else now
        bool playing = anim.IsPlaying();
        pass.Start();
        if (playing && cur == BoreIdle) OnStarted(BoreIdle);    // 0x4a looping on: its next pass
        else anim.Play(BoreIdle);                               // 0x49's end, or 0x4a played again (FUN_1417cee90)
    }

    void OnStarted(StringName name)
    {
        var seq = name == Bore ? pose.Bore : name == BoreIdle ? pose.BoreIdle : null;
        if (seq == null) return;
        foreach (var (time, xml) in seq.Effects)
            foreach (var part in effects.Get(xml) ?? new List<Ms2.Formats.World.EffectPart>())
                if (part.Type == "nif" && !string.IsNullOrEmpty(part.FilePath)) Spawn(part, time + part.StartDelay);
    }

    async void Spawn(Ms2.Formats.World.EffectPart part, float delay)
    {
        if (delay > 0) await ToSignal(GetTree().CreateTimer(delay), SceneTreeTimer.SignalName.Timeout);
        if (!IsInsideTree() || !IsInstanceValid(sceneRoot)) return;
        Node3D fx;
        try { fx = BuildEffect(part); }
        catch (Exception ex) { GD.PushWarning($"select pose effect {part.FilePath}: {ex.Message}"); return; }
        sceneRoot.AddChild(fx);
        if (part.Duration > 0)
        {
            await ToSignal(GetTree().CreateTimer(part.Duration), SceneTreeTimer.SignalName.Timeout);
            if (IsInstanceValid(fx)) fx.QueueFree();
        }
    }

    /// <summary>The effect nif under the character's scene root (EffectNif.Build).</summary>
    Node3D BuildEffect(Ms2.Formats.World.EffectPart part) => PoseEffect(builder, packs, part);

    /// <summary>A pose part's effect nif, built once its start delay has passed (<see cref="Spawn"/> waits it), so its particle
    /// systems start at once and do not wait the delay a second time.</summary>
    internal static Node3D PoseEffect(ModelBuilder builder, PackSet packs, Ms2.Formats.World.EffectPart part) => EffectNif.Build(builder, packs, part, 0f);
}
