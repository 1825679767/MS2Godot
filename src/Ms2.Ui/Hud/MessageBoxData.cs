namespace Ms2.Ui.Hud;

/// <summary>A message box's answer listener (IMessageListener with UIMsg 0: the button, then the tag). The return is the
/// listener's "handled" flag (UIMessageBox::FUN_1419f9410 closes the box when it is 0).</summary>
public interface IMessageBoxListener
{
    bool OnMessageBox(MessageBoxController sender, int button, string tag);
}

/// <summary>A listener that also takes UIMsg 2002 (0x7d2), which OnPopupTimerComplete (uimessagebox.cpp:521-531) sends
/// to the box's listener with the box's extra text.</summary>
public interface IMessageBoxTimerListener
{
    void OnTimerComplete(MessageBoxController sender, string extra);
}

/// <summary>A listener that also takes UIMsg 2001 (0x7d1), which UIMessageBox::FUN_1419f97a0 (uimessagebox.cpp:872-890)
/// sends to the box's listener once for each of "groupEdit", "groupList" and "groupExit" the tag holds: the group, the
/// button, then the box's movie object.</summary>
public interface IMessageBoxGroupListener
{
    void OnGroupMessage(MessageBoxController sender, string group, int button, object movieBox);
}

/// <summary>The remembered modaless box position (top-left corner) and stage size (Unk_MessageBoxStatic
/// g_messageBoxState @0x143af3df8, uimessageboxdata.h:31-42).</summary>
public readonly record struct ModalessPosition(float PosX, float PosY, float StageWidth, float StageHeight);

/// <summary>
/// CMsgBoxData (client/ms2/uimessageboxdata.h; ctor and setters unit_141a00db0.cpp, FillObj uimessageboxdata.cpp): the
/// record of one message box: its type, texts, buttons, tag, listener or callback, arguments, item uid, first item entry,
/// check boxes, text input, size and timer. The second item, buffs, group lists and terms of the other box types are not
/// ported.
/// </summary>
public sealed class MessageBoxData
{
    static uint lastId;

    /// <summary>g_messageBoxState (@0x143af3df8, uimessagebox.cpp:136): the remembered position of the last closed modaless
    /// message box, null before any modaless box has closed.</summary>
    public static ModalessPosition? SavedModalessPosition { get; private set; }

    /// <summary>CMsgBoxData::SaveModalessPosition (@0x141a04f80, uimessageboxdata.cpp:337-349): remembers the box's
    /// top-left corner and stage size so the next modaless box opens at the same place.</summary>
    public static void SaveModalessPosition(float posX, float posY, float stageWidth, float stageHeight) =>
        SavedModalessPosition = new ModalessPosition(posX, posY, stageWidth, stageHeight);

    /// <summary>Clears the remembered modaless position (for test isolation).</summary>
    public static void ClearModalessPosition() => SavedModalessPosition = null;

    public readonly int Type;
    public readonly uint Id;
    public string Msg = "", Msg2 = "", Title = "", Btn0 = "", Btn1 = "", Btn2 = "", Strike = "", Extra = "", Sound = "";
    /// <summary>m_str218: the tag of the last click (SetClickedTag).</summary>
    public string ClickedTag = "";
    public int Align = 4, Width, Height, Flags;
    public bool Modaless;
    /// <summary>m_20e: Enter answers the box (FUN_141a03090); FUN_141a024a0 clears it.</summary>
    public bool EnterAllowed = true;
    /// <summary>m_20f: set by FUN_141a024c0, Esc then does nothing (FUN_141a03100).</summary>
    public bool NoEscape;
    /// <summary>Ours: yes costs and loses nothing, so the pad begins on it. Every other question begins on its refusal.</summary>
    public bool YesIsFree;

    /// <summary>The button Enter answers in the movie, for this port's key hints: MessageBoxBase.onEnterKey and every override
    /// submit 0. -1 when Enter does not answer (<see cref="EnterAllowed"/> off; an input_textarea box, 0xb, keeps its Enter
    /// for the text; imageYesNo, 0x17, extends MessageBox, whose onEnterKey does nothing) or button 0 has no label
    /// (itemlock_confirm and itemlock_notify, 0x21 and 0x22, draw their buttons' own labels: setButton does nothing).</summary>
    public int EnterButton => EnterAllowed && Type is not (0xb or 0x17) && (Btn0.Length > 0 || Type is 0x21 or 0x22) ? 0 : -1;

    /// <summary>The button Escape answers in the movie, for this port's key hints: MessageBoxBase.onEscapeKey submits 0 with no
    /// button 1, 1 with no button 2, else 2 (a button is made only for a label); imageYesNo (0x17), ugcterms (0x1e) and
    /// itemlock_confirm (0x21) submit 1, itemlock_notify (0x22) submits 0, vertical (0x18) and clubbuff (0x25) submit -1.
    /// -1 when <see cref="NoEscape"/> is set or the button has no label (0x21 and 0x22 draw their own labels).</summary>
    public int EscapeButton
    {
        get
        {
            if (NoEscape) return -1;
            int b = Type switch
            {
                0x17 or 0x1e or 0x21 => 1,
                0x22 => 0,
                0x18 or 0x25 => -1,
                _ => Btn1.Length == 0 ? 0 : Btn2.Length == 0 ? 1 : 2,
            };
            if (Type is 0x21 or 0x22) return b;
            return b switch { 0 => Btn0.Length > 0 ? 0 : -1, 1 => Btn1.Length > 0 ? 1 : -1, 2 => 2, _ => -1 };
        }
    }
    /// <summary>m_20c (false in the ctor): set by FUN_141a02460, read by FUN_141a03050; a box with it does not take the input
    /// block of vfunc_47 (FUN_14151f8b0: every queued box has it). The input block is the movie's modal background here.</summary>
    public bool NoInputBlock;
    public IMessageBoxListener Listener;
    /// <summary>Delegate&lt;bool(int, const CMsgBoxData&amp;)&gt;: answers the box instead of the listener.</summary>
    public Func<int, MessageBoxData, bool> Callback;
    /// <summary>m_movie: the box's movie object of the click (InvokeCallback stores it).</summary>
    public object MovieBox;

