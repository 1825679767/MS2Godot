using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The unload hook (UISwfEntity::Unload, uiswfentity.cpp:241, vfunc_26): a dialog runs it once when it finishes closing, ahead of
/// the Unloaded subscribers, and a movie torn down without a close runs it from the host; a reload re-arms it.</summary>
[TestFixture]
public class UnloadHookTests
{
    sealed class Dlg : UiController
    {
        public readonly List<string> Order = new();
        public Dlg() { MarkOpen(); Unloaded += () => Order.Add("Unloaded"); }
        public override string Movie => "test";
        protected override string EntityMethod => "test";
        protected override bool TweenEnabled => false;
        public override void SaveTransform() { }   // no movie host in this test
        protected internal override void OnUnload() => Order.Add("OnUnload");
    }

    [Test]
    public void TheCloseRunsTheHookOnceAheadOfTheUnloadedSubscribers()
    {
        var d = new Dlg();
        d.Close();
        Assert.That(d.Order, Is.EqualTo(new[] { "OnUnload", "Unloaded" }));
        d.RunUnload();
        Assert.That(d.Order, Has.Count.EqualTo(2), "the host's later Unload does not run it again");
    }

    [Test]
    public void AMovieTornDownWithoutACloseRunsTheHookOnceAndAReloadRearmsIt()
    {
        var d = new Dlg();
        d.RunUnload();
        d.RunUnload();
        Assert.That(d.Order, Is.EqualTo(new[] { "OnUnload" }), "once");
        d.ResetUnload();
        d.RunUnload();
        Assert.That(d.Order, Is.EqualTo(new[] { "OnUnload", "OnUnload" }), "a reload runs it again");
    }
}
