using System.Collections;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_close_out.tscn, game data) of the other-player close-out items of the field row:
/// - the popup menu target of another player carries the trophy sum of its proxy tally (uipartydialog.cpp:2004-2008).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteCloseOutCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int RideId = 21000021, User = 5;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    RegionSkills fx;
    PackSet packs;
    object rec;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        fx = new RegionSkills(packs, builder);
        field.AddChild(fx);
        layer = new RemoteLayer(field, builder, 1);
        var u = new FieldAddUser { ObjectId = User, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        rec = users.Contains(User) ? users[User] : null;
        Check(rec != null, "the player is missing");
        if (rec != null) Popup();
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote close out: ok" : $"remote close out: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    T Field<T>(string name) => (T)rec.GetType().GetField(name).GetValue(rec);

    void Popup()
    {
        var pc = Field<RemotePc>("Pc");
        ulong id = pc.Body.GetInstanceId();
        layer.ProxyTrophy = obj => obj == User ? 123 : null;
        var t = layer.PopupTargetOf(id, (c, p) => "img");
        Check(t is { } x && x.ObjectId == User && x.Target.Trophy == 123, $"popup trophy {t?.Target.Trophy}, the proxy's sum is 123");
        layer.ProxyTrophy = obj => null;
        t = layer.PopupTargetOf(id, (c, p) => "img");
        Check(t is { } y && y.Target.Trophy == 0, $"popup trophy without a proxy {t?.Target.Trophy}");
        GD.Print($"remote close out: popup trophy {t?.Target.Trophy}");
    }
}
