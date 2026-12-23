using System.Linq.Expressions;
using System.Reflection;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIDialog::vfunc_68 (@0x141924df0, uidialog.cpp:620-633) over every dialog controller: a close at once (a field unload's
/// CloseClosableDialogs, uiservice.cpp:1496) while the close tween runs stops the tween and unloads the movie now. A controller's own
/// Close that returns while it is closing must not swallow it: the window would stay up half faded, could not be opened again and
/// would count as open until the next login.
/// </summary>
[DataFixture]
public class DialogCloseAtOnceTests
{
    /// <summary>A controller made with its shortest constructor: empty arguments, or (<paramref name="full"/>) arguments made the same
    /// way, with delegates that do nothing.</summary>
    static UiController Make(Type t, bool full)
    {
        if (t == typeof(GameOptionController))
        {
            var host = new GameOptionTests.Host();
            host.Dialog = new GameOptionDialog(host);
            return host.Movie = new GameOptionController { Dialog = host.Dialog };
        }
        var c = (UiController)Make(t, full, 0);
        if (c is WriteMusicDialogController music) (music.Session = new WriteMusicSession { ShowBox = _ => { }, Notice = _ => { } }).Attach(new InstrumentManager());
        return c;
    }

    static object Make(Type t, bool full, int depth)
    {
        var ctor = t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(k => !k.GetParameters().Any(p => p.ParameterType == t)).OrderBy(k => k.GetParameters().Length).First();
        return ctor.Invoke(ctor.GetParameters().Select(p => Argument(p, full, depth)).ToArray());
    }

    static object Argument(ParameterInfo p, bool full, int depth)
    {
        var t = p.ParameterType;
        if (p.HasDefaultValue && p.DefaultValue != null) return p.DefaultValue;
        if (t.IsValueType) return Activator.CreateInstance(t);
        if (!full || depth > 4) return null;
        if (typeof(Delegate).IsAssignableFrom(t))
        {
            var m = t.GetMethod("Invoke");
            return Expression.Lambda(t, Expression.Default(m.ReturnType), m.GetParameters().Select(q => Expression.Parameter(q.ParameterType))).Compile();
        }
        if (t == typeof(string)) return "";
        if (t.IsArray) return Array.CreateInstance(t.GetElementType(), 0);
        if (t.IsGenericType && typeof(List<>).MakeGenericType(t.GetGenericArguments()[..1]) is var list && t.IsAssignableFrom(list))
            return Activator.CreateInstance(list);
        if (t.IsAbstract) return null;
        try { return Make(t, true, depth + 1); }
        catch (TargetInvocationException) { return null; }
    }

    static bool Flag(UiController c, string name) =>
        (bool)typeof(UiController).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c);

    [Test, GameData]
    public void ACloseAtOnceDuringTheCloseTweenUnloadsEveryDialog()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        List<string> stuck = new(), notOpened = new(), passed = new();
        foreach (var t in typeof(UiController).Assembly.GetTypes()
                     .Where(t => t.IsSubclassOf(typeof(UiController)) && !t.IsAbstract).OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            if (Run(t, false, packs, tables, out bool dialog) is not { } why) { if (dialog) passed.Add(t.Name); continue; }
            if (why.StartsWith("STUCK")) { stuck.Add($"{t.Name}: {why}"); continue; }
            if (Run(t, true, packs, tables, out _) is not { } full) passed.Add(t.Name);
            else if (full.StartsWith("STUCK")) stuck.Add($"{t.Name}: {full}");
            else notOpened.Add($"{t.Name}: {why} | {full}");
        }
        TestContext.Out.WriteLine($"{passed.Count} passed, {stuck.Count} stuck, {notOpened.Count} not opened");
        TestContext.Out.WriteLine("STUCK\n" + string.Join("\n", stuck));
        TestContext.Out.WriteLine("NOTOPENED\n" + string.Join("\n", notOpened));
        Assert.Multiple(() =>
        {
            Assert.That(stuck, Is.Empty, "a close at once during the close tween must unload the window");
            Assert.That(notOpened, Is.Empty, "windows the test cannot open: give Make what they need");
            Assert.That(passed, Has.Count.GreaterThan(130));
        });
    }

    /// <summary>Opens, closes and closes at once: null when the dialog unloaded once (or is none, or has no close tween).</summary>
    static string Run(Type t, bool full, Ms2.Formats.Pack.PackSet packs, GameTables tables, out bool dialog)
    {
        string step = "make";
        UiHost h = null;
        dialog = true;
        try
        {
            var c = Make(t, full);
            if (!Flag(c, "IsDialog") || !Flag(c, "TweenEnabled")) { dialog = false; return null; }
            step = "open";
            var src = TestData.SweepSource(packs, c.Movie);   // this dialog's only: all of them together are over 500 MB
            if (src.Movie(Path.GetFileNameWithoutExtension(c.Movie)) == null) { dialog = false; return null; }   // the data set has no such window
            var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
            player.StageW = 1280; player.StageH = 720;
            h = new UiHost(player, c, new UiModel(tables) { HasLocalPlayer = true });
            if (!h.Load()) return $"load: {string.Join("; ", rt.Errors)}";
            if (c.IsClosed) return "closed after its load";
            int unloads = 0;
            c.Unloaded += () => unloads++;
            step = "close";
            c.Close();
            step = "close at once";
            c.CloseAtOnce();
            c.CloseAtOnce();
            return c.IsClosed && unloads == 1 ? null : $"STUCK (closed {c.IsClosed}, {unloads} unloads)";
        }
        catch (Exception e)
        {
            var b = e.GetBaseException();
            return $"{step}: {b.GetType().Name} {b.Message} {b.StackTrace?.Split('\n')[0].Split(" in ")[0].Trim()}";
        }
        finally { try { h?.Unload(); } catch { } }
    }
}
