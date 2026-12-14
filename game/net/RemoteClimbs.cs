using System;
using Godot;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

/// <summary>
/// The field's ladders and ropes (<see cref="Climbables"/>, Godot space) as another player's climbing states read them
/// (<see cref="IRemoteClimbs"/>, the client's space): PC::FUN_141659b80 from the PC's feet, an entity by its index in
/// <see cref="Climbables.All"/>. The field's list is read at each call, so a field change finds the new one.
/// </summary>
public sealed class RemoteClimbs : IRemoteClimbs
{
    readonly Func<Climbables> field;

    public RemoteClimbs(Func<Climbables> field) => this.field = field;

    static Vector3 G(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);
    static System.Numerics.Vector3 M(Vector3 g) => new(g.X, -g.Z, g.Y);

    public int Find(System.Numerics.Vector3 feet, int kind, bool rope, float height)
    {
        if (field() is not { } f) return -1;
        var c = rope ? f.FindRope(G(feet), kind, height) : f.Find(G(feet), kind);
        return c == null ? -1 : f.All.IndexOf(c);
    }

    public System.Numerics.Vector3 Position(int climb) =>
        field() is { } f && (uint)climb < (uint)f.All.Count ? M(f.All[climb].Position) : default;

    public bool Usable(int climb) => field() is { } f && (uint)climb < (uint)f.All.Count && f.All[climb].Usable;

    public float Yaw(int climb) => field() is { } f && (uint)climb < (uint)f.All.Count ? f.All[climb].YawDeg : 0f;

    public float Extrude(int climb) => field() is { } f && (uint)climb < (uint)f.All.Count ? f.All[climb].Extrude : 0f;
}
