using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// CBlockManager (client/ms2/blockmanager.cpp) over CBlockChecker (commonfiles/blockchecker.cpp): the account blocks the
/// server sends (AdminBlock 0x62), one per kind 1..10, the actions each kind blocks, and the texts and boxes that tell the
/// player. A block counts while its expiry is not before the server clock (CBlockChecker::IsExpired @0x1401ca720).
/// </summary>
public sealed class BlockBook
{
    /// <summary>The checker's records (SetCount(11) in the ctor @0x1401c9a00); slot 0 is never set.</summary>
    readonly AccountBlock[] records = new AccountBlock[11];

    /// <summary>GetServerTime.</summary>
    public Func<long> ServerNow = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>CMsTime's zone offset (GetYear .. GetSecond read the local calendar).</summary>
    public Func<long> ZoneOffset = () => 0;
    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>The common string of a key (FUN_14028dfa0's format).</summary>
    public Func<string, string> CommonByKey = k => MessageBoxData.CommonByKey(k);
    /// <summary>FUN_1412751b0(text, 0x14): the system chat line; null while no HUD shows it.</summary>
    public Action<string> Notice;
    /// <summary>FUN_140d73c60 / FUN_14151f150: show a message box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>CFeatureManager::IsRegionKR.</summary>
    public Func<bool> RegionKr = () => false;

    /// <summary>The block of a kind, expired or not (the checker's slot); null outside 1..10.</summary>
    public AccountBlock Record(int kind) => kind is >= 1 and <= 10 ? records[kind] : null;

    /// <summary>The notices that came while <see cref="Notice"/> was null. The blocks come with the login: the client's chat log
    /// is there by then (CreateAllDialogs in CUIService::OnInit), ours comes with the HUD.</summary>
    readonly List<Func<string>> held = new();

    void Say(Func<string> text)
    {
        if (Notice != null) Notice(text());
        else held.Add(text);
    }

    /// <summary>Shows the held notices; the HUD calls it once <see cref="Notice"/> and the strings are set.</summary>
    public void ShowHeldNotices()
    {
        if (Notice == null) return;
        foreach (var text in held) Notice(text());
        held.Clear();
    }

    /// <summary>CBlockChecker::IsExpired @0x1401ca720.</summary>
    bool IsExpired(AccountBlock r) => r == null || r.Expiry < ServerNow();

    /// <summary>CBlockManager::OnBlockPacket @0x140a2f730 (blockmanager.cpp:85).</summary>
    public void Apply(AdminBlockPacket packet)
    {
        switch (packet)
        {
            case AdminBlockPacket.Blocks b:
                foreach (var r in b.Records)
                {
                    Set(r);
                    switch (r.Kind)
                    {
                        case 2: Say(() => Common(0x434)); break;
                        case 4: Say(() => Common(0x439)); break;
                        case 10:
                        {
                            // CMsTime t(expiry); AddDays(t, 1): the month and day after the block ends
                            var t = Quest.QuestTime.LocalTm(r.Expiry + 86400, ZoneOffset());
                            Say(() => Quest.ClientFormat.Format(CommonByKey("s_admin_block_cash_out") ?? "", t.Month, t.Day));
                            break;
                        }
                    }
                }
                break;
            case AdminBlockPacket.Removed rm:
                Remove(rm.Id);
                break;
            case AdminBlockPacket.Expiry e:
                SetExpiry(e.Id, e.NewExpiry);
                if (e.Delta < 0)
                {
                    if (e.Type == 2) Say(() => Quest.ClientFormat.Format(Common(0x435), -e.Delta));
                    else if (e.Type == 4) Say(() => Quest.ClientFormat.Format(Common(0x43a), -e.Delta));
                }
                break;
        }
    }

    /// <summary>CBlockChecker::Set @0x1401c9ea0: a kind outside 1..10 asserts and is not kept.</summary>
    public void Set(AccountBlock r)
    {
        if (r.Kind is >= 1 and <= 10) records[r.Kind] = r;
    }

    /// <summary>CBlockChecker::Remove @0x1401c9f40: the first slot holding the id, expired or not.</summary>
    public void Remove(long id)
    {
        for (int i = 1; i < 11; i++)
            if (records[i] != null && records[i].Id == id) { records[i] = null; return; }
    }

    /// <summary>CBlockChecker::FindId @0x1401c9ab0: the first live block with the id.</summary>
    int FindId(long id)
    {
        for (int i = 1; i < 11; i++)
            if (!IsExpired(records[i]) && records[i].Id == id) return i;
        return 0;
    }

    /// <summary>CBlockChecker::SetExpiry @0x1401ca2a0: a live block with the id takes the new expiry.</summary>
    public void SetExpiry(long id, long expiry)
    {
        int i = FindId(id);
        if (i != 0) records[i] = records[i] with { Expiry = expiry };
    }

    /// <summary>CBlockChecker::Clear @0x1401ca390 (CBlockManager::ClearBlocks @0x140a2f700).</summary>
    public void Clear() => Array.Clear(records);

    /// <summary>CBlockManager::FindBlockedAction @0x140a2f620: CBlockChecker::FindAction (@0x1401c9cb0, the first live kind
    /// in 1..10 that blocks the action), null when its expiry is before the server clock.</summary>
    public AccountBlock FindBlockedAction(int action)
    {
        for (int i = 1; i < 11; i++)
        {
            if (IsExpired(records[i])) continue;
            if (IsBlockedAction(i, action)) return records[i].Expiry < ServerNow() ? null : records[i];
        }
        return null;
    }

    /// <summary>The actions each kind blocks (IsBlockedAction's bit sets); index = kind.</summary>
    static readonly ulong[] ActionBits = Bits(
        new int[0], new[] { 1 }, new[] { 2, 3, 13, 14, 4, 5, 33, 8, 9, 10, 11, 15, 16 }, new[] { 7, 8 },
        new[] { 3, 13, 4, 5, 33, 8, 9, 10, 11, 15, 14, 16 }, new[] { 33, 34, 35, 37, 38, 39, 40, 20, 32 }, new[] { 2 },
        new[] { 11 }, new[] { 17, 18, 19, 30, 31, 32, 20, 37, 38, 33, 34, 35 }, new[] { 1 }, new[] { 36, 34, 6, 32, 37, 39, 20 });

    static ulong[] Bits(params int[][] sets) => sets.Select(s => s.Aggregate(0UL, (b, a) => b | 1UL << a)).ToArray();

    /// <summary>The number of actions the bit set holds (Unk_BlockBits&lt;43&gt;); a larger action tests false.</summary>
    public const int ActionCount = 43;

    /// <summary>CBlockChecker::IsBlockedAction @0x1401ca7a0 (blockchecker.cpp:167).</summary>
    public static bool IsBlockedAction(int type, int action) =>
        type is >= 1 and <= 10 && (uint) action < ActionCount && (ActionBits[type] & 1UL << action) != 0;

    /// <summary>GetBlockMessageId @0x1401ca560 (blockchecker.cpp:126).</summary>
    public static int MessageId(int type, int action)
    {
        switch (type)
        {
            case 2: return action == 2 ? 0x433 : 0x432;
            case 4: return 0x432;
            case 8: return 0x452;
        }
        return action switch
        {
            1 => 1089, 2 => 1090, 3 => 1094, 4 => 1093, 5 => 1091, 33 => 1092, 7 => 1095, 8 => 1096, 9 => 1097, 10 => 1098,
            11 => 1099, 13 => 1100, 14 => 1101, 15 => 1102, 16 => 1103,
            20 or 32 or 34 or 35 or 37 or 38 or 39 or 40 => 0x451,
            _ => 0x453,
        };
    }

    /// <summary>The six CMsTime parts (year, month, day, hour, minute, second) of a server time.</summary>
    object[] DateParts(long t) => DateParts(t, ZoneOffset());

    static object[] DateParts(long t, long zone)
    {
        var d = Quest.QuestTime.LocalTm(t, zone);
        return new object[] { d.Year, d.Month, d.Day, d.Hour, d.Minute, d.Second };
    }

    /// <summary>GetBlockActionMessage @0x1401ca400: 0x432 / 0x438 take the expiry's date parts, the rest are plain.</summary>
    public string ActionMessage(AccountBlock r, int action)
    {
        int id = MessageId(r.Kind, action);
        return id is 0x432 or 0x438 ? Quest.ClientFormat.Format(Common(id), DateParts(r.Expiry)) : Common(id);
    }

    /// <summary>FUN_140a2fcd0 @0x140a2fcd0: string 0x450 with the start's and the expiry's date parts (the block's span).</summary>
    public string SpanText(AccountBlock r) => SpanText(Common(0x450), r.Start, r.Expiry, ZoneOffset());

    /// <summary>FUN_140a2fcd0 of two server times: <paramref name="format"/> is the common string 0x450.</summary>
    public static string SpanText(string format, long from, long to, long zone) =>
        Quest.ClientFormat.Format(format, DateParts(from, zone).Concat(DateParts(to, zone)).ToArray());

    /// <summary>FindBlockedAction, then GetStringCommon(0x446) + FUN_140a2fcd0: the blocked upload's chat line
    /// (ugcmanager_4.cpp:1332), or null.</summary>
    public string BlockedSpanLine(int action) => FindBlockedAction(action) is { } r ? Common(0x446) + SpanText(r) : null;

    /// <summary>FindBlockedAction then GetBlockActionMessage: the text of the block on the action, or null.</summary>
    public string BlockedMessage(int action) => BlockedMessage(action, action);

    /// <summary>FindBlockedAction(action), then GetBlockActionMessage(block, messageAction): the drop picks find their own
    /// action and tell 0x20's text (dropitem.cpp:960, mypc.cpp:4802).</summary>
    public string BlockedMessage(int action, int messageAction) =>
        FindBlockedAction(action) is { } r ? ActionMessage(r, messageAction) : null;

    /// <summary>FindBlockedAction then ShowBlockNotice: true (the notice shown) when the action is blocked.</summary>
    public bool Blocked(int action, IMessageBoxListener listener = null)
    {
        if (FindBlockedAction(action) is not { } r) return false;
        ShowNotice(r, action, listener);
        return true;
    }

    /// <summary>FindBlockedAction then FUN_140a30ad0 (the plain box): true when the action is blocked.</summary>
    public bool BlockedBox(int action)
    {
        if (FindBlockedAction(action) is not { } r) return false;
        ShowActionBox(r, action, null);
        return true;
    }

    /// <summary>FUN_140a30ad0 @0x140a30ad0: ShowMessageBox(GetBlockActionMessage, 0, listener, "").</summary>
    public void ShowActionBox(AccountBlock r, int action, IMessageBoxListener listener) =>
        ShowBox(MessageBoxQueue.Create(0, ActionMessage(r, action), listener, ""));

    /// <summary>
    /// ShowBlockNotice @0x140a2ff20 (blockmanager.cpp:175): kinds 2 and 4 a type 0x10 box titled 0x436 / 0x43b whose body
    /// 0x437 / 0x43c takes the start and expiry date parts and the reason; kind 5 in Korea the "externalBlock" box of 0x440
    /// titled 0x43f with the arg "block_transfer" (FUN_140a30b80(box, 1), Name_140217ff0), elsewhere the 0x43d / 0x43e box
    /// as kind 2's; any other kind the plain box of the action's message (FUN_140a30ad0).
    /// </summary>
    public void ShowNotice(AccountBlock r, int action, IMessageBoxListener listener = null)
    {
        switch (r.Kind)
        {
            case 2: DatedBox(r, 0x436, 0x437, listener); break;
            case 4: DatedBox(r, 0x43b, 0x43c, listener); break;
            case 5:
                if (RegionKr())
                {
                    var box = MessageBoxQueue.Create(1, Common(0x440), null, "externalBlock");
                    box.Args.Add("block_transfer");
                    box.Title = Common(0x43f);
                    ShowBox(box);
                }
                else DatedBox(r, 0x43d, 0x43e, listener);
                break;
            default: ShowActionBox(r, action, listener); break;
        }
    }

    void DatedBox(AccountBlock r, int title, int body, IMessageBoxListener listener)
    {
        var args = DateParts(r.Start).Concat(DateParts(r.Expiry)).Append(r.Reason ?? "").ToArray();
        var box = MessageBoxQueue.Create(0x10, Quest.ClientFormat.Format(Common(body), args), listener, "");
        box.Title = Common(title);
        ShowBox(box);
    }
}
