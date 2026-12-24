using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// A spoken line that goes on over the next screen. The client cuts its voices as another map is loaded (CEffectService,
/// FUN_1411a6490); the job page and the character list stand in one map, so a job's line said on the page plays to its end over
/// the list (Prev and Escape). Here each of the two screens is a scene with a field audio of its own, whose voices end with it:
/// the line's player is handed to a node at the tree's root as the page's audio leaves.
/// </summary>
public partial class FieldAudio
{
    static CarriedLine carriedLine;

    /// <summary>A line of a screen that left still plays.</summary>
    public static bool CarriedLinePlays => carriedLine is { } c && IsInstanceValid(c) && c.Plays;

    /// <summary>The sound of <paramref name="voice"/> (<see cref="PlayEventVoice"/>'s return) goes on when this audio leaves the
    /// tree, until it ends or <see cref="StopCarriedLine"/>. Nothing when it does not play now.</summary>
    public void CarryVoice(int voice)
    {
        if (!VoicePlaying(voice)) return;
        StopCarriedLine();
        carriedLine = new CarriedLine(this, voice);
        // at once, not deferred: a node queued for the tree would be left over by a quit in between
        GetTree().Root.AddChild(carriedLine);
    }

    /// <summary>Another map is loaded: the line of the screen before ends.</summary>
    public static void StopCarriedLine()
    {
        if (carriedLine is { } c && IsInstanceValid(c)) c.Drop();
        carriedLine = null;
    }

    /// <summary>This audio leaves: the line to carry, if it still plays, goes to its new parent with its place in the pool.</summary>
    void GiveCarriedLine()
    {
        if (carriedLine is not { } c || !IsInstanceValid(c) || !c.IsInsideTree() || c.Giver != this || ui == null) return;
        int slot = ui.EventLimits.SlotOf(c.Ticket);
        // its player left the tree before this node, which pauses it: Playing is false then
        if (slot < 0 || !Owns3d(slot) || voices3d[slot] is not { } v || !IsInstanceValid(v) || !v.Playing && !v.StreamPaused) return;
        if (followed3d[slot] != null) { followed3d[slot] = null; following3d--; }
        gains3d.Clear(slot);
        voices3d[slot] = null;
        tickets3d[slot] = 0;
        RemoveChild(v);
        c.Adopt(v, ui.EventLimits);
    }

    sealed partial class CarriedLine : Node
    {
        public readonly FieldAudio Giver;
        public readonly int Ticket;
        UiEventLimits pool;
        AudioStreamPlayer3D voice;
        bool dropped;

        public CarriedLine(FieldAudio giver, int ticket) { Giver = giver; Ticket = ticket; Name = "CarriedLine"; }

        public bool Plays => voice != null && IsInstanceValid(voice) && voice.Playing;

        public void Adopt(AudioStreamPlayer3D v, UiEventLimits limits)
        {
            (voice, pool) = (v, limits);
            AddChild(v);
            pool.Bind(Ticket, Drop);   // a newer sound may take its voice
        }

        public void Drop()
        {
            if (dropped) return;
            dropped = true;
            if (voice != null && IsInstanceValid(voice)) voice.Stop();
            pool?.Release(Ticket);
            QueueFree();
        }

        public override void _ExitTree()
        {
            pool?.Release(Ticket);
            if (carriedLine == this) carriedLine = null;
        }

        public override void _Process(double delta)
        {
            if (voice == null)
            {
                // the line ended before its screen left
                if (!IsInstanceValid(Giver) || !Giver.IsInsideTree()) Drop();
                return;
            }
            if (!IsInstanceValid(voice) || !voice.Playing && !voice.StreamPaused) { Drop(); return; }
            // it was said at the listener's place, at its full volume: it stays there
            var view = GetViewport();
            if (view.GetAudioListener3D() is { } ear) voice.GlobalPosition = ear.GlobalPosition;
            else if (view.GetCamera3D() is { } cam) voice.GlobalPosition = cam.GlobalPosition;
        }
    }
}