    /// <summary>m_strLinkTitle / m_strLinkUrl (+0x1f0 / +0x1f8): the hyper link a box with flag 0x40 shows (FillObj
    /// uimessageboxdata.cpp:219) and opens on onHyperLinkClick (GetLinkUrl). The client sets them with flag 0x40 in
    /// FUN_141a02a70 (@0x141a02a70), called only by the account delete boxes (uicharacterlistdialog.cpp:1846, :1857).
    /// STILL-OPEN: that account delete flow is not ported, so no box sets a link yet (both forms draw one).</summary>
    public string LinkTitle = "", LinkUrl = "";
    // check boxes (flag 8)
    public string Check0 = "", Check1 = "";
    public bool Check0Enabled = true, Check1Enabled = true, Check0Selected = true, Check1Selected = true, MustCheck;
    /// <summary>m_bAgreement (+0x200, false in the ctor): the terms boxes' "already agreed" (SetAgreement @0x141a02730).</summary>
    public bool Agreement;
    /// <summary>m_nRetraction: type 0x1d (market_retract) enables the retraction/refund button when non-zero (SetRetraction @0x141a02750, unit_141a00db0.cpp:369).</summary>
    public int Retraction;
    // Unk_MsgBoxChecks() @0x141a07430: both enabled and both selected.
    // text input (flag 2)
    public int InputType, InputMaxChars = 20, InputMaxLine, InputShowLimit;
    public string InputDefault = "", MaxLineMsg = "", CountMsg = "";
    /// <summary>m_buff (Unk_MsgBoxBuff, +0xf8; SetBuff): the buff a buff box (types 0x20, 0x24, 0x25, 0x26) shows, its
    /// additional effect id, level, name (m_strDesc) and extra text (m_strExtra); FillBuffObj writes them.</summary>
    public int BuffId, BuffLevel;
    public string BuffDesc = "", BuffExtra = "";

    /// <summary>CMsgBoxData::SetBuff (@0x141a02880, unit_141a00db0.cpp:406-412): records buff id, level, tooltip description, and extra text.</summary>
    public void SetBuff(int buffId, int level, string desc, string extra)
    {
        BuffId = buffId;
        BuffLevel = level;
        BuffDesc = desc ?? "";
        BuffExtra = extra ?? "";
    }

    /// <summary>m_strCharName / m_strCharDetail / m_strProfile (+0x1d8 / +0x1e0 / +0x1e8; SetCharacterInfo @0x141a022a0): the
    /// character card of a profile box (type 0x14); FillCharProfileObj writes them as charName, charDetail and profile.</summary>
    public string CharName = "", CharDetail = "", Profile = "";

    /// <summary>CMsgBoxData::SetCharacterInfo (@0x141a022a0, unit_141a00db0.cpp:282-287): the name, the detail text (string 0xaa0 with
    /// the level and the job name) and the profile image path (FUN_141028be0(character id, code, 1), widened by FUN_14016a730);
    /// the caller makes the last two, which need the string tables and the profile image folder.</summary>
    public void SetCharacterInfo(string name, string detail, string profile)
    {
        CharName = name ?? "";
        CharDetail = detail ?? "";
        Profile = profile ?? "";
    }

    /// <summary>m_args (a CAtlArray&lt;CStringW&gt;): the arguments a tag handler reads back, kept as text.</summary>
    public readonly List<string> Args = new();
    /// <summary>m_30 (SetItemUid @0x141a01600): the item a tag handler finds again (FindItemByUid).</summary>
    public long ItemUid;
    /// <summary>m_inventorySlot (SetInventorySlot, invenslot.cpp:388): the bag slot a store count box was opened for.</summary>
    public int InventorySlot;
    /// <summary>m_values: the extra members FillObj sets last (std::map&lt;CString, GFx::Value&gt;, ordinal key order);
    /// FUN_140613810(name, text) adds a string (unit_1406125d0_itemlockmanager.cpp:311).</summary>
    public readonly SortedDictionary<string, object> Values = new(StringComparer.Ordinal);
    /// <summary>m_choices' m_strDefault (SetChoices / GetDefaultChoice @0x141a02d00): the text a "groupList" box carries.</summary>
    public string DefaultChoice = "";
    /// <summary>m_choices' m_list (SetChoices): the rows FillGroupListObj gives a "groupList" box's dropdown.</summary>
    public readonly List<string> Choices = new();
    /// <summary>The names behind <see cref="Choices"/>, row by row, when streamer mode draws labels for them (null: the row is its own
    /// text). They stay with the box, so its answer means the row that was drawn whatever the mode is by then.</summary>
    public readonly List<string> ChoiceNames = new();

    /// <summary>The name behind the drawn row <paramref name="label"/>.</summary>
    public string ChoiceName(string label)
    {
        int at = Choices.IndexOf(label);
        return (uint)at < (uint)ChoiceNames.Count ? ChoiceNames[at] ?? label : label;
    }
    /// <summary>m_spItem (SetItemEntry @0x141a01ee0, flag 1): the item FillObj binds as "MsgBoxData_&lt;id&gt;".</summary>
    public MessageBoxItem ItemEntry;
    /// <summary>m_spItem2 (SetSecondItem @0x141a02220, flag 0x20): the second item FillObj binds as "MsgBoxData2_&lt;id&gt;".</summary>
    public MessageBoxItem SecondItem;

