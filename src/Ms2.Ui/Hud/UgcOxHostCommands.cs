using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UGC OX Quiz host quick-slot command dispatcher (<c>FUN_140dffeb0</c>, <c>unit_140dfef30_ugcoxevent.cpp:382-445</c>;
/// invoked by <c>CKeyTable::FUN_14142bb10</c>, <c>keytable.cpp:991-996</c>) and move-home confirmation flow
/// (<c>FUN_140dff3a0</c> / <c>FUN_140dff8d0</c>, <c>unit_140dfef30_ugcoxevent.cpp:216-229, 302-314</c>;
/// invoked by <c>UIMessenger::vfunc_45</c> <c>"joinUGCEvent"</c>, <c>uimessenger.cpp:4771-4790</c>).
/// </summary>
public sealed class UgcOxHostCommands
{
    /// <summary>s_nCameraObject: currently toggled trigger camera object id, or -1 when none.</summary>
    public int CameraObject { get; private set; } = -1;

    /// <summary>Resets <see cref="CameraObject"/> when leaving the event field or closing the host session.</summary>
    public void ResetCamera() => CameraObject = -1;

    /// <summary>
    /// <c>CKeyTable::FUN_14142bb10</c> (<c>keytable.cpp:991-996</c>): executes <paramref name="data"/> when it carries
    /// string tag <c>0xd9</c> (<see cref="ItemData.IsUgcMapOX"/>) and <c>FunctionArgs[0] == "ugcevent"</c>.
    /// </summary>
    public bool TryExecuteQuickSlotItem(
        ItemData data,
        Action<UgcOxRequest> send,
        Action clearCameraSteps,
        Action<int, bool> queueCameraStep)
    {
        if (data == null || !data.IsUgcMapOX || data.FunctionArgs.Count == 0) return false;
        if (!string.Equals(data.FunctionArgs[0], "ugcevent", StringComparison.Ordinal)) return false;
        Execute(data.FunctionArgs, send, clearCameraSteps, queueCameraStep);
        return true;
    }

    /// <summary>
    /// <c>FUN_140dffeb0</c> (<c>unit_140dfef30_ugcoxevent.cpp:382-445</c>): handles <c>args[1]</c>:
    /// <list type="bullet">
    /// <item><c>"camera"</c>: toggles trigger camera object <c>args[2]</c> (&gt; 0) via <c>ClearCameraSteps</c> + <c>QueueCameraStep</c>.</item>
    /// <item><c>"next"</c>: sends <c>HomeAction</c> kind 10 sub <c>0x10</c>.</item>
    /// <item><c>"answer"</c>: <c>"o"</c> sends sub <c>0xb</c> byte 1; <c>"x"</c> sends sub <c>0xb</c> byte 0.</item>
    /// <item><c>"remove_wall"</c>: sends sub <c>0x11</c>.</item>
    /// <item><c>"resurrect"</c>: sends sub <c>0x12</c>.</item>
    /// </list>
    /// </summary>
    public bool Execute(
        IReadOnlyList<string> args,
        Action<UgcOxRequest> send,
        Action clearCameraSteps,
        Action<int, bool> queueCameraStep)
    {
        if (args == null || args.Count < 2) return false;
        string cmd = args[1] ?? "";
        switch (cmd)
        {
            case "camera":
            {
                int nObject = args.Count > 2 && int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                    ? parsed : 0;
                if (nObject > 0)
                {
                    clearCameraSteps?.Invoke();
                    if (CameraObject != nObject)
                    {
                        CameraObject = nObject;
                        queueCameraStep?.Invoke(nObject, true);
                    }
                    else
                    {
                        CameraObject = -1;
                        queueCameraStep?.Invoke(nObject, false);
                    }
                }
                return true;
            }
            case "next":
                send?.Invoke(new UgcOxRequest(UgcOxRequest.SubNext));
                return true;
            case "answer":
            {
                string ans = args.Count > 2 ? (args[2] ?? "") : "";
                if (string.Equals(ans, "o", StringComparison.Ordinal))
                    send?.Invoke(new UgcOxAnswer(1));
                else if (string.Equals(ans, "x", StringComparison.Ordinal))
                    send?.Invoke(new UgcOxAnswer(0));
                return true;
            }
            case "remove_wall":
                send?.Invoke(new UgcOxRequest(UgcOxRequest.SubRemoveWall));
                return true;
            case "resurrect":
                send?.Invoke(new UgcOxRequest(UgcOxRequest.SubResurrect));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>UIMessenger::vfunc_45</c> <c>"joinUGCEvent"</c> (<c>uimessenger.cpp:4788-4789</c>) -&gt;
    /// <c>FUN_1418fd330</c> (<see cref="HomeVisitGate.CanVisit"/>) -&gt; <c>FUN_140dff3a0</c> / <c>FUN_140dff8d0</c>
    /// (<c>unit_140dfef30_ugcoxevent.cpp:216-229, 302-314</c>): validates home-visit eligibility, then opens a
    /// type-<c>0x27</c> preset-1 confirmation box with <c>s_ugcox_rule_notify</c> body, <c>s_ugcox_move_home_confirm</c>
    /// title, and <paramref name="accountId"/> at arg 0; OK invokes <paramref name="sendMoveFieldMode2"/> with that account id.
    /// <paramref name="shownName"/> gives the host's name to draw (streamer mode).
    /// </summary>
    public static MessageBoxData TryRequestMoveHome(
        in HomeVisitState state,
        long accountId,
        long targetCharId,
        UgcOxRules rules,
        Func<int, string> commonById,
        Func<string, string> commonByKey,
        Action<string> showNotice,
        Func<bool> hasLocalPlayer,
        Action<long> sendMoveFieldMode2,
        Action<MessageBoxData> showBox = null,
        Func<string, string> shownName = null)
    {
        int gate = HomeVisitGate.CanVisit(state, targetCharId);
        if (gate < 0) return null;
        if (gate > 0)
        {
            string notice = commonById?.Invoke(gate);
            if (!string.IsNullOrEmpty(notice)) showNotice?.Invoke(notice);
            return null;
        }
        if (shownName != null) rules = rules with { Name = shownName(rules.Name) };
        string body = UgcOxTexts.Rules(commonByKey?.Invoke(UgcOxTexts.RuleKey), rules);
        string title = UgcOxTexts.MoveHomeConfirm(commonByKey?.Invoke(UgcOxTexts.MoveHomeConfirmKey), rules.Name);
        var box = MessageBoxQueue.CreateWithCallback(body, 0x27, (result, data) =>
        {
            if (hasLocalPlayer != null && !hasLocalPlayer()) return true;
            if (result == 0) sendMoveFieldMode2?.Invoke(data.ArgLong(0, 0));
            return true;
        });
        box.SetButtonPreset(1);
        if (commonById != null && box.Btn0.Length == 0 && box.Btn1.Length == 0)
            box.SetButtonLabels(commonById(0x477), commonById(0x478), "");
        box.Title = title;
        box.Append(accountId);
        (showBox ?? MessageBoxQueue.Show)(box);
        return box;
    }

    /// <summary>
    /// HomeAction 10 sub 5, <c>FUN_140e00690</c> (<c>unit_140dfef30_ugcoxevent.cpp:501-530</c>): the event's own host moves to
    /// the event map at once (RequestMoveField mode 0, map and portal) and gets no box; anyone else gets a type-<c>0x27</c>
    /// preset-1 box with the rules (<c>FUN_140e011c0</c>) under the <c>s_ugcox_move_eventmap_confirm</c> title, the map, the
    /// portal and the fee as args 0-2. Its OK (<c>FUN_140dff700</c>, <c>:273-295</c>) shows <c>s_ugcox_enter_fail_entry_fee_lack</c>
    /// when the mesos are below the fee, else moves; without a local player nothing happens.
    /// </summary>
    public static MessageBoxData OnMove(
        UgcOxMove m,
        long ownAccountId,
        Func<string, string> commonByKey,
        Func<bool> hasLocalPlayer,
        Func<long> mesos,
        Action<string> showNotice,
        Action<int, int> sendMoveFieldMode0,
        Action<MessageBoxData> showBox = null,
        Func<string, string> shownName = null)
    {
        if (m.HostAccount == ownAccountId)
        {
            if (hasLocalPlayer == null || hasLocalPlayer()) sendMoveFieldMode0?.Invoke(m.MapId, m.PortalId);
            return null;
        }
        var rules = shownName != null ? m.Rules with { Name = shownName(m.Rules.Name) } : m.Rules;
        string body = UgcOxTexts.Rules(commonByKey?.Invoke(UgcOxTexts.RuleKey), rules);
        var box = MessageBoxQueue.CreateWithCallback(body, 0x27, (result, data) =>
        {
            if (hasLocalPlayer != null && !hasLocalPlayer()) return true;
            if (result != 0) return true;
            long fee = data.ArgLong(2, 0);
            if ((mesos?.Invoke() ?? 0) < fee)
            {
                showNotice?.Invoke(commonByKey?.Invoke(UgcOxTexts.EntryFeeLackKey) ?? "");
                return true;
            }
            sendMoveFieldMode0?.Invoke(data.ArgInt(0, 0), data.ArgInt(1, 0));
            return true;
        });
        box.SetButtonPreset(1);
        box.Title = commonByKey?.Invoke(UgcOxTexts.MoveConfirmKey) ?? "";
        box.Append((uint)m.MapId);
        box.Append((uint)m.PortalId);
        box.Append(m.Rules.Fee);
        (showBox ?? MessageBoxQueue.Show)(box);
        return box;
    }
}
