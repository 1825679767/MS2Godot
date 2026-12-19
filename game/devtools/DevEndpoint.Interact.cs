#if MS2_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Ms2.Devtools;
using Ms2.Formats.Model;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot;

public partial class DevEndpoint
{
    /// <summary>
    /// interact {action=list|use, object, row, max}: the field's interact objects (LiveInteractObjects), and the action key's
    /// press on one of them picked by name instead of by the poll. "list" (default) returns the nearest objects with their
    /// name, row id, kind, state, position, distance to the player, the row's interaction distance and react time. "use" takes
    /// <c>object</c> (the entity name as "list" shows it, any case) or <c>row</c> (the nearest object of that row id, any
    /// range) and runs <see cref="LiveInteractObjects.UseByName"/>: the client's gates (InteractAction::vfunc_2
    /// @0x1409582b0, actionkeyobject.cpp:1532-1602), then the packet the client sends (CInteractObject::vfunc_10
    /// @0x1413fe440, interactobject.cpp:614-624: InteractObject 0x31 mode 0x0c + the name when the row's reactTime is 0; a timed
    /// row enters StateInteraction, mode 0x0b + the cast, which needs the player in reach). The result says whether a packet
    /// left (sends before/after, <c>LiveSession.InteractSends</c>) and why not: no field, no object, out of reach, a gate refused.
    /// A trigger step that waits on object_interacted is driven this way instead of by "trigger reset".
    /// </summary>
    JsonNode Interact(Request r)
    {
        var live = LiveSession.Instance;
        var io = live?.InteractObjects;
        if (io == null || !live.HasOwnPlayer)
            return new JsonObject { ["error"] = "no live field with an own player and interact objects (is the character in a field?)" };
        var p = live.OwnPositionMs2;
        var me = new Vec3(p.X, p.Y, p.Z);
        string action = r.GetString("action", "list");
        switch (action)
        {
            case "list":
            {
                var rows = new List<(double D, LiveInteractObject O)>();
                foreach (var o in io.All) rows.Add((Distance(me, o.Position), o));
                rows.Sort((a, b) => a.D.CompareTo(b.D));
                var arr = new JsonArray();
                int max = Math.Max(1, r.GetInt("max", 20));
                for (int i = 0; i < rows.Count && i < max; i++) arr.Add(Describe(rows[i].O, rows[i].D));
                return new JsonObject { ["field"] = live.FieldId ?? 0, ["total"] = rows.Count, ["sends"] = live.InteractSends, ["objects"] = arr };
            }
            case "use":
            {
                string name = r.GetString("object");
                int row = r.GetInt("row", 0);
                LiveInteractObject o = null;
                if (!string.IsNullOrEmpty(name)) o = io.ByName(name);
                else if (row != 0)
                {
                    double best = double.MaxValue;
                    foreach (var c in io.All)
                    {
                        double d = Distance(me, c.Position);
                        if (c.RowId == row && d < best) { best = d; o = c; }
                    }
                }
                else throw new ArgumentException("interact use needs object=<entity name> or row=<row id>");
                if (o == null) return new JsonObject { ["used"] = false, ["why"] = "no such interact object on this field" };
                int before = live.InteractSends;
                double dist = Distance(me, o.Position);
                bool ok = io.UseByName(o.Name, me);
                int sent = live.InteractSends - before;
                var res = new JsonObject
                {
                    ["used"] = ok, ["sent"] = sent, ["sends"] = live.InteractSends, ["object"] = Describe(o, dist),
                    ["casting"] = io.IsCasting,
                };
                if (!ok) res["why"] = o.Row == null ? "the object has no interact row" : o.State != 1 ? "the object is not in state 1 (usable)" : "a client gate refused it (see the game log)";
                else if (sent == 0) res["why"] = "entered the interaction without a packet (timed row: out of reach or not usable)";
                else if (o.Row != null && dist > o.Row.InteractionDistance) res["note"] = "sent from outside the row's interaction distance (the poll's range test is not made)";
                return res;
            }
            default: throw new ArgumentException("unknown interact action " + action);
        }
    }

    static double Distance(Vec3 a, Vec3 b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    static JsonObject Describe(LiveInteractObject o, double dist) => new()
    {
        ["name"] = o.Name, ["row"] = o.RowId, ["kind"] = (int)o.Kind, ["state"] = (int)o.State, ["distance"] = Math.Round(dist, 1),
        ["reach"] = o.Row?.InteractionDistance ?? 0f, ["reactTimeMs"] = o.Row?.ReactTimeMs ?? 0, ["usable"] = o.Row != null && o.State == 1,
        ["position"] = new JsonArray(Math.Round((double)o.Position.X, 1), Math.Round((double)o.Position.Y, 1), Math.Round((double)o.Position.Z, 1)),
    };
}
#endif