    static readonly string[] AlignNames = { "left", "center", "right", "justify" };

    /// <summary>GetStringCommon by id for the ids the record uses itself (commonstringtable.cpp): the button presets and
    /// the input messages.</summary>
    public static readonly Dictionary<int, string> CommonKeys = new()
    {
        [0x475] = "s_word_ok", [0x476] = "s_word_cancel", [0x477] = "s_word_yes", [0x478] = "s_word_no",
        [0x2b8] = "s_msg_popup_time",           // the countdown line (PartyVoteReadyCli::vfunc_2)
        [0x5a0] = "s_word_exit_yes", [0x5a1] = "s_word_exit_no", [0x982] = "s_common_max_size", [0x984] = "s_common_text_count",
        // the UGC upload dialog's and the terms box's (UIUGCImageUploadDialog, CUgcManager, ShowTermsMessageBox)
        [0x34] = "s_err_lack_meso", [0x2de] = "s_msg_ugc_cannot_edit", [0x2e0] = "s_msg_ugc_not_select",
        [0x2e1] = "s_msg_ugc_not_file_preview", [0x2e2] = "s_msg_ugc_not_file_noexist", [0x2e3] = "s_msg_ugc_too_many_files",
        [0x2e7] = "s_msg_ugc_shutdown", [0x2e9] = "s_msg_ugc_fail_file_exist", [0x2ea] = "s_msg_ugc_fail_file_size",
        [0x2ec] = "s_msg_ugc_item_edit_thumbnail_tooltip", [0x461] = "s_ugc_err_code", [0x467] = "s_ugc_upload_ok_profile",
        [0x469] = "s_ugc_upload_ok_banner", [0x9cf] = "s_ugc_edit_terms_text_content", [0x9d0] = "s_ugc_edit_terms_agree",
        [0x9d5] = "s_ugc_profile_terms", [0x9d6] = "s_ugc_guildmark_terms", [0x9d7] = "s_ugc_guildposter_terms",
        // the character ability dialog's reset box (UICharacterAbilityDialog::vfunc_28)
        [0xc5c] = "s_character_ability_meso_reset_button",
        // the portal boxes (PortalAction FUN_140956370 / vfunc_2, MyPC FUN_141529ae0, CSceneStateGame::OnEnterUgcMap)
        [0x656] = "s_action_privilege_portal", [0x971] = "s_shadowworld_pkzone_allert", [0x99d] = "s_field_limit_admin",
        [0xb07] = "s_home_password_input", [0xb0b] = "s_home_password_mismatch", [0xb0c] = "s_home_password_block_time",
        [0x9cb] = "s_enter_ugcmap_result_no_room", [0x9cd] = "s_enter_ugcmap_result_expired",
        [0x9ce] = "s_enter_ugcmap_result_not_exist_building", [0x87a] = "s_home_visit_failed_dead",
        [0x87b] = "s_home_visit_failed_common", [0x87c] = "s_home_visit_failed_homeless",
        [0x87d] = "s_home_visit_failed_disablemap", [0x87e] = "s_home_visit_failed_myhome",
    };

    /// <summary>The common string table by key (set by the host; empty text until it is).</summary>
    public static Func<string, string> CommonByKey = _ => "";

    public static string Common(int id) =>
        CommonKeys.TryGetValue(id, out var k) || (k = Ms2.Formats.Text.CommonStringIds.Key(id)) != null ? CommonByKey(k) ?? "" : "";

    /// <summary>CMsgBoxData(type) @0x141a00db0: a new id, then the type's buttons and sound.</summary>
    public MessageBoxData(int type)
    {
        Type = type;
        Id = Interlocked.Increment(ref lastId);
        SetLayoutAndSound();
    }

    /// <summary>SetLayoutAndSound @0x141a050b0.</summary>
    void SetLayoutAndSound()
    {
        int sound = 3;
        switch (Type)
        {
            case 1: case 0x14: case 0x18: SetButtonPreset(1); break;
            case 0: sound = 2; SetButtonPreset(3); break;
            case 5: case 6: case 7: case 8: case 9: case 10: case 0xb: case 0xc: case 0xd: case 0xf: case 0x12: case 0x15:
            case 0x16: case 0x19: case 0x1a:
                SetButtonPreset(2); break;
            case 0x17: SetButtonPreset(5); break;
            default: SetButtonPreset(3); break;
        }
        Sound = SoundName(sound);
    }

    /// <summary>GetSoundName @0x141a06ff0.</summary>
    public static string SoundName(int n) => n switch
    {
        1 => "dialog_open", 2 => "system_notice_error", 3 => "system_notice_confirm", _ => "",
    };

    /// <summary>SetButtonPreset @0x141a01800: 1 yes/no, 2 ok/cancel, 3 ok, 4 cancel, 5 exit yes/no.</summary>
    public void SetButtonPreset(int n)
    {
        switch (n)
        {
            case 1: (Btn0, Btn1, Btn2) = (Common(0x477), Common(0x478), ""); break;
            case 2: (Btn0, Btn1, Btn2) = (Common(0x475), Common(0x476), ""); break;
            case 3: (Btn0, Btn1, Btn2) = (Common(0x475), "", ""); break;
            case 4: (Btn0, Btn1, Btn2) = (Common(0x476), "", ""); break;
            case 5: (Btn0, Btn1, Btn2) = (Common(0x5a0), Common(0x5a1), ""); break;
        }
    }

