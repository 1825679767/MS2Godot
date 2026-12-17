using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_enemy_option.tscn) of the Display Enemy Name status option on other players' tags
/// (UINameTag::Entity::FUN_141a60920, uinametag.cpp:554-579): a player the local player's PC::vfunc_122 finds hostile shows its
/// tag by DisplayEnemyName (m_3), any other by DisplayFriendlyName (m_2). Walks every on/off pair of the two flags over a
/// friendly, a party member and a hostile player, a player turning hostile and back (a duel or pvp flag change: the next
/// frame follows), and the option store reloaded from its saved file (a relog). With MS2_SHOT_DIR set and a window, saves
/// enemy_on.png and enemy_off.png. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagEnemyOptionCheck : Node3D
{
    static readonly string ShotDir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");
    readonly List<string> fails = new();
    int checks;
    void Check(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var cam = new Camera3D { Position = new Vector3(0, 1.5f, 6), Current = true };
        AddChild(cam);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var status = GameOptions.Current?.StatusOption;
        if (status == null) { GD.Print("name tag enemy option: FAIL no option store"); GetTree().Quit(1); return; }
        var hostileIds = new HashSet<int> { 3 };
        tags.Hostile = id => hostileIds.Contains(id);
        tags.InParty = cid => cid == 20;

        var nodes = new Dictionary<string, MovieClipNode>();
        void Add(string name, int objectId, float x)
        {
            var root = new Node3D { Name = name, Position = new Vector3(x, 0, 0) }; var model = new Node3D { Name = "Model" };
            AddChild(root); root.AddChild(model);
            tags.AddPc(root, model, "Model", new FieldAddUser
            {
                ObjectId = objectId,
                User = new UserBlock { CharacterId = objectId * 10, Name = name, Level = 50 },
            }, false);
            nodes[name] = tags.GetChild<MovieClipNode>(tags.GetChildCount() - 1);
        }
        Add("Friend", 1, -1.5f); Add("Party", 2, 0); Add("Enemy", 3, 1.5f);
        Check(tags.Count == 3, $"{tags.Count} tags, want 3");

        bool wasFriendly = status.DisplayFriendlyName, wasEnemy = status.DisplayEnemyName;
        void Expect(string what)
        {
            tags._Process(0);
            foreach (var (name, node) in nodes)
            {
                bool hostile = name == "Enemy" ? hostileIds.Contains(3) : hostileIds.Contains(name == "Friend" ? 1 : 2);
                bool want = hostile ? status.DisplayEnemyName : status.DisplayFriendlyName;
                Check(node.Visible == want, $"{what}: {name} shown {node.Visible}, want {want}");
            }
        }
        foreach (bool friendly in new[] { true, false })
            foreach (bool enemy in new[] { true, false })
            {
                status.DisplayFriendlyName = friendly; status.DisplayEnemyName = enemy;
                Expect($"friendly {friendly} enemy {enemy}");
            }

        // the relation changes (a duel starts, a pvp flag goes on): the same frame's vfunc_122 picks the other option
        status.DisplayFriendlyName = true; status.DisplayEnemyName = false;
        hostileIds.Add(1); Expect("friend turned hostile");
        hostileIds.Remove(1); Expect("friend back to friendly");
        hostileIds.Remove(3); Expect("enemy no longer hostile");
        hostileIds.Add(3); Expect("enemy hostile again");

        await Shot("enemy_off.png");
        status.DisplayEnemyName = true; Expect("enemy on");
        await Shot("enemy_on.png");

        // a relog: the saved file loads the flag back
        status.DisplayEnemyName = false;
        GameOptions.Save();
        GameOptions.ReloadAfterImport();
        status = GameOptions.Current?.StatusOption;
        Check(status != null && !status.DisplayEnemyName, $"after reload DisplayEnemyName {status?.DisplayEnemyName}");
        if (status != null) Expect("after reload");

        if (status != null) { status.DisplayFriendlyName = wasFriendly; status.DisplayEnemyName = wasEnemy; GameOptions.Save(); }
        GD.Print($"name tag enemy option: {checks} checks");
        GD.Print($"name tag enemy option: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Shot(string name)
    {
        if (string.IsNullOrEmpty(ShotDir) || DisplayServer.GetName() == "headless") return;
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        Check(img != null && img.SavePng(System.IO.Path.Combine(ShotDir, name)) == Error.Ok, $"shot {name}");
    }
}
