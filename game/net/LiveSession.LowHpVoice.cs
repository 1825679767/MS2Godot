using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// The own Stat packet (CSceneStateGame::OnStat) and the voice it plays at 30 % health.
public partial class LiveSession
{
    /// <summary>One own Stat (0x2E): the values reach the HUD data and the own character, then the health's sound plays, then the
    /// listeners hear of it (scenestategame.cpp:9432-9489).</summary>
    void OnOwnStat(PlayerStat st)
    {
        var before = LowHpVoice.Health.Of(Me);
        ApplyStat(st);
        Me.Apply(st);
        OwnMoveSpeed.Apply(Me.Stats2);
        if (LowHpVoice.SoundFor(before, LowHpVoice.Health.Of(Me)) is { } sound) Ms2.Ui.UiSound.Play(sound);
        OwnStatReceived?.Invoke(Me.Stats2[PlayerStat.Health], Me.Stats0[PlayerStat.Health]);
    }
}
