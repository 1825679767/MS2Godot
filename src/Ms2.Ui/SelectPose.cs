using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// The select screen's job pose: the job group's CHARACTER_SELECT_BORE and CHARACTER_SELECT_BORE_IDLE actions
/// (ActionType 73 and 74, actioncontainer.cpp; the names from table/pcactiondata.xml), and the text keys of each sequence.
/// The keys are the kf's own and those of the body's companion xml (male/male.xml, female/female.xml:
/// <see cref="KfCompanionKeys"/>), as every body sequence's: the client's preview is a pc whose sequences throw them to
/// PCBase::TextKeyEvent (@0x14166bf40, pcbase.cpp:997-1042). The xml's keys are in both data sets; anikeyinfo/, which only the
/// KMS set has, is not read for keys (the client has its path, GetAniKeyInfoPath, and no reader of it).
/// </summary>
public sealed class SelectPose
{
    /// <summary>One sequence of the pose with its text keys.</summary>
    public sealed class Sequence
    {
        /// <summary>The kf's name as the action table has it, e.g. Ranger_CharacterSelect_Bore_A (its file is lower case).</summary>
        public string Name { get; }
        /// <summary>The keys the sequence throws: the companion xml's, after the kf's own once <see cref="Join"/> had them.</summary>
        public IReadOnlyList<(double time, string text)> Keys { get; private set; }
        readonly IReadOnlyDictionary<string, List<(double time, string text)>> xml;

        internal Sequence(string name, IReadOnlyDictionary<string, List<(double time, string text)>> xml)
        {
            Name = name; this.xml = xml;
            Join(Array.Empty<(double, string)>());
        }

        /// <summary>The kf was read: its own keys come before the xml's (NiTextKeyExtraData.cpp:59-75).</summary>
        public void Join(IReadOnlyList<(double time, string text)> own) => Keys = KfCompanionKeys.Join(own, Name, xml);
    }

    public Sequence Bore { get; private init; }
    public Sequence BoreIdle { get; private init; }

    /// <summary>The models' archive, which holds the bodies' companion xml beside their kf files.</summary>
    const string ModelArchive = "Resource/Model/Character";

    /// <summary>One data set's tables: the action table and each gender's companion keys of the poses.</summary>
    sealed class Tables
    {
        public XDocument Actions;
        public readonly Dictionary<string, List<(double time, string text)>>[] Keys = new Dictionary<string, List<(double time, string text)>>[2];
    }
    static readonly ConditionalWeakTable<PackSet, Tables> perPacks = new();

    /// <summary>The body folder of a gender (0 male, 1 female), which is also its kfm's name.</summary>
    public static string BodyDir(int gender) => gender == 0 ? "male" : "female";

    /// <summary>The pose of a job group for a gender (0 male, 1 female); null when the group has none.</summary>
    public static SelectPose For(PackSet packs, int jobGroup, int gender)
    {
        var t = perPacks.GetValue(packs, static _ => new Tables());
        lock (t)
        {
            t.Actions ??= Xml(packs, "Xml", "table/pcactiondata.xml");
            string id = jobGroup.ToString(CultureInfo.InvariantCulture);
            var group = t.Actions?.Root.Elements("group").FirstOrDefault(g => (string)g.Attribute("groupID") == id);
            string Name(string type) => ((string)group?.Elements("v").FirstOrDefault(v => (string)v.Attribute("type") == type)?.Attribute("names"))?.Split(',')[0].Trim();
            string bore = Name("CHARACTER_SELECT_BORE"), idle = Name("CHARACTER_SELECT_BORE_IDLE");
            if (string.IsNullOrEmpty(bore) || string.IsNullOrEmpty(idle)) return null;
            string dir = BodyDir(gender);
            var keys = t.Keys[gender == 0 ? 0 : 1] ??= KfCompanionKeys.Parse(Xml(packs, ModelArchive, KfCompanionKeys.XmlEntry($"{dir}/{dir}.kfm")));
            return new SelectPose { Bore = new Sequence(bore, keys), BoreIdle = new Sequence(idle, keys) };
        }
    }

    static XDocument Xml(PackSet packs, string archive, string entry) =>
        packs.Exists(archive, entry) ? PackXml.Parse(packs.Read(archive, entry)) : null;

    /// <summary>The effect xml of an "effect_" key (PCBase::TextKeyEvent, pcbase.cpp:1009-1016), null for another key.</summary>
    public static string EffectOf(string key) => key.StartsWith("effect_", StringComparison.Ordinal) ? key["effect_".Length..] : null;

    /// <summary>
    /// The preview as the owner of its effects: InsertEffect is asked with the pc's object kind and the pc as the actor
    /// (pcbase.cpp:1012-1016), and the preview is a full MyPC (unit_14107ac30_tcreatecharinfo.cpp:364-439), so its own gender's and job's
    /// "only my pc" voice plays. No buff is on it, so no sound pitch.
    /// </summary>
    public static EffectOwner Owner(int gender, int jobCode) => new(EffectOwner.KindMyPc, gender, jobCode, true);

    /// <summary>The parts an effect key plays for <paramref name="owner"/>, into <paramref name="into"/> (cleared first): the
    /// effect's play list without the parts its gender, job and caster filters refuse (CEffectParam::vfunc_7, effectservice.cpp:245-259).</summary>
    public static List<EffectPart> Parts(IReadOnlyList<EffectPart> effect, EffectOwner owner, List<EffectPart> into)
    {
        EffectRandom.PlayList(effect, 0, EffectRandom.Tick, into, owner);
        for (int i = into.Count - 1; i >= 0; i--)
            if (into[i].SkippedFor(owner)) into.RemoveAt(i);
        return into;
    }
}
