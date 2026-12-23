using System;
using System.Linq;
using System.Reflection;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The chat log lives as long as the client, a HUD as long as a field: no callback may keep a HUD that is gone.</summary>
public class MessengerHostTests
{
    static FieldInfo[] Callbacks(Type t) => t.GetFields(BindingFlags.Public | BindingFlags.Instance)
        .Where(f => typeof(Delegate).IsAssignableFrom(f.FieldType)).ToArray();

    /// <summary>Another callback in every field, so one that is added later is covered as well.</summary>
    static void Fill(object o)
    {
        foreach (var f in Callbacks(o.GetType()))
        {
            var invoke = f.FieldType.GetMethod("Invoke");
            var args = invoke.GetParameters().Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType)).ToArray();
            f.SetValue(o, System.Linq.Expressions.Expression.Lambda(f.FieldType, System.Linq.Expressions.Expression.Default(invoke.ReturnType), args).Compile());
        }
    }

    static string[] Differing(object a, object b) =>
        Callbacks(a.GetType()).Where(f => !Equals(f.GetValue(a), f.GetValue(b))).Select(f => f.Name).ToArray();

    [Test]
    public void TheHudsEndTakesBackEveryCallbackAndLeavesTheLines()
    {
        var log = new MessengerBrowser();
        var hud = new object();
        log.BeginHost(hud);
        Fill(log);
        Fill(log.CommandHooks);
        log.LocalNow = () => DateTime.UnixEpoch;
        log.FeatureEnabled = null;
        log.AddSystemLine("said", TalkKind.SystemNotice);
        Assert.That(Differing(log, new MessengerBrowser()), Has.Length.GreaterThan(40));

        log.ReleaseHost(hud);

        var plain = new MessengerBrowser();
        Assert.That(Differing(log, plain), Is.Empty);
        Assert.That(Differing(log.CommandHooks, plain.CommandHooks), Is.Empty);
        Assert.That(log.Logs.Count, Is.EqualTo(1));
    }

    [Test]
    public void ALineBetweenTwoHudsStillHidesTheOwnNameInStreamerMode()
    {
        var model = new UiModel(GameTables.Empty) { StreamerMode = static () => true, HasLocalPlayer = true, BottomHudMargin = () => 1 };
        model.Player.Name = "Me";
        var log = new MessengerBrowser(model);
        log.BeginHost(this);
        log.ReleaseHost(this);
        Assert.Multiple(() =>
        {
            Assert.That(log.Model, Is.Not.SameAs(model));
            Assert.That(log.Model.BottomHudMargin, Is.Null);
            Assert.That(log.Model.Tables, Is.SameAs(model.Tables));
            Assert.That(log.Model.StreamerNames, Is.SameAs(model.StreamerNames));
            Assert.That(log.IsStreamerMode, Is.True);
            Assert.That(log.Model.ShownSelfName, Is.EqualTo(model.ShownSelfName).And.Not.EqualTo("Me"));
        });
    }

    [Test]
    public void AnOldHudLeavesTheNewOnesCallbacks()
    {
        var log = new MessengerBrowser();
        object old = new(), next = new();
        log.BeginHost(old);
        log.OpenNewTabDialog = () => { };
        Action<string> mine = _ => { };
        log.BeginHost(next);
        Assert.That(log.OpenNewTabDialog, Is.Null, "the next HUD starts with a plain log");
        log.GroupLink = mine;
        log.ReleaseHost(old);
        Assert.That(log.GroupLink, Is.SameAs(mine));
        log.ReleaseHost(next);
        Assert.That(log.GroupLink, Is.Null);
    }
}
