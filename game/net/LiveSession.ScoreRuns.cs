#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's played score step (MS2_LIVE_COMBAT_STEP): score:&lt;instrument item id&gt; composes a blank score when the bag has
/// no written one, uses the instrument from the bag (OpenInstrument), plays the score (CInstrumentManager::PlayScore) and checks
/// that the HUD's playing score uid (FUN_140c8dab0, petmanager.cpp:141) is that score's, and that the bag's destroy check refuses
/// it (invenslot.cpp:1428, box s_play_instrument_cant_destory_score). The dialog's close stops the play and clears the uid.
/// </summary>
public partial class LiveSession
{
    const int BlankScoreId = 35100028;

    internal async Task<bool> ScoreStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("score:")) return false;
        int instrument = int.Parse(step.Split(':')[1]);
        bool Written(Ms2.Net.Packets.EquipItem i) => i.Id == BlankScoreId && !string.IsNullOrEmpty(i.MusicWriter);
        var score = Items.All.FirstOrDefault(Written);
        if (score == null)
        {
            var blank = Items.All.FirstOrDefault(i => i.Id == BlankScoreId && string.IsNullOrEmpty(i.MusicWriter));
            if (blank == null)
            {
                hud.SubmitChatLine($"/item {BlankScoreId} -r 2");
                await until(() => (blank = Items.All.FirstOrDefault(i => i.Id == BlankScoreId && string.IsNullOrEmpty(i.MusicWriter))) != null, 60 * 5);
            }
            if (blank != null)
            {
                const string mml = "t120cdefg";
                var draft = new Ms2.Ui.Hud.ScoreDraft
                {
                    ItemUid = blank.Uid, Length = (int)Ms2.Ui.Hud.MmlScore.EndOfText(mml, 0, 0, 0), Instrument = 1, Title = "LiveScore", Mml = mml,
                };
                Send(Ms2.Net.Packets.PlayInstrumentRequest.Compose(draft.ToStream()));
                await until(() => (score = Items.All.FirstOrDefault(Written)) != null, 60 * 5);
            }
        }
        check($"{step}: a written score in the bag", score != null);
        if (!Items.All.Any(i => i.Id == instrument))
        {
            hud.SubmitChatLine($"/item {instrument}");
            await until(() => Items.All.Any(i => i.Id == instrument), 60 * 5);
        }
        await frames(30);
        string slot = hud.BagSlotScripted(instrument, Items.TabOf(instrument));
        check($"{step}: the instrument in the bag", slot != null);
        if (score == null || slot == null) return true;
        GD.Print($"live: score {step}: before the play: playing score {hud.PlayingScoreUidScripted}, destroy check {hud.BagCanDragOutScripted(score.Uid)}");
        hud.BagUseScripted(slot);
        await until(() => hud.InstrumentIsOpen, 60 * 10);
        await frames(60);
        check($"{step}: the play dialog opened", hud.InstrumentIsOpen);
        Ms2.Ui.Hud.MessageBoxData box = null;
        hud.WatchBagBoxes(b => box = b);
        bool played = hud.InstrumentPlayScoreScripted(score.Uid);
        await frames(60);
        long playing = hud.PlayingScoreUidScripted;
        int destroy = hud.BagCanDragOutScripted(score.Uid);
        await frames(15);
        GD.Print($"live: score {step}: play {played}, playing score {playing} (score {score.Uid}), destroy check {destroy}, box '{box?.Msg}', state {hud.InstrumentState}");
        shot("score_playing.png");
        check($"{step}: the played score is the playing score", played && playing == score.Uid);
        check($"{step}: the bag refuses to destroy the playing score", destroy == 0 && box != null);
        while (hud.ShownBoxScripted() is { } b) { hud.BagBoxAnswerScripted(b, 0, b.Extra ?? ""); await frames(15); }
        hud.WatchBagBoxes(null);
        hud.InstrumentCloseScripted();
        await until(() => !hud.InstrumentIsOpen, 60 * 5);
        await frames(30);
        GD.Print($"live: score {step}: after the close: playing score {hud.PlayingScoreUidScripted}");
        check($"{step}: the close clears the playing score", hud.PlayingScoreUidScripted == 0);
        return true;
    }
}
#endif
