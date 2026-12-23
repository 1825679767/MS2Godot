using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The couple dance's names over the data's bodies: StateMicroGameCoupleDance::vfunc_9 (@0x140b89160, statemicrogame.cpp:811)
/// gives m_str to PlayAnimation as it is, so each name of the event (its dances and its steps' actions) is a sequence of
/// the body. None of them is a name of the face's emotion table, which rock-paper-scissors' actions go through (:255).
/// </summary>
[DataFixture]
public class CoupleDanceSequenceTests
{
    /// <summary>Every anim name of the CoupleDance rows of the server's GameEvent.xml: KR 900200, CN 900200 to 900202 and
    /// NA 900200 all have these 14 (nine dances, the greeting, the results of a round and of the game).</summary>
    static readonly string[] Names =
    {
        "Emotion_Dance_E", "Emotion_Dance_F", "Emotion_Dance_G", "Emotion_Dance_J", "Emotion_Dance_L", "Emotion_Dance_M",
        "Emotion_Dance_O", "Emotion_Dance_P", "Emotion_Dance_T",
        "Emotion_Hello_A", "Emotion_HandKiss_A", "Emotion_Troubled_A", "Emotion_Clapping_A", "Emotion_Happy_A",
    };

    /// <summary>A body as RemotePc plays: the emotion table of the gender's first face, and the body's own sequences.</summary>
    sealed class DataBody(PackSet packs, string body, EmotionGroup face) : IEmotionBody
    {
        public readonly List<string> Played = new();
        public EmotionRow Row(int id) => null;
        public string Animation(string name, int kind) => EmotionCast.Animation(face, name, kind);
        public EmotionPlay Play(string sequence, bool force)
        {
            if (!BodySequences.Exists(packs, body, sequence)) return default;
            if (!force && Played.Count > 0 && Played[^1] == sequence) return default;
            Played.Add(sequence);
            return new EmotionPlay(true, 1.0, false, 1.0);
        }
        public void Offsets(float nameTag, float hpBar) { }
        public void Face(string anim) { }
        public void FaceRest(bool force = true) { }
    }

    [Test, GameData]
    public void EveryNameOfTheEventIsPlayedOnAnotherPlayer([Values(0, 1)] int gender)
    {
        using var packs = new PackSet(DataSets.Dir());
        var face = new EmotionTable(packs, EmotionTable.Item).Group((uint)FaceEmotion.DefaultFace(packs, gender));
        Assert.That(face?.Find("dance_E"), Is.Not.Null, "the face has the emotion whose animation the first dance is");
        Assert.That(face.Find("dance_E").Animation(0), Is.EqualTo(Names[0]).IgnoreCase);

        var missing = new List<string>();
        foreach (string name in Names)
        {
            Assert.That(face.Find(name), Is.Null, $"{name} is a sequence name, not an emotion");
            var e = new DataBody(packs, gender == 0 ? "male" : "female", face);
            var sm = new RemotePcStates(new RemotePcStatesTests.Body()) { Emotion = e };
            sm.Spawn();
            sm.Push(RemotePcStatesTests.Rec(RemotePcStates.StateMicroGameCoupleDance, 0xad, Vector3.Zero, Vector2.Zero, 0f,
                tail: new CoupleDanceSyncTail(0x3003, true, name).ToBytes()));
            for (int i = 0; i < 12; i++) sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateMicroGameCoupleDance));
            if (!e.Played.SequenceEqual(new[] { name })) missing.Add($"{name}: played [{string.Join(", ", e.Played)}]");
        }
        Assert.That(missing, Is.Empty);
    }
}
