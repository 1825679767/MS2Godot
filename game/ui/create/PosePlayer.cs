using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot.Ui.Create;

/// <summary>
/// A sequence change of a body that is no <see cref="Player"/>, as NiActorManager makes it (<see cref="SequenceStart"/>): the KFM's
/// transition from the sequence it stands in, an ended one too; under a BLEND the new sequence holds its first frame until the
/// blend is over.
/// </summary>
public sealed class PosePlayer
{
    float hold = -1;

    /// <summary>The new sequence still holds its first frame.</summary>
    public bool Holding => hold >= 0;

    /// <summary>Starts <paramref name="name"/> with <paramref name="transition"/>, null for a cut.</summary>
    public void Play(AnimationPlayer anim, string name, KfmFile.Transition transition)
    {
        float held = SequenceStart.Hold(transition);
        hold = held > 0 ? held : -1;
        anim.Play(name, transition?.Duration ?? 0, held > 0 ? 0 : 1);
    }

    /// <summary>The body is a new one: it goes on in the sequence itself.</summary>
    public void Reset() => hold = -1;

    /// <summary>Each frame; a body that stands still (a drag holds it) keeps its blend.</summary>
    public void Tick(AnimationPlayer anim, float delta)
    {
        if (hold < 0 || anim == null || !GodotObject.IsInstanceValid(anim) || anim.SpeedScale == 0) return;
        hold -= delta;
        if (hold > 0) return;
        hold = -1;
        string name = anim.AssignedAnimation;
        anim.Play(name, 0);
        anim.Seek(0, true);
    }
}
