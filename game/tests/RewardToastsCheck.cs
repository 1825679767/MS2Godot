using System.IO;
using System.Reflection;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/reward_toasts.tscn, with game data, a display for the shots): a burst of picked-up item toasts with
/// repeats and an achievement toast, and three meso pickups close together, on the HUD.
/// Default options (Interface original_reward_toasts off, Combat meso_pickup_sum on for the check): the shown item toast counts its
/// repeats as xN, the queue drains every toast, and the three pickups show one meso number with their sum.
/// With --classic (original_reward_toasts on, meso_pickup_sum off, the retail behaviour): the toasts go to the movie as they come and
/// the pickups show three numbers; the check only prints what it saw.
/// Args after --: --out DIR (shots toasts_item.png 400 ms after the repeated item's toast comes up, meso_pickups.png), --size WxH (default 1280x720), --classic.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RewardToastsCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) RewardToastsDriver.OutDir = args[++i];
            else if (args[i] == "--classic") RewardToastsDriver.Classic = true;
            else if (args[i] == "--size" && i + 1 < args.Length && args[++i].Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        }
        DisplayServer.WindowSetSize(size);
        GetTree().Root.Size = size;
        Settings.OriginalRewardToasts = RewardToastsDriver.Classic;
        Settings.MesoPickupSum = !RewardToastsDriver.Classic;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new RewardToastsDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class RewardToastsDriver : Node
{
    public static string OutDir;
    public static bool Classic;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly int[] ItemCandidates = { 20000001, 20000002, 20000003, 20302228, 30000001, 40100001, 40100002 };
    HudScene hud;
    Ms2.Ui.Hud.RewardNotifyController rn;
    DamageText damage;
    int stage, wait, itemA, itemB;
    ulong burstMs, drainedMs, itemShotMs, openStartMs, firstUpMs;
    int mesoShown, mesoStep, titles;
    string itemName, itemTitle, lastTitle = "", otherName;
    bool counted, otherCounted, otherMerged;

    /// <summary>Each frame: the shown toast's title; a new one is counted, and the repeated item's first showing is shot.</summary>
    void Watch()
    {
        string t = Title();
        if (t == lastTitle) return;
        lastTitle = t;
        if (t.Length == 0) return;
        titles++;
        GD.Print($"reward toasts: toast up at {Time.GetTicksMsec() - burstMs} ms: {StripTags(t)}");
        if (otherName != null && t.Contains(otherName + " x2")) otherCounted = true;
        if (otherName != null && t.Contains(otherName + " x3")) otherMerged = true;
        if (itemTitle == null && t.Contains(itemName))
        {
            itemTitle = StripTags(t);
            counted = t.Contains(itemName + " x5");
            itemShotMs = Time.GetTicksMsec() + 400;     // once the toast has faded in
        }
    }

    /// <summary>Shoots the repeated item's toast once it has faded in (it starts clear).</summary>
    void ItemShot()
    {
        if (itemShotMs != 0 && Time.GetTicksMsec() >= itemShotMs)
        {
            itemShotMs = 0;
            Shot("toasts_item.png");
        }
    }

    static string StripTags(string html) => System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", "");
    bool failed;
    readonly ulong startMs = Time.GetTicksMsec();

    void Fail(string what) { failed = true; GD.Print("reward toasts: FAIL " + what); }

    void Finish(string what)
    {
        GD.Print("reward toasts: " + (failed ? "FAIL " : "OK ") + what);
        GetTree().Quit(failed ? 1 : 0);
        SetProcess(false);
    }

    void Shot(string file)
    {
        if (string.IsNullOrEmpty(OutDir)) return;
        Directory.CreateDirectory(OutDir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(OutDir, file));
    }

    /// <summary>The shown toast's title text (NotifyMovie.prepareNotify writes title.textField.htmlText), or "" when none is up.</summary>
    string Title()
    {
        var host = rn.Host;
        if (host?.Entity == null) return "";
        var clip = host.Get(host.Entity, "m_notify");
        if (Ms2.Avm2.Rt.IsNullish(clip)) return "";
        var tf = host.Get(host.Get(clip, "title"), "textField");
        return Ms2.Avm2.Rt.IsNullish(tf) ? "" : Ms2.Avm2.Rt.ToString(host.Get(tf, "htmlText"));
    }

    bool ToastUp() => rn.Host?.Entity != null && !Ms2.Avm2.Rt.IsNullish(rn.Host.Get(rn.Host.Entity, "m_notify"));

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail($"timed out at stage {stage}"); Finish("timed out"); return; }
        switch (stage)
        {
            case 0:                         // the HUD is up
            {
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 60) return;
                hud = h;
                damage = (DamageText)hud.GetType().GetField("damageText", Private).GetValue(hud);
                rn = (Ms2.Ui.Hud.RewardNotifyController)hud.GetType().GetMethod("EnsureRewardNotify", Private).Invoke(hud, null);
                foreach (int id in ItemCandidates)
                {
                    if (rn.Model.Tables.Items.Get(id) == null) continue;
                    if (itemA == 0) itemA = id;
                    else { itemB = id; break; }
                }
                if (itemB == 0) { Fail("no two candidate items are in the item table"); Finish("no items"); return; }
                openStartMs = Time.GetTicksMsec();
                rn.ShowItemReward(itemB, 1);    // loads the movie; the burst follows once it is up
                wait = 0; stage = 1;
                return;
            }
            case 1:                         // the first toast is up: the burst, as a pickup run gives it
            {
                if (!ToastUp()) { if (++wait > 600) { Fail("the first toast never came up"); Finish("no movie"); } return; }
                if (firstUpMs == 0)
                {
                    firstUpMs = Time.GetTicksMsec();
                    GD.Print($"reward toasts: open: first toast up {firstUpMs - openStartMs} ms after the first reward (movie load in this session)");
                }
                if (++wait < 20) return;
                itemName = rn.Model.Tables.ItemName(itemA);
                otherName = rn.Model.Tables.ItemName(itemB);
                lastTitle = Title();         // the first toast (the other item): not one of the burst's; the burst may replace it at once
                burstMs = Time.GetTicksMsec();
                long bytes = System.GC.GetAllocatedBytesForCurrentThread();
                ulong us = Time.GetTicksUsec();
                for (int i = 0; i < 5; i++) rn.ShowPickedItem(itemA, 2);
                rn.ShowPickedItem(itemB, 3);
                rn.ShowPickedItem(itemB, 3);
                rn.ShowAchieve("Trophy", "", 1);
                GD.Print($"reward toasts: open: the burst's 8 rewards took {Time.GetTicksUsec() - us} us, " +
                         $"{System.GC.GetAllocatedBytesForCurrentThread() - bytes} B managed (repeat toasts, movie up)");
                Watch();
                wait = 0; stage = 2;
                return;
            }
            case 2:                         // the meso pickups, 150 ms apart, then the number they left
            {
                Watch();
                ItemShot();
                ulong ms = Time.GetTicksMsec() - burstMs;
                if (mesoStep == 0) { damage.OnMeso(null, 120); mesoStep = 1; }
                else if (mesoStep == 1 && ms >= 150) { damage.OnMeso(null, 250); mesoStep = 2; }
                else if (mesoStep == 2 && ms >= 300) { damage.OnMeso(null, 1100); mesoStep = 3; }
                else if (mesoStep == 3 && ms >= 400)
                {
                    mesoShown = damage.GainsForCheck("1470").Shown;
                    int parts = damage.GainsForCheck("120").Shown + damage.GainsForCheck("250").Shown + damage.GainsForCheck("1100").Shown;
                    Shot("meso_pickups.png");
                    GD.Print($"reward toasts: meso shot: sum shown {mesoShown}, part numbers shown {parts}, {damage.Count} numbers");
                    if (!Classic && (mesoShown != 1 || parts != 0)) Fail($"the meso pickups show no single number with their sum ({mesoShown}, {parts} parts)");
                    if (Classic && parts != 3) Fail($"the classic pickups do not show their own numbers ({parts})");
                    stage = 3;
                }
                return;
            }
            case 3:                         // the queue runs down
            {
                Watch();
                ItemShot();
                if (rn.Pending > 0 || ToastUp()) { if (Time.GetTicksMsec() - burstMs > 60_000) { Fail($"the toasts never drained ({rn.Pending} waiting)"); Finish("no drain"); } return; }
                drainedMs = Time.GetTicksMsec();
                GD.Print($"reward toasts: {(Classic ? "classic" : "default")}: item {itemA} '{itemName}', its toast '{itemTitle}', x5 shown {counted}, " +
                         $"{titles} toasts seen, drained {drainedMs - burstMs} ms after the burst");
                if (itemTitle == null) Fail("the repeated item's toast never came up");
                if (!Classic && !counted) Fail("the repeated item toast never showed x5");
                // the other item: shown first at grade 1, then twice at grade 3; the grades never add up into one toast
                GD.Print($"reward toasts: other item {itemB} '{otherName}': grade 3 x2 shown {otherCounted}, merged with grade 1 (x3) {otherMerged}");
                if (otherMerged) Fail("the other item's grade 1 and grade 3 toasts added up into one");
                if (!Classic && !otherCounted) Fail("the other item's grade 3 repeat never showed x2");
                Finish(Classic ? "classic run" : "repeats count as xN, the queue drains, the pickups show one sum");
                return;
            }
        }
    }
}
