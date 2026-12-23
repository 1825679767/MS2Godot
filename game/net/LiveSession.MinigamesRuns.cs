#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Ms2.Net;
using Ms2.Ui.Hud;
using UiController = Ms2.Ui.UiController;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's minigame steps (MS2_LIVE_COMBAT_STEP, minigames:&lt;step&gt;): the quiz, the UGC OX quiz event, the typing game,
/// the hide and seek result and the micro games, each by the raw packet the server sends, through the same handler a socket packet
/// takes. A step checks that its dialog's movie loaded; the dialogs' sends run through the real socket too.
/// </summary>
public partial class LiveSession
{
    int stormShots;
    static void I16(List<byte> b, int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }

    /// <summary>One inbound packet of the profile's opcode, handled as if it came off the socket.</summary>
    void InjectInbound(Inbound op, List<byte> body) => Handle(new Ms2.Net.Wire.RawPacket(game.Profile.Number(op), body.ToArray()));

    internal async Task<bool> MinigamesStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("minigames:")) return false;
        string name = step[10..];
        async Task<bool> Loaded<T>(Func<T> get, string what, string pic) where T : UiController
        {
            await until(() => get()?.Host?.Entity != null, 300);
            await frames(30);
            bool ok = get()?.Host?.Entity != null;
            shot(pic);
            check($"minigames: {what} opens and loads its movie", ok);
            return ok;
        }
        List<byte> Home(byte sub) { var b = new List<byte> { 10, sub }; return b; }
        switch (name)
        {
            case "quizcard":     // QuizEvent mode 0 (the question), then mode 1 (the answer)
            {
                var b = new List<byte> { 0 };
                Unicode(b, "Animals"); Unicode(b, "Is a cat an animal?"); Unicode(b, ""); I32(b, 15);
                InjectInbound(Inbound.QuizEvent, b);
                await Loaded(() => hud.QuizCard, "the quiz card (QuizEvent mode 0)", "minigames_quizcard.png");
                var a = new List<byte> { 1, 1 };
                Unicode(a, "Yes"); I32(a, 7);
                InjectInbound(Inbound.QuizEvent, a);
                await frames(30);
                shot("minigames_quizcard_answer.png");
                break;
            }
            case "quizcount":    // QuizEvent mode 0 with 7 s: the countdown digit counts 5 .. 1 once a second and stops on its frame
            {
                var b = new List<byte> { 0 };
                Unicode(b, "Animals"); Unicode(b, "Is a cat an animal?"); Unicode(b, ""); I32(b, 7);
                InjectInbound(Inbound.QuizEvent, b);
                if (!await Loaded(() => hud.QuizCard, "the quiz card (countdown)", "minigames_quizcount_0.png")) break;
                var host = hud.QuizCard.Host;
                var shown = new List<string>();
                bool steady = true;
                for (int sec = 0; sec < 8; sec++)
                {
                    // the digit sits on frame 10 - remain; a clip left playing would drift off it between two samples
                    for (int k = 0; k < 4; k++)
                    {
                        await frames(15);
                        int remain = hud.QuizCard.CountDown.Remain;
                        if (host.Child("m_countDown") is { } clip && host.Child("m_number", clip) is { } num
                            && host.Get(num, "currentFrame") is { } f)
                        {
                            int fr = System.Convert.ToInt32(f);
                            if (remain > 0 && remain <= hud.QuizCard.CountDown.Count && fr != 10 - remain) steady = false;
                            shown.Add($"{remain}:{fr}");
                        }
                    }
                    shot($"minigames_quizcount_{sec + 1}.png");
                }
                GD.Print($"live: quiz countdown remain:frame samples: {string.Join(" ", shown)}");
                check("minigames: the countdown digit sits on frame 10 - remain", steady);
                break;
            }
            case "oxcreate":     // HomeAction 10 sub 0 (the fees) opens the create form
            {
                var b = Home(0); b.Add(3); I32(b, 100); I32(b, 500); I32(b, 1000);
                InjectInbound(Inbound.HomeAction, b);
                if (await Loaded(() => hud.QuizCreate, "the OX quiz create form (HomeAction 10 sub 0)", "minigames_oxcreate.png"))
                {
                    check("minigames: the create form holds the three fees", hud.QuizCreate.Fees.Count == 3);
                    hud.QuizCreate.OnCallback("OnCreate", new object[] { 500, 2, 3 });       // the HomeAction 10 sub 0 send
                    await frames(30);
                }
                break;
            }
            case "oxcreated":    // sub 4: the quiz buttons open, the form closes
            {
                var b = Home(4); I64(b, 500); I32(b, 1); I32(b, 30000); I32(b, 5); I32(b, 60000);
                InjectInbound(Inbound.HomeAction, b);
                if (await Loaded(() => hud.OxQuiz, "the OX quiz buttons (HomeAction 10 sub 4)", "minigames_oxcreated.png"))
                {
                    check("minigames: the create form closed", hud.QuizCreate == null);
                    hud.OxQuiz.OnCallback("OnQuizPromote", Array.Empty<object>());         // the HomeAction 10 sub 1 send
                    await frames(30);
                }
                break;
            }
            case "oxentrant":    // sub 0xd, another host, step 10: the welcome dialog
            {
                var b = Home(0xd); I64(b, OwnAccountId + 1); b.Add(10); b.Add(1); I64(b, 1000); I64(b, 2000);
                InjectInbound(Inbound.HomeAction, b);
                await Loaded(() => hud.QuizWelcome, "the OX quiz welcome (HomeAction 10 sub 0xd, step 10)", "minigames_oxentrant.png");
                break;
            }
            case "oxhost":       // sub 0xd, the own account, step 0xb: the host question dialog; then sub 0xc mode 3: the answer pad
            {
                var b = Home(0xd); I64(b, OwnAccountId); b.Add(0xb); b.Add(2); I64(b, 1000); I64(b, 2000);
                InjectInbound(Inbound.HomeAction, b);
                if (await Loaded(() => hud.QuizHost, "the OX quiz host dialog (HomeAction 10 sub 0xd, step 0xb)", "minigames_oxhost.png"))
                {
                    var s = Home(0xc); s.Add(1); s.Add(8);
                    InjectInbound(Inbound.HomeAction, s);
                    await frames(20);
                    check("minigames: the host state enables the submit button", hud.QuizHost?.SubmitEnabled == true);
                }
                var p = Home(0xc); p.Add(3); p.Add(8);
                InjectInbound(Inbound.HomeAction, p);
                await Loaded(() => hud.QuizSelect, "the OX answer pad (HomeAction 10 sub 0xc, mode 3)", "minigames_oxselect.png");
                break;
            }
            case "typing":       // the Trigger Ui sub 0xc: a typing game of 4 digits in 20 s
            {
                var b = new List<byte> { game.Profile.IsGms2 ? (byte)8 : (byte)9, 0xc }; I32(b, 4); I32(b, 20000);
                InjectInbound(Inbound.Trigger, b);
                if (await Loaded(() => hud.TypingGameDialog, "the typing game (Trigger Ui sub 0xc)", "minigames_typing.png"))
                    check("minigames: the typing game holds the keys", Ms2.Ui.InputBlock.TypingGame);
                break;
            }
            case "hideseek":     // HideAndSeek mode 8: the result
            {
                var b = new List<byte> { 8 }; I32(b, selfObject); I32(b, 3); I32(b, 20300001); I32(b, 7); I32(b, 5);
                InjectInbound(Inbound.HideAndSeek, b);
                await Loaded(() => hud.HideAndSeekResultDialog, "the hide and seek result (HideAndSeek mode 8)", "minigames_hideseek.png");
                break;
            }
            case "oxresult":     // DungeonReward mode 1 as the server writes a minigame record: round 3 of 10, 1000 mesos (a 2 entrant OX game, pot 2000, 50% to the winner)
            {
                var b = new List<byte> { 1 }; I32(b, 3); I32(b, 10);
                I32(b, 3); b.Add(1); I32(b, 1000); b.Add(2); I32(b, 0); b.Add(3); I32(b, 0);     // the Meso, Exp and Prestige lines
                I32(b, 0);                                                                        // no items
                InjectInbound(Inbound.DungeonReward, b);
                await until(() => hud.DungeonRewardOpenScripted, 300);
                await frames(120);
                shot("minigames_oxresult.png");
                string meso = hud.DungeonRewardMesoScripted();
                GD.Print($"live: minigames: the result window shows mesos '{meso}' ({hud.DungeonRewardText()})");
                check("minigames: the result window opens and shows the paid 1,000 mesos", hud.DungeonRewardOpenScripted && meso.Replace(",", "") == "1000");
                break;
            }
            case "rps":          // Microgame sub 4 (the reset): the card window; a card pick goes out
            {
                // The partner id is a character id of a PC in the field (FUN_141bd1530 finds the own PC too): the own one stands in.
                if (OwnFieldCharacterId is not { } partner) { GD.Print("live: minigames: rps skipped, no own PC in the field"); break; }
                var req = new List<byte>(); I16(req, 0xc); I64(req, partner);     // RpsRequestSent: the rock paper scissors state (waiting for the partner)
                InjectInbound(Inbound.Microgame, req);
                var b = new List<byte>(); I16(b, 4);
                InjectInbound(Inbound.Microgame, b);
                if (await Loaded(() => hud.MicroRps, "the rock paper scissors window (Microgame sub 4)", "minigames_rps.png"))
                {
                    hud.MicroRps.OnCallback("onSelectCard", new object[] { 1 });
                    hud.MicroRps.OnCallback("onSelectTimeUp", System.Array.Empty<object>());   // the pick goes out (SendMicrogame)
                    await frames(30);
                }
                break;
            }
            case "dance":        // Microgame sub 0x12 (the start): the dance window; the event and message windows open
            {
                if (OwnFieldCharacterId is not { } partner) { GD.Print("live: minigames: dance skipped, no own PC in the field"); break; }
                // The start needs the running couple dance event (sub 0x12 reads its stage count and does nothing without it).
                if (CoupleDanceValue.Get() == null) { GD.Print("live: minigames: dance skipped, the server runs no couple dance event"); break; }
                var req = new List<byte>(); I16(req, 0x10); I32(req, 9); I64(req, partner);     // DanceRequestSent: the dance state (waiting for the partner)
                InjectInbound(Inbound.Microgame, req);
                var b = new List<byte>(); I16(b, 0x12); I32(b, 9);
                InjectInbound(Inbound.Microgame, b);
                await Loaded(() => hud.MicroDance, "the couple dance window (Microgame sub 0x12)", "minigames_dance.png");
                hud.OpenMicroDanceMessage();
                await Loaded(() => hud.MicroDanceMessage, "the couple dance message", "minigames_dancemsg.png");
                hud.OpenCoupleDanceEvent();
                await Loaded(() => hud.CoupleDanceEvent, "the couple dance event window", "minigames_danceevent.png");
                break;
            }
            case "survivalqueue":    // the Mushking Royale window by its menu entry: the solo queue and out of it again, by the server's states
            {
                hud.MapleSurvivalMenuScripted();
                await Loaded(() => hud.MapleSurvivalLobby, "the Mushking Royale window", "minigames_survival_lobby.png");
                if (hud.MapleSurvivalLobby is not { } lobby) break;
                lobby.OnRegister();
                await until(() => MapleSurvival.State == 1, 300);
                await frames(20);
                shot("minigames_survival_queued.png");
                check("minigames: the server queues the player (state 1)", MapleSurvival.State == 1);
                if (MapleSurvival.State != 1) break;     // refused: nothing to leave
                lobby.OnUnregister();
                await until(() => MapleSurvival.State == 0, 300);
                await frames(20);
                shot("minigames_survival_left.png");
                check("minigames: the server takes the player out of the queue (state 0)", MapleSurvival.State == 0);
                break;
            }
            case var s when s.StartsWith("storm=", StringComparison.Ordinal):
            {
                // storm=<hex body>: one SurvivalEvent at its exact length (a GM raw packet pads the 1-byte modes to 4), then the
                // storm's field effects and minimap markers logged and shot
                var body = new List<byte>(Convert.FromHexString(s[6..].Replace(" ", "")));
                InjectInbound(Inbound.SurvivalEvent, body);
                await frames(30);
                GD.Print($"live: minigames: storm {body[0]}: {hud.StormFxSummary()}");
                shot($"minigames_storm_{stormShots++}.png");
                break;
            }
            default: return false;     // the other minigame windows (marble, cards, maker, arcade, pvp) are LiveSession.Combat.cs's
        }
        return true;
    }
}
#endif
