#if MS2_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Ms2.Formats.Model;
using Ms2.Ui;

namespace Ms2.Devtools;

/// <summary>The debug endpoint's "interact" command, apart from the engine so a test can drive it.</summary>
public static class InteractCommand
{
    /// <summary>
    /// interact {action=list|use, object, row, max}: the field's interact objects (LiveInteractObjects), and the action key's
    /// press on one of them picked by name instead of by the poll. "list" (default) returns the nearest objects with their
    /// name, row id, kind, state, position, distance to the player, the row's interaction distance and react time. "use" takes
    /// <c>object</c> (the entity name as "list" shows it, any case) or <c>row</c> (the nearest object of that row id, any
    /// range) and runs <see cref="LiveInteractObjects.UseByName"/>: the client's own pick (the nearest reactable object within its
    /// row's interaction distance, not restricted) must be that object, then the client's gates (InteractAction::vfunc_2
    /// @0x1409582b0, actionkeyobject.cpp:1532-1602) and the packet the client sends (CInteractObject::vfunc_10
    /// @0x1413fe440, interactobject.cpp:614-624: InteractObject 0x31 mode 0x0c + the name when the row's reactTime is 0; a timed
    /// row enters StateInteraction, mode 0x0b + the cast). Out of reach, a nearer object, a restriction: refused with a <c>why</c>
    /// and nothing sent. <c>force=true</c> (off by default) skips the pick and is echoed as <c>forced</c>. <c>used</c> is true only
    /// when a packet left (sends before/after, <c>LiveSession.InteractSends</c>).
    /// A trigger step that waits on object_interacted is driven this way instead of by "trigger reset".
    /// </summary>
    /// <param name="io">The field's interact objects; null when there is no live field.</param>
    /// <param name="hasPlayer">The own player exists.</param>
    /// <param name="me">The player's position in MS2 axes.</param>
    /// <param name="sends">Reads the session's count of InteractObject sends (<c>LiveSession.InteractSends</c>).</param>
    public static JsonNode Run(Request r, LiveInteractObjects io, bool hasPlayer, Vec3 me, int fieldId, Func<int> sends)
    {
        if (io == null || !hasPlayer)
            return new JsonObject { ["error"] = "no live field with an own player and interact objects (is the character in a field?)" };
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
                return new JsonObject { ["field"] = fieldId, ["total"] = rows.Count, ["sends"] = sends(), ["objects"] = arr };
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
                int before = sends();
                double dist = Distance(me, o.Position);
                bool force = r.GetBool("force", false);
                bool ok = io.UseByName(o.Name, me, out string refusal, force);
                int sent = sends() - before;
                var res = new JsonObject
                {
                    ["used"] = ok && sent > 0, ["sent"] = sent, ["sends"] = sends(), ["object"] = Describe(o, dist),
                    ["casting"] = io.IsCasting, ["forced"] = force,
                };
                if (refusal != null) res["why"] = refusal;
                else if (!ok) res["why"] = o.State != 1 ? "the object is not in state 1 (usable)" : "a client gate refused it (see the game log)";
                else if (sent == 0) res["why"] = "no packet left (a ride-off comes first, or nothing usable was in reach)";
                if (force) res["note"] = "forced: the poll's pick was skipped, a send the client cannot make";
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
