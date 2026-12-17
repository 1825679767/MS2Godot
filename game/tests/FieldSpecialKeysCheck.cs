using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_special_keys.tscn) of the ExecuteActionKey rows that toggle no dialog
/// (keytable.cpp:727-900; <see cref="FieldShortcuts.SpecialOfAction"/>). On the offline HUD, each action bound to a spare key
/// (no data set binds them by default):
/// <list type="number">
/// <item>400028 runs the game menu's design entry (UIGameMenuDialog::FUN_14193bbe0, uigamemenudialog.cpp:1881): the ugc terms box;</item>
/// <item>400030 opens the learning quest dialog, or shows its notice (OpenLearningQuestDialog, :1910); a second press closes an
/// open dialog (keytable.cpp:872-873);</item>
/// <item>400010 and 400011 are taken without a GM level (uiscenegame.cpp:1421-1428): no sub scene change, no notice;</item>
/// <item>400038 without a live session (no content shutdown 0x5b) shows no shutdown notice 0x2f7 (keytable.cpp:831-840).</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldSpecialKeysCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FieldSpecialKeysDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class FieldSpecialKeysDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    void Fail(string what) { failures++; GD.Print("field special keys: FAIL " + what); }
    void Finish(string what)
    {
        GD.Print("field special keys: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(System.Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    static Key? GodotKeyOf(int dik) =>
        typeof(HudScene).GetMethod("GodotKeyOfId", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, new object[] { dik }) as Key?;

    async Task Tap(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Frames(1);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(3);
    }

    bool Settled() => Field.LoadComplete && GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Portals: not null };

    async Task Run()
    {
        var table = (Get(hud, "hudModel") as UiModel)?.Keys;
        if (table == null) { Fail("no key table"); Finish("no keys"); return; }
        table.BackupKeys();
        int type = 0;
        foreach (long a in FieldShortcuts.DialogActions)
            foreach (int dik in table.KeysOfAction(a))
                if (type == 0 && table.TryGetBinding(dik, out var bd)) type = bd.Type;
        bool Spare(int d) => GodotKeyOf(d) is { } g && g != Key.Escape && g != Key.Enter && g != Key.Tab
            && table.TryGetBinding(d, out var bd) && bd.Type == 0 && bd.Code == 0;
        var spares = Enumerable.Range(1, 0xd2).Where(Spare).Take(5).ToArray();
        long[] actions = { FieldShortcuts.UgcDesignAction, FieldShortcuts.LearningQuestAction, FieldShortcuts.BeautyDevAction,
            FieldShortcuts.BeautySceneAction, FieldShortcuts.LapenshardAction };
        if (spares.Length < actions.Length) { Fail("not enough spare keys"); Finish("no keys"); return; }
        var keys = new Key[actions.Length];
        for (int i = 0; i < actions.Length; i++)
        {
            if (!table.SetBinding(spares[i], type, actions[i], 0, 0)) { Fail($"key 0x{spares[i]:x} did not take action {actions[i]}"); Finish("no key"); return; }
            keys[i] = GodotKeyOf(spares[i]).Value;
            GD.Print($"field special keys: action {actions[i]} on key 0x{spares[i]:x} ({keys[i]})");
        }

        // 1. 400028: the design entry's terms box
        MessageBoxQueue.Clear(1);
        await Tap(keys[0]);
        bool box = await Until(() => MessageBoxQueue.Current()?.Title == "$s_msgbox_ugc_turms_title", 120);
        if (!box) Fail($"400028: no ugc terms box (shown: '{MessageBoxQueue.Current()?.Title}')");
        GD.Print($"field special keys: 400028: terms box {box}");
        MessageBoxQueue.Clear(1);
        await Frames(10);

        // 2. 400030: the learning quest dialog or its notice, then the close
        var notices = hud.SystemNoticesScripted.Count;
        await Tap(keys[1]);
        var lq = Get(hud, "learningQuest") as LearningQuestController;
        bool opened = await Until(() => lq is { IsClosed: false }, 300);
        int noticed = hud.SystemNoticesScripted.Count - notices;
        if (!opened && noticed == 0) Fail("400030: neither the learning quest dialog nor its notice");
        GD.Print($"field special keys: 400030: dialog open {opened}, notices {noticed} ('{hud.SystemNoticesScripted.Last}')");
        if (opened)
        {
            await Tap(keys[1]);
            if (!await Until(() => lq.IsClosed, 300)) Fail("400030 again: the learning quest dialog did not close");
        }

        // 3. 400010 / 400011 without a GM level: taken, nothing opens
        var layers = MovieLayerHost.Layers;
        notices = hud.SystemNoticesScripted.Count;
        await Tap(keys[2]);
        await Tap(keys[3]);
        await Frames(20);
        if (layers.CurrentSubScene != SubSceneId.Field) Fail($"400010/400011: sub scene 0x{layers.CurrentSubScene:x}, not the field's");
        if (hud.SystemNoticesScripted.Count != notices) Fail("400010/400011: a notice was shown");

        // 4. 400038 offline (no content shutdown): not the shutdown notice 0x2f7; the key goes on to the lapenshard dialog's
        // own row (DialogOfAction), which opens it or shows its quest notice
        string shutdownText = (Get(hud, "hudModel") as UiModel)?.Tables.Common(FieldShortcuts.LapenshardShutdownNotice);
        notices = hud.SystemNoticesScripted.Count;
        await Tap(keys[4]);
        await Frames(10);
        string last = hud.SystemNoticesScripted.Last;
        if (hud.SystemNoticesScripted.Count != notices && !string.IsNullOrEmpty(shutdownText) && last == shutdownText)
            Fail($"400038: the shutdown notice offline ('{last}')");
        GD.Print($"field special keys: 400038: notices {hud.SystemNoticesScripted.Count - notices} ('{last}'), shutdown text '{shutdownText}'");

        table.RestoreKeysFromBackup();
        Finish("the design, learning quest, beauty and lapenshard keys hold");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail("timed out"); Finish("timed out"); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Settled()) return;
        if (++wait < 40) return;
        hud = h; started = true;
        _ = Run();
    }
}
