using System;
using System.Collections.Generic;
using System.Reflection;
using System.Xml.Linq;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/early_cubes.tscn, no game data) of the cube packets that come between the field's load and the
/// own FieldAddUser: a session with a loaded field and no local player gets, as wire bytes through its own handlers, another
/// builder's place (ResponseCube 0xa, with a notice), the notice's text (HomeAction 12 sub 0), a replace (0xf) and a remove
/// (0xc), and the field's cubes follow each. The client's handlers ask only the cube service (scenestategame.cpp:8360-8373,
/// :9984-10121; cubemapinformationservice_3.cpp:2717-2772). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EarlyCubesCheck : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int NoticeItem = 50400001, OtherItem = 50400002, OtherPc = 1234;

    public override void _Ready()
    {
        var fails = new List<string>();
        var notice = ObjectData.Parse(XDocument.Parse(
            "<ms2><FunctionCube ControlType=\"Notice\" DefaultState=\"1\"><noticePopup type=\"Board\"/></FunctionCube></ms2>"), 1);
        var session = new LiveSession();
        var field = new Field();
        var own = new Player();
        try
        {
            own.Cubes.Cells.InstallObjectOf = id => id is NoticeItem or OtherItem ? (5, notice) : null;
            typeof(Field).GetField("player", Any)!.SetValue(field, own);
            typeof(LiveSession).GetField("triggerField", Any)!.SetValue(session, field);
            if (typeof(LiveSession).GetField("player", Any)!.GetValue(session) != null) fails.Add("the session has a local player");
            var cells = own.Cubes.Cells;
            int cell = CubeCell.Key(2, 3, 1);

            Send(session, "OnResponseCube", Placed(ResponseCubePlace.ModePlace, cell, NoticeItem, "first", 2));
            if (cells.NoticeOf(cell) != new CubeNotice("first", 2)) fails.Add($"after the place the cube's notice is {cells.NoticeOf(cell)}");

            var w = new ByteWriter();
            w.WriteByte(12); w.WriteByte(0); w.WriteInt(cell); w.WriteUnicodeString("second"); w.WriteByte(3);
            Call(session, "OnHomeAction", typeof(HomeActionPacket), HomeActionPacket.Read(new RawPacket(0, w.ToArray()).Reader()));
            if (cells.NoticeOf(cell) != new CubeNotice("second", 3)) fails.Add($"after the text the cube's notice is {cells.NoticeOf(cell)}");

            Send(session, "OnResponseCube", Placed(ResponseCubePlace.ModeReplace, cell, OtherItem, null, 0));
            if (cells.NoticeOf(cell) != null || !Has(cells, cell)) fails.Add($"after the replace: a cube {Has(cells, cell)}, notice {cells.NoticeOf(cell)}");

            w = new ByteWriter();
            w.WriteByte(ResponseCubeRemove.Mode); w.WriteByte(0); w.WriteInt(0); w.WriteInt(OtherPc); w.WriteInt(cell); w.WriteByte(0);
            Send(session, "OnResponseCube", w.ToArray());
            if (Has(cells, cell)) fails.Add("the removed cube is still there");
        }
        catch (Exception e) { fails.Add((e.InnerException ?? e).ToString()); }
        finally
        {
            typeof(LiveSession).GetField("triggerField", Any)!.SetValue(session, null);
            session.Free(); field.Free(); own.Free();
        }
        GD.Print($"early cubes: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("early cubes: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static bool Has(CubeCellMap cells, int cell)
    {
        foreach (var f in cells.Functions.All) if (f.CellKey == cell) return true;
        return false;
    }

    static byte[] Placed(byte mode, int cell, int item, string text, byte type)
    {
        var w = new ByteWriter();
        w.WriteByte(mode); w.WriteByte(0); w.WriteInt(0); w.WriteInt(OtherPc);
        if (mode == ResponseCubePlace.ModePlace) { w.WriteInt(0); w.WriteInt(0); }
        w.WriteInt(cell); w.WriteLong(99);
        new CubeItemInfo { ItemId = item, InstanceId = 7, Count = 1 }.Write(w);
        w.WriteByte(0); w.WriteFloat(0); w.WriteInt(0);
        if (mode != ResponseCubePlace.ModePlace) return w.ToArray();
        w.WriteByte((byte)(text != null ? 1 : 0));
        if (text != null) { w.WriteUnicodeString(text); w.WriteByte(type); }
        return w.ToArray();
    }

    static void Send(LiveSession s, string handler, byte[] body) => Call(s, handler, typeof(RawPacket), new RawPacket(0, body));

    static void Call(LiveSession s, string handler, Type arg, object value) =>
        typeof(LiveSession).GetMethod(handler, Any, new[] { arg })!.Invoke(s, new[] { value });
}