    /// <summary>SetButtonLabels @0x141a01690.</summary>
    public void SetButtonLabels(string b0, string b1, string b2) => (Btn0, Btn1, Btn2) = (b0 ?? "", b1 ?? "", b2 ?? "");

    /// <summary>SetButtonLabelIds @0x141a01700: GetStringCommon of each id.</summary>
    public void SetButtonLabelIds(int a, int b, int c) => (Btn0, Btn1, Btn2) = (Common(a), Common(b), Common(c));

    /// <summary>Append&lt;unsigned&gt; (0x140534050, uimessageboxdata.h:216): an argument, as its decimal text.</summary>
    public void Append(uint n) => Args.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Append&lt;int&gt; (0x140533ff0, uimessageboxdata.h:214): an argument, as its signed decimal text.</summary>
    public void Append(int n) => Args.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>FUN_141a02e50 (unit_141a00db0.cpp:557): GetArg&lt;int&gt; (uiclosetdialog.cpp:235), FUN_1407181a0 (_wtoi) of the
    /// argument's text; <paramref name="def"/> past the last argument.</summary>
    public int ArgInt(int index, int def) => (uint)index < (uint)Args.Count ? WToI(Args[index]) : def;

    /// <summary>FUN_141a02e90 (unit_141a00db0.cpp:565): GetIntArg (actionkeyobject.cpp:3363) of the argument, _wtoi of its
    /// text; <paramref name="def"/> past the last argument.</summary>
    public uint ArgUInt(int index, uint def) => (uint)index < (uint)Args.Count ? (uint)WToI(Args[index]) : def;

    /// <summary>Append&lt;__int64&gt; (0x1405340b0, uimessageboxdata.h:214): an argument, as its decimal text.</summary>
    public void Append(long n) => Args.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>AddStringArg (uimessageboxdata.h:226): a text argument.</summary>
    public void AddStringArg(string s) => Args.Add(s ?? "");

    /// <summary>FUN_141a02fd0 (unit_141a00db0.cpp:597): the argument's text; <paramref name="def"/> past the last argument.</summary>
    public string ArgString(int index, string def) => (uint)index < (uint)Args.Count ? Args[index] : def;

