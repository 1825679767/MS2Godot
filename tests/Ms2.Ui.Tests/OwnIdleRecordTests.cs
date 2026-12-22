using System.Reflection;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sync record fields of the own states that run on the standing body (<see cref="OwnIdleRecord"/>).</summary>
public class OwnIdleRecordTests
{
    /// <summary>A host that has everything: every bool true, the rest its default, a summoned item a ride or a pet.</summary>
    public class AnyHost : DispatchProxy
    {
        public SummonItemKind Summoned;
        protected override object Invoke(MethodInfo method, object[] args)
        {
            var type = method.ReturnType;
            for (int i = 0; i < args.Length; i++)
                if (method.GetParameters()[i] is { IsOut: true } p)
                    args[i] = p.ParameterType == typeof(bool).MakeByRefType() ? true : Activator.CreateInstance(p.ParameterType.GetElementType());
            if (type == typeof(SummonItemKind)) return Summoned;
            if (type == typeof(bool)) return true;
            return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }

    static T Host<T>(SummonItemKind summoned = SummonItemKind.None) where T : class
    {
        var host = DispatchProxy.Create<T, AnyHost>();
        ((AnyHost)(object)host).Summoned = summoned;
        return host;
    }

    static OwnIdleRecord Of(RecallCast recall = null, AutoInteractionState auto = null, TreeWateringState tree = null, SummonCast summon = null,
        ReactState react = null, LiveInteractNpc npcs = null, int own = 1, int talk = 0, int stun = 0) =>
        OwnIdleRecord.Of(recall, auto, tree, summon, react, npcs, own, talk, stun);

    [Test]
    public void NoStateWritesNoRecord()
    {
        Assert.That(Of(), Is.EqualTo(default(OwnIdleRecord)));
        Assert.That(Of(new RecallCast(Host<IRecallHost>()), new AutoInteractionState(Host<IAutoInteractionHost>()), new TreeWateringState(Host<ITreeWateringHost>()),
            new SummonCast(Host<ISummonHost>()), npcs: new LiveInteractNpc(new LiveInteractNpcTests.Host())), Is.EqualTo(default(OwnIdleRecord)), "states that do not run");
        Assert.That(Of(own: 2), Is.EqualTo(default(OwnIdleRecord)), "a state with a body of its own");
    }

    [Test]
    public void TheRecallAndTheAutoInteractionWriteTheirState()
    {
        var recall = new RecallCast(Host<IRecallHost>());
        recall.Start(-1, 5000, "");
        Assert.That(Of(recall), Is.EqualTo(new OwnIdleRecord(0x2c, 0, 0, null)));
        recall.OnCastingCancelled();
        Assert.That(Of(recall).Id, Is.Zero, "the cast ended");

        var auto = new AutoInteractionState(Host<IAutoInteractionHost>());
        auto.Enter(1, 2, 3);
        Assert.That(Of(auto: auto), Is.EqualTo(new OwnIdleRecord(0x39, 0, 0, null)));
    }

    [TestCase(TreeWateringAction.KindWater, 0xa0)]
    [TestCase(TreeWateringAction.KindBonus, 0xa1)]
    public void TheTreeWateringWritesItsAnimation(int kind, int sub)
    {
        var tree = new TreeWateringState(Host<ITreeWateringHost>());
        tree.Begin(kind, 1000, "Watering_A");
        Assert.That(Of(tree: tree), Is.EqualTo(new OwnIdleRecord(0x3e, (byte)sub, 0, "Watering_A")));
    }

    [TestCase(SummonItemKind.Ride, 0x82)]
    [TestCase(SummonItemKind.Pet, 0x83)]
    public void TheSummonWritesWhichItIs(SummonItemKind kind, int sub)
    {
        var summon = new SummonCast(Host<ISummonHost>(kind));
        summon.Start(77, false, null);
        Assert.That(Of(summon: summon), Is.EqualTo(new OwnIdleRecord(0x26, (byte)sub, 0, null)));
    }

    [TestCase(ReactState.KindReact, 0x9f, "R_A,R_B")]
    [TestCase(ReactState.KindCreate, 0x9e, "C_A")]
    public void TheReactorCastWritesTheReactorAndTheAnimation(int kind, int sub, string anims)
    {
        var (field, reactor) = ReactStateTests.Field(new System.Numerics.Vector3(100, 0, 0));
        var react = new ReactState(Host<IReactStateHost>(), () => field) { Rng = new Random(1) };
        Assert.That(react.Begin(kind, reactor.Data, "box"), Is.True);
        Assert.That(Of(react: react), Is.EqualTo(new OwnIdleRecord(0x3d, (byte)sub, 40, react.Anim)));
        Assert.That(anims.Split(','), Does.Contain(react.Anim));
    }

    [Test]
    public void TheNpcInteractionWritesItsState()
    {
        var npcs = new LiveInteractNpc(new LiveInteractNpcTests.Host());
        npcs.Add(5, LiveInteractNpcTests.Row(), talkable: true, new Vec3(100, 0, 0));
        Assert.That(npcs.Poll(new Vec3(0, 0, 0)) && npcs.Use(), Is.True);
        Assert.That(Of(npcs: npcs), Is.EqualTo(new OwnIdleRecord(0x1a, 0, 0, null)));
    }

    [Test]
    public void TheTalkAndTheStunWriteTheirSub()
    {
        Assert.That(Of(own: 0x16, talk: 0x48, stun: 0x3f), Is.EqualTo(new OwnIdleRecord(0x16, 0x48, 0, null)));
        Assert.That(Of(own: 0x12, talk: 0x48, stun: 0x3f), Is.EqualTo(new OwnIdleRecord(0x12, 0x3f, 0, null)));
        var recall = new RecallCast(Host<IRecallHost>());
        recall.Start(-1, 5000, "");
        Assert.That(Of(recall, own: 0x16, talk: 0x48).Id, Is.EqualTo(0x2c), "a cast goes before the talk");
    }
}