    /// <summary>FUN_141a02f10 (unit_141a00db0.cpp:581): FUN_140b19130 (clubcli.cpp:1533), ParseUInt64W of the argument's
    /// text; <paramref name="def"/> past the last argument.</summary>
    public long ArgLong(int index, long def)
    {
        if ((uint)index >= (uint)Args.Count) return def;
        string s = Args[index];
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        ulong v = 0;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) v = unchecked(v * 10 + (ulong)(s[i] - '0'));
        return unchecked((long)v);
    }

    /// <summary>_wtoi: leading blanks, a sign, then the digits up to the first other character; 0 without digits.</summary>
    public static int WToI(string s)
    {
        int i = 0, sign = 1;
        long v = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) sign = s[i++] == '-' ? -1 : 1;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) v = Math.Min(v * 10 + (s[i] - '0'), 1L << 32);
        v *= sign;
        return v > int.MaxValue ? int.MaxValue : v < int.MinValue ? int.MinValue : (int)v;
    }

    /// <summary>SetItemEntry @0x141a01ee0: with an item, a new CMsgBoxDataItem (flag 1), its name through SetName (coloured
    /// when <paramref name="colorMode"/> is 1, by the item's rarity), the item, count, max, price and unit count.
    /// <paramref name="textColor"/> is CItemDataTable::GetTextColor.</summary>
    public void SetItemEntry(Items.Item item, string name, int colorMode, int count, int max, long price, int unitCount,
        Func<int, uint> textColor)
    {
        if (item == null) return;
        var e = new MessageBoxItem();
        Flags |= 1;
        e.SetName(name, colorMode == 1, item.Rarity, textColor);
        e.Item = item;
        e.Count = count;
        e.Max = max;
        e.Price = price;
        e.UnitCount = unitCount;
        ItemEntry = e;
    }

    /// <summary>SetItem @0x141a01e60: with an item, flag 1 and the item.</summary>
    public void SetItem(MessageBoxItem e)
    {
        if (e == null) return;
        Flags |= 1;
        ItemEntry = e;
    }

    /// <summary>SetSecondItem @0x141a02220: with an item, flag 0x20 and the second item.</summary>
    public void SetSecondItem(MessageBoxItem e)
    {
        if (e == null) return;
        Flags |= 0x20;
        SecondItem = e;
    }

    /// <summary>m_reqItems: the items type 0x23 lists (SetRequiredItems, uimessageboxdata.h:273): item id, rarity, count.</summary>
    public readonly List<(int ItemId, int Rarity, int Count)> RequiredItems = new();

    /// <summary>SetRequiredItems: the items the box lists as required.</summary>
    public void SetRequiredItems(IEnumerable<(int ItemId, int Rarity, int Count)> items)
    {
        RequiredItems.Clear();
        RequiredItems.AddRange(items);
    }

    /// <summary>SetCheckbox0 @0x141a024e0.</summary>
    public void SetCheckbox0(string label, bool selected) { Flags |= 8; Check0 = label ?? ""; Check0Selected = selected; }

    /// <summary>SetCheckbox1 @0x141a02560.</summary>
    public void SetCheckbox1(string label, bool selected) { Flags |= 8; Check1 = label ?? ""; Check1Selected = selected; }

    /// <summary>The answer is refused with anything but digits, though the input takes all: <see cref="Avm2.Flash.AsTextField.KeyboardDigits"/>.</summary>
    public bool InputDigits;

    /// <summary>SetInput @0x141a01d30.</summary>
    public void SetInput(int mode, string def, int max, int showLimit, int maxLine)
    {
        Flags |= 2;
        InputType = mode; InputDefault = def ?? ""; InputMaxChars = max; InputShowLimit = showLimit; InputMaxLine = maxLine;
        MaxLineMsg = Common(0x982);
        CountMsg = Common(0x984);
    }

    /// <summary>SetChoices @0x141a02b00 (unit_141a00db0.cpp:442): the default text, the list's rows added after the ones held.</summary>
    public void SetChoices(string def, IEnumerable<string> list)
    {
        DefaultChoice = def ?? "";
        Choices.AddRange(list);
    }

    /// <summary>SetAgreement @0x141a02730.</summary>
    public void SetAgreement(bool agreed) => Agreement = agreed;

    /// <summary>SetRetraction @0x141a02750 (unit_141a00db0.cpp:369).</summary>
    public void SetRetraction(int value) => Retraction = value;

    /// <summary>SetSize @0x141a02770.</summary>
    public void SetSize(int w, int h) { Flags |= 0x10; Width = w; Height = h; }

    public bool HasCallback => Callback != null;

    /// <summary>HasTimer @0x141a049a0.</summary>
    public bool HasTimer => (Flags & 4) != 0;

    /// <summary>FUN_141a04900 (uimessageboxdata.cpp:236): a timed box re-armed by a close is live while its countdown runs;
    /// one never shown (no seconds left, <see cref="MessageBoxTimer.Sec"/> below 0) is not; any other box is.</summary>
    public bool IsLive
    {
        get
        {
            if (!HasTimer) return true;
            if (Timer.Armed > 0) return Timer.Countdown.Remaining / 1000 > 0 && !Timer.Countdown.IsExpired;
            return Timer.Sec >= 0;
        }
    }

    /// <summary>m_timer (Unk_MsgBoxTimer): the box's countdown (flag 4).</summary>
    public readonly MessageBoxTimer Timer = new();

    /// <summary>SetTimer @0x141a01ca0: flag 4, the seconds, the start tick and the countdown line's format (shown under the
    /// message when <paramref name="showFormat"/> is set).</summary>
    public void SetTimer(int sec, int showFormat, string format)
    {
        Flags |= 4;
        Timer.Sec = sec;
        Timer.StartMs = MessageBoxTimer.Clock();
        Timer.ShowFormat = showFormat;
        Timer.Format = format ?? "";
    }

    /// <summary>IsTimerExpired @0x141a049d0: flag 4 and the seconds since the start have passed.</summary>
    public bool IsTimerExpired => HasTimer && (long)Timer.Sec * 1000 + Timer.StartMs <= MessageBoxTimer.Clock();

    /// <summary>OnChangeTime @0x141a03130 (unit_141a00db0.cpp:651): the movie's countdown tick; on a shown timed box with the
    /// format, the seconds left are kept (m_nArmed) and the movie's message gets the countdown line
    /// (onProcessFunction("updateMsg", text)) through <paramref name="updateMsg"/>.</summary>
    public void OnChangeTime(bool shown, int sec, Action<string> updateMsg)
    {
        if (!shown || !HasTimer || Timer.ShowFormat == 0) return;
        Timer.Armed = sec;
        updateMsg?.Invoke(Msg + "\n" + MessageBoxTimer.FormatSeconds(Timer.Format, sec));
    }

    /// <summary>OnPopupTimerComplete @0x141a03390: the countdown pressed the button (m_nButton = 1) of a shown timed box.</summary>
    public void OnPopupTimerComplete(bool shown)
    {
        if (shown && HasTimer) Timer.Button = 1;
    }

    /// <summary>What the player did in this box before another one took its place, while it waits in the queue.</summary>
    internal BoxState? Left;
    /// <summary>A button of the box was pressed.</summary>
    internal bool Answered;
    /// <summary>A password the player gave as an answer does not come back with its box (an error box took its place): it is typed anew.</summary>
    internal bool KeepsTyped => !Answered || !InputDigits && InputType != 5;

    /// <summary>FUN_141a03470 (unit_141a00db0.cpp:674): a box closed mid-countdown keeps its seconds left running
    /// (Start(m_nArmed * 1000)), for its return from the queue.</summary>
    public void ReArm()
    {
        if (HasTimer && Timer.Armed > 0) Timer.Countdown.Start(Timer.Armed * 1000L);
    }

    /// <summary>InvokeCallback @0x141a014d0.</summary>
    public bool InvokeCallback(int n, object movieBox)
    {
        if (Callback == null) return false;
        MovieBox = movieBox;
        return Callback(n, this);
    }

    /// <summary>HasDefaultButton @0x141a030b0: the input boxes take Enter themselves.</summary>
    public bool HasDefaultButton => Type is not (5 or 6 or 10 or 11 or 15);

    /// <summary>GetBoxTypeName @0x141a066e0.</summary>
    public static string BoxTypeName(int t) => t switch
    {
        0 or 1 => "ok", 2 => "ok_title", 3 => "three_button", 4 => "three_button_title", 5 => "input", 6 => "input_reset",
        7 => "input_meso", 8 => "input_meso_merat", 9 => "input_meso", 10 => "input_showerror", 0xb => "input_textarea",
        0xc => "input_apartment", 0xd => "input_item", 0xe => "input_checkbox", 0xf => "input_multi", 0x10 => "scrollText",
        0x11 => "itemNotify", 0x12 => "shopTrade", 0x13 => "maintenance", 0x14 => "profile_ok", 0x15 => "groupEdit",
        0x16 => "groupList", 0x17 => "imageYesNo", 0x18 => "vertical", 0x19 => "checkBox", 0x1a => "checkbox_slot",
        0x1b => "terms", 0x1c => "terms_coupon", 0x1d => "market_retract", 0x1e => "ugcterms", 0x1f => "simple_terms",
        0x20 => "buffNotify", 0x21 => "itemlock_confirm", 0x22 => "itemlock_notify", 0x23 => "itemCrafting",
        0x24 => "buffNotify_autoAction", 0x25 => "clubbuff", 0x26 => "buffNotify_inputBox", 0x27 => "ugcevent",
        0x28 => "monologue", 0x29 => "multiOpenBox", 0x2a => "two_slot", _ => "ok",
    };

    /// <summary>GetTextTypeName @0x141a06e80.</summary>
    public static string TextTypeName(int t) => t switch
    {
        1 => "number", 2 => "charname", 3 => "housename", 4 => "maidname", 5 => "numberText", _ => "text",
    };

    /// <summary>FillObj @0x141a034d0, for the members this port keeps: the common members, the timer (4), the input (2), the first item
    /// (1), the check boxes (8), the size (0x10) and the terms boxes' agreement (WriteAgreement @0x141a056f0, types 0x1b,
    /// 0x1c and 0x1f), the UGC terms flags (FillUgcNoticeObj, 0x1e), the hyper link (0x40) and the per-type members of
    /// FillObjByType (@0x141a051e0, uimessageboxdata.cpp:401-447) but FillTwoLabelObj (0xf).
    /// <paramref name="showModaless"/> is FUN_14151f9c0, <paramref name="rbMerat"/> is feature 0x61. <paramref name="model"/>
    /// holds the item slot bindings (CreateItemInfoSlot) and the features; without it the item block is left out and every
    /// feature is off. <paramref name="localize"/> is GFxManager::Localize ("$key" to its text; null leaves the key),
    /// <paramref name="padKind"/> is MS2InputService::GetPadKind (0 none, 1 XInput, 2 DualShock, 3 Steam).</summary>
    public Dictionary<string, object> FillObj(bool showModaless, bool rbMerat = false, UiModel model = null,
        Func<string, string> localize = null, int padKind = 0)
    {
        var o = new Dictionary<string, object>
        {
            ["boxType"] = BoxTypeName(Type), ["sID"] = Id, ["msg"] = Msg, ["msg2"] = Msg2, ["btnLabel0"] = Btn0,
            ["btnLabel1"] = Btn1, ["btnLabel2"] = Btn2, ["title"] = Title, ["modaless"] = Modaless,
            ["showModaless"] = showModaless && Modaless ? 1 : 0, ["strikeStr"] = Strike,
        };
        if (Align != 4) o["textAlign"] = AlignNames[Align];
        if (Modaless && SavedModalessPosition is { } pos)          // uimessageboxdata.cpp:120-128
            o["modalessPosData"] = new Dictionary<string, object>
            {
                ["posX"] = pos.PosX,
                ["posY"] = pos.PosY,
                ["stageWidth"] = pos.StageWidth,
                ["stageHeight"] = pos.StageHeight,
            };
        if (Extra.Length > 0) o["extra"] = Extra;
        if (HasTimer)                                   // :131: a re-armed box shows its seconds left
        {
            if (Timer.Armed != -1)
            {
                Timer.Sec = (int)(Timer.Countdown.Remaining / 1000);
                Timer.Armed = -1;
                Timer.Countdown.SetExpired();
            }
            o["time"] = Timer.Sec;
            if (Timer.ShowFormat != 0) o["msg"] = Msg + "\n" + MessageBoxTimer.FormatSeconds(Timer.Format, Timer.Sec);
        }
        if ((Flags & 2) != 0)
        {
            o["textType"] = TextTypeName(InputType);
            o["inputDefault"] = InputDefault;
            o["inputMaxChars"] = InputMaxChars;
            o["inputTextShowLimit"] = InputShowLimit;
            o["inputMaxLine"] = InputMaxLine;
            o["maxLineMsg"] = MaxLineMsg;
            o["textCountMsg"] = CountMsg;
        }
        if ((Flags & 1) != 0 && ItemEntry != null && model != null)
        {
            // uimessageboxdata.cpp:156-176: the bag "MsgBoxData_<id>" is bound again (DestroyItemInfoSlot, then
            // CreateItemInfoSlot(bag, item, 0, m_48, 0)) and is the entry's bind id.
            var e = ItemEntry;
            string bag = "MsgBoxData_" + Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            model.UnregisterItemSlot(bag);
            model.ItemSlots[bag] = new Items.ItemInfoSlot(bag, e.Item, 0, e.IconType, 0);
            e.BindId = bag;
            o["bagId"] = e.BindId;
            o["itemName"] = e.Name;
            if (e.Count != -1)
            {
                o["itemCount"] = e.Count;
                o["itemMax"] = e.Max;
                o["itemUnitCount"] = e.UnitCount;
                if (e.Price != -1)
                {
                    o["itemTotalPrice"] = e.Price * e.Count;
                    o["itemPrice"] = e.Price;
                }
            }
        }
        if ((Flags & 0x20) != 0 && SecondItem != null && model != null)
        {
            // uimessageboxdata.cpp:178-196: the same for the second item, bag "MsgBoxData2_<id>" and the keys with a 2
            var e = SecondItem;
            string bag = "MsgBoxData2_" + Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            model.UnregisterItemSlot(bag);
            model.ItemSlots[bag] = new Items.ItemInfoSlot(bag, e.Item, 0, e.IconType, 0);
            e.BindId = bag;
            o["bagId2"] = e.BindId;
            o["itemName2"] = e.Name;
            if (e.Count != -1)
            {
                o["itemCount2"] = e.Count;
                o["itemMax2"] = e.Max;
                o["itemUnitCount2"] = e.UnitCount;
                if (e.Price != -1)
                {
                    o["itemTotalPrice2"] = e.Price * e.Count;
                    o["itemPrice2"] = e.Price;
                }
            }
        }
        if (Type == 0x14)                               // FillCharProfileObj (@0x141a05380, uimessageboxdata.cpp:451-456)
        {
            o["charName"] = CharName;
            o["charDetail"] = CharDetail;
            o["profile"] = Profile;
        }
        if (Type == 0x15)                               // FillGroupObj (@0x141a05470, uimessageboxdata.cpp:459-465)
        {
            o["alpha"] = ArgInt(1, 0);
            o["groupName"] = ArgString(0, "");
        }
        if (Type == 0x16 && Choices.Count > 0)          // FillGroupListObj (@0x141a05540, uimessageboxdata.cpp:468)
            o["dropdownList"] = Choices.Select(c => (object)new Dictionary<string, object> { ["label"] = c }).ToList();
        if (Type == 0x23 && model != null) o["requireItems"] = FillRequireItems(model);
        if (Type == 0x25 && model != null) o["dropdownList"] = FillClubBuffList(model);   // FUN_141a05f30, then FillBuffObj
        if (Type is 0x20 or 0x24 or 0x25 or 0x26 && model != null) FillBuffObj(o, model);
        if (Type == 0x21) o["itemLockConfirmDesc"] = ItemLockConfirmDesc(model, localize);
        if (Type == 6) FillInputSelectList(o, model, padKind);
        if ((Flags & 8) != 0)
        {
            if (Check0.Length > 0) o["checkbox0"] = Check0;
            if (Check1.Length > 0) o["checkbox1"] = Check1;
            if (!Check0Enabled) o["check0Enabled"] = false;
            if (!Check1Enabled) o["check1Enabled"] = false;
            o["check0Selected"] = Check0Selected;
            o["check1Selected"] = Check1Selected;
            o["mustCheck"] = MustCheck;
        }
        if ((Flags & 0x10) != 0)
        {
            o["width"] = Width;
            o["height"] = Height;
        }
        if (Type is 0x1b or 0x1c or 0x1f) o["agreement"] = Agreement;
        if (Type == 0x1d) o["retraction"] = Retraction; // WriteRetraction (@0x141a05730, uimessageboxdata.cpp:420-422, 490-493)
        if (Type == 0x1e)                               // FillUgcNoticeObj (@0x141a058c0, uimessageboxdata.cpp:428-430, 508-512)
        {
            var t = model?.Tables ?? GameTables.Empty;
            o["ugcAttention"] = t.UgcAttention;
            o["ugcInfringementCenter"] = t.UgcInfringementCenter;
        }
        if ((Flags & 0x40) != 0 && LinkTitle.Length > 0)    // uimessageboxdata.cpp:219-223
        {
            o["hyperLinkTitle"] = LinkTitle;
            o["hyperLinkUrl"] = LinkUrl;
        }
        if (rbMerat) o["rbmerat"] = true;
        // uimessageboxdata.cpp:226-230: each extra value is set on the object (FUN_1409adbe0), in the map's key order
        foreach (var kv in Values) o[kv.Key] = kv.Value;
        return o;
    }

    /// <summary>FillItemLockConfirmObj @0x141a05930 (uimessageboxdata.cpp:515-528): the lock's "enable" text (with feature 0x38
    /// its repacking line), a blank line, then the "disable" text (with feature 0x2e its socket line) and its remake-option line.</summary>
    static string ItemLockConfirmDesc(UiModel model, Func<string, string> localize)
    {
        string L(string key) => localize?.Invoke(key) ?? key;
        bool On(int id) => model?.IsFeatureEnabled(id) == true;
        string enable = L("$s_itemlock_msgbox_lock_desc_enable");
        if (On(0x38)) enable += L("$s_itemlock_msgbox_lock_desc_enable_repacking");
        string disable = L("$s_itemlock_msgbox_lock_desc_disable");
        if (On(0x2e)) disable += L("$s_itemlock_msgbox_lock_desc_disable_socket");
        disable += L("$s_itemlock_msgbox_lock_desc_disable_remakeoption");
        return enable + "\n\n" + disable;
    }

    /// <summary>FillInputSelectList @0x141a06250 (uimessageboxdata.cpp:582-600): "index" is the first argument (when there is
    /// one); "inputList" is the keyboard entry, then with feature 0xb5 the pad's entry by GetPadKind (1 Xbox, 2 PS, 3 Steam).
    /// The entries stay "$" keys; the movie localizes them.</summary>
    void FillInputSelectList(Dictionary<string, object> o, UiModel model, int padKind)
    {
        if (Args.Count > 0) o["index"] = Args[0];
        var list = new List<object> { "$s_gameoption_input_select_keyboard" };
        if (model?.IsFeatureEnabled(Feature.GamePad) == true)
        {
            string pad = padKind switch
            {
                1 => "$s_gameoption_input_select_xbox", 2 => "$s_gameoption_input_select_ps", 3 => "$s_gameoption_input_select_steam", _ => null,
            };
            if (pad != null) list.Add(pad);
        }
        o["inputList"] = list;
    }

    /// <summary>FillRequireItemsObj @0x141a05bd0: per required item the bag "MsgBoxRequieData_&lt;id&gt;_&lt;i&gt;" (the item
    /// with its count clamped to the stack, the count as the slot text) and the entry {binding, itemCount}; an item the
    /// table lacks is left out.</summary>
    List<object> FillRequireItems(UiModel model)
    {
        var list = new List<object>();
        for (int i = 0; i < RequiredItems.Count; i++)
        {
            var (itemId, rarity, count) = RequiredItems[i];
            var item = Items.Item.CreatePlain(model.Tables.Items, itemId, rarity);
            if (item == null) continue;
            item.SetCountClamped(count);
            string bind = "MsgBoxRequieData_" + Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" +
                i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            model.UnregisterItemSlot(bind);
            model.ItemSlots[bind] = new Items.ItemInfoSlot(bind, item, 0, 0, 0)
            { CountText = count.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            list.Add(new Dictionary<string, object> { ["binding"] = bind, ["itemCount"] = (uint)count });
        }
        return list;
    }

    /// <summary>FillBuffObj @0x141a05770 (uimessageboxdata.cpp:496): with the buff's level data (SkillDataTableCli
    /// FUN_140aafef0), its name, the level's icon and the extra text; nothing without it.</summary>
    void FillBuffObj(Dictionary<string, object> o, UiModel model)
    {
        if (model.Tables.Additional.GetLevel((uint)BuffId, (ushort)BuffLevel) is not { } level) return;
        o["buffDesc"] = BuffDesc;
        o["buffIcon"] = level.Icon ?? "";
        o["extraBuffDesc"] = BuffExtra;
    }

    /// <summary>FUN_141a05f30 (uimessageboxdata.cpp:557): the club buff table's rows (GetAllBuffs, id order) that have level
    /// data, each {effectID, level, buffIcon, label: the effect level's name (CStringTable::FUN_141812290 "name")}.</summary>
    static List<object> FillClubBuffList(UiModel model)
    {
        var t = model.Tables;
        var list = new List<object>();
        foreach (var b in t.ClubBuffs.Rows)
        {
            uint id = (uint)b.EffectId;
            ushort lv = (ushort)b.EffectLevel;
            if (t.Additional.GetLevel(id, lv) is not { } level) continue;
            list.Add(new Dictionary<string, object>
            {
                ["effectID"] = id, ["level"] = (int)lv, ["buffIcon"] = level.Icon ?? "", ["label"] = t.AdditionalDescription(id, lv, "name"),
            });
        }
        return list;
    }

    /// <summary>The record's item bindings go (CMsgBoxDataItem's destructor @0x141a06590: DestroyItemInfoSlot of its bind
    /// id). The layer calls it when the box is let go.</summary>
    public void ReleaseItems(UiModel model)
    {
        if (ItemEntry is { BindId.Length: > 0 } e) model?.UnregisterItemSlot(e.BindId);
        if (SecondItem is { BindId.Length: > 0 } e2) model?.UnregisterItemSlot(e2.BindId);
    }
}

/// <summary>CMsgBoxDataItem (uimessageboxdata.h:50, 0x50): one item of a box: its shown name, the item, the counts and price,
/// the slot's icon type (m_48) and the bind id FillObj gives it. The constructor @0x141a064e0 sets count, max and price -1,
/// the unit count 1 and m_48 0.</summary>
public sealed class MessageBoxItem
{
    public string Name = "", BindId = "";
    public Items.Item Item;
    public int Count = -1, Max = -1, UnitCount = 1;
    public long Price = -1;     // the client keeps an int, which one piece of a black market listing can go over
    /// <summary>m_48: CreateItemInfoSlot's icon type (0: the slot's own 0x415).</summary>
    public int IconType;

    /// <summary>SetName @0x141a06630: the name; with colour, FUN_14183e930(name, GetTextColor(rarity)), the
    /// &lt;FONT color='#%x'&gt;%s&lt;/FONT&gt; wrap.</summary>
    public void SetName(string name, bool color, int rarity, Func<int, uint> textColor)
    {
        Name = name ?? "";
        if (color && textColor != null) Name = $"<FONT color='#{textColor(rarity):x}'>{name}</FONT>";
    }
}

/// <summary>Unk_MsgBoxTimer (uimessageboxdata.h): a box's countdown: the seconds (-1 none), the start tick, the countdown
/// line's format, the button the countdown pressed (0 none), the seconds left at a close (-1 none) and its timer.</summary>
public sealed class MessageBoxTimer
{
    /// <summary>GetTickCount: the client tick in milliseconds (tests set it).</summary>
    public static Func<long> Clock = () => Environment.TickCount64;

    public int Sec = -1;
    public long StartMs;
    public int ShowFormat;
    public string Format = "";
    public int Button;
    public int Armed = -1;
    public readonly Countdown Countdown = new();

    /// <summary>StringFormat&lt;int&gt;: "{0}" replaced by the seconds.</summary>
    public static string FormatSeconds(string format, int sec) =>
        (format ?? "").Replace("{0}", sec.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>The countdown timer of <see cref="MessageBoxTimer"/>: a period from a start tick.</summary>
public sealed class Countdown
{
    long period, start, end;

    /// <summary>Start(ms): the period from now.</summary>
    public void Start(long ms) { period = ms; start = MessageBoxTimer.Clock(); end = start + ms; }
    /// <summary>SetExpired: the start moved a period back.</summary>
    public void SetExpired() => start = MessageBoxTimer.Clock() - period;
    /// <summary>GetRemaining: 0 without a period, else the end less now.</summary>
    public long Remaining => period == 0 ? 0 : end - MessageBoxTimer.Clock();
    /// <summary>IsExpired: false without a period, else a period has passed since the start.</summary>
    public bool IsExpired => period != 0 && MessageBoxTimer.Clock() - start >= period;
}
