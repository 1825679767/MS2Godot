using System.Collections;
using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// One open message box as a form of the engine's own draws it: its texts, what is checked and chosen in it, its seconds, and the
/// answer each of its parts gives. It knows no layout; the PC window and the phone's draw the same content. The answers are those the
/// original box was seen to give (OnClick with the button, the box's number and its tag with what was typed or checked).
/// </summary>
public sealed partial class MessageBoxContent
{
    public MessageBoxData Data { get; }
    readonly Dictionary<string, object> fields;
    readonly Func<string, string> localize;
    readonly bool keyHints;

    /// <summary>What the box says to its controller.</summary>
    public Action<string, object[]> Report;
    /// <summary>A text, a check or the chosen row changed.</summary>
    public Action Changed;

    public int Type => Data.Type;
    public uint Id => Data.Id;

    public MessageBoxContent(MessageBoxData data, Dictionary<string, object> fields, bool keyHints = false, Func<string, string> localize = null, Func<AsObject> newField = null)
    {
        (Data, this.fields, this.keyHints, this.localize) = (data, fields, keyHints, localize);
        Message = Field("msg");
        for (int i = 0; i < Labels.Length; i++) Labels[i] = Type is ItemLockConfirm or ItemLockNotify or UgcTerms ? FixedLabel(i) : Field("btnLabel" + i);
        for (int i = 0; i < Checks.Length; i++) Checks[i] = CheckAt(i);
        if (fields.TryGetValue("dropdownList", out var list) && list is IEnumerable rows)
            foreach (var row in rows) if (row is IDictionary<string, object> r) Rows.Add(new(L(r.TryGetValue("label", out var label) ? label as string : ""), r));
        if (Type == Packages) for (int i = 0; i < (int)Number("packageCount"); i++) Rows.Add(new(PackageText("$s_autoaction_package", i), NoValues));
        if (Type == InputReset && fields.TryGetValue("inputList", out var kinds) && kinds is System.Collections.IEnumerable names)
            foreach (var n in names) Rows.Add(new(L(n as string), NoValues));
        // the club's box opens on the buff the club has (the original's on the first, so that OK alone changed it), other lists on their first row
        Chosen = Type == ClubBuff && Rows.FindIndex(IsOwnBuff) is >= 0 and var own ? own : Type == Packages ? Rows.Count - 1 : Rows.Count == 0 ? -1 : Type == InputReset ? Math.Clamp((int)Number("index"), 0, Rows.Count - 1) : 0;
        if (fields.TryGetValue("requireItems", out var need) && need is IEnumerable items)
            foreach (var item in items) if (item is IDictionary<string, object> r && r.TryGetValue("binding", out var bind) && bind is string slot) Required.Add(slot);
        if (Counts)
        {
            Most = Math.Max(1, (int)Number("itemMax"));
            priceField = newField?.Invoke();
            SetAmount((int)Number("itemCount"));
        }
        OpenEntries();
        Seconds = fields.TryGetValue("time", out var time) ? Convert.ToInt32(time, CultureInfo.InvariantCulture) : -1;
    }

    public const int ExitPicture = 0x17, Vertical = 0x18, CheckBoxes = 0x19, CheckedSlot = 0x1a, Terms = 0x1b, CouponTerms = 0x1c, MarketRetract = 0x1d, UgcTerms = 0x1e, SimpleTerms = 0x1f,
        ItemLockConfirm = 0x21, ItemLockNotify = 0x22, ClubBuff = 0x25, GroupList = 0x16, TwoSlots = 0x2a, ShopTrade = 0x12, Craft = 0x23, OpenMany = 0x29, BuffItem = 0x26,
        Packages = 0x24, Monologue = 0x28;

    // ---- texts

    string L(string text) => string.IsNullOrEmpty(text) ? "" : text[0] == '$' ? localize?.Invoke(text) ?? text : text;
    string Field(string name) => fields.TryGetValue(name, out var v) ? L(v as string) : "";

    /// <summary>The message, which the controller may change while the box is open.</summary>
    public string Message { get; private set; }
    public void SetMessage(string text)
    {
        text = L(text);
        if (text == Message) return;
        Message = text;
        Changed?.Invoke();
    }

    /// <summary>The text of a field of the box's picture, by the field's name; "" for none.</summary>
    public string Text(string field) => field switch
    {
        "m_msg" or "m_msgMain" or "textField" => Type switch
        {
            ItemLockConfirm => Field("itemLockConfirmDesc"), ItemLockNotify when Message.Length == 0 => L("$s_itemlock_msgbox_lock_notice_desc"),
            // without a text of its own the box asks about the chosen package
            Packages when Message.Length == 0 && Chosen >= 0 => PackageText("$s_autoaction_desc", Chosen), OpenMany => Filled("$s_ItemBox_MultiOpen_count", Said(Pieces), Said((long)Most)), _ => Counted(Message),
        },
        "m_title" or "m_msgTitle" => Field("title"), "m_hyperLink" => Link, "m_msg2" => Field("msg2"), "m_name" => Field("itemName"), "m_name2" => Field("itemName2"),
        "m_charName" => Field("charName"), "m_charDetail" => Field("charDetail"), "m_buffDesc" => Field("buffDesc"), "m_extraBuffDesc" => Field("extraBuffDesc"),
        "m_lockConfirm" when Type == ItemLockConfirm => L("$s_itemlock_msgbox_lock_confirm"),
        "m_lockConfirm" => Field("confirmMsg") is { Length: > 0 } other ? other : L("$s_itemlock_msgbox_lock_notice"),
        "m_warn" => L("$s_ItemBox_MultiOpen_warn"),
        "m_totalCount" => Counts ? Filled("$s_msgbox_total", Whole(Pieces)) : "",
        "m_errorMsg" => Error,
        "m_subText1" => L("$s_msgbox_apartment_subtext1"),
        "m_subText2" => L("$s_msgbox_apartment_subtext2"),
        _ => "",
    };

    /// <summary>The message's alignment when the box names one, null for that of the picture.</summary>
    public string Align => fields.TryGetValue("textAlign", out var a) ? a as string : null;
    /// <summary>The old price the message crosses out.</summary>
    public string Strike => Data.Strike;
    /// <summary>The size the box asks for, 0 for its own.</summary>
    public double Width => Number("width");
    public double Height => Number("height");
    double Number(string name) => fields.TryGetValue(name, out var v) ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0;

    /// <summary>The box takes every press beside it; false for a notice beside the play.</summary>
    public bool Modal => !(Flag("modaless") && Number("showModaless") != 0);
    /// <summary>Where the last notice stood, and the size of the stage then; null for the middle.</summary>
    public (double X, double Y, double StageWidth, double StageHeight)? Saved =>
        fields.TryGetValue("modalessPosData", out var v) && v is IDictionary<string, object> at ? (Of(at, "posX"), Of(at, "posY"), Of(at, "stageWidth"), Of(at, "stageHeight")) : null;
    bool Flag(string name) => fields.TryGetValue(name, out var v) && v is true;
    static double Of(IDictionary<string, object> at, string name) => at.TryGetValue(name, out var v) ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0;

    /// <summary>The binding of an item's slot, null for none.</summary>
    public string Slot(int at) => fields.TryGetValue(at == 0 ? "bagId" : "bagId2", out var v) ? v as string : null;
    /// <summary>The bindings of the items a craft takes.</summary>
    public List<string> Required { get; } = new();
    /// <summary>The picture beside the text: a buff's icon (of the chosen row where the box has a list), a character's portrait.</summary>
    public string Icon => Chosen >= 0 && Rows[Chosen].Of.TryGetValue("buffIcon", out var icon) ? icon as string : fields.TryGetValue("buffIcon", out var b) ? b as string : null;
    public string Profile => fields.TryGetValue("profile", out var v) ? v as string : null;

    // ---- buttons

    /// <summary>The buttons' labels, "" for one that is not there.</summary>
    public string[] Labels { get; } = new string[3];

    string FixedLabel(int at) => (Type, at) switch
    {
        (ItemLockConfirm, 0) => L("$s_common_yes"), (ItemLockConfirm, 1) => L("$s_common_no"), (ItemLockNotify, 0) => L("$s_common_confirm"),
        (UgcTerms, 0) => L("$s_msgbox_ugc_turms_ok"), (UgcTerms, 1) => L("$s_common_cancel"), _ => "",
    };

    public bool HasButton(int at) => (uint)at < 3 && Labels[at].Length > 0;

    /// <summary>What a key adds to a button's label, the longest first; empty for a button no key presses.</summary>
    public string Hint(int at) => !keyHints || !HasButton(at) ? "" : (at == Data.EnterButton ? " [Enter]" : "") + (at == Data.EscapeButton ? " [Esc]" : "");

    // ---- check boxes

    public sealed class Check
    {
        public string Label;
        public bool On;
    }

    /// <summary>The box asks for an agreement before its button can be pressed.</summary>
    bool Agrees => Type is Terms or CouponTerms or SimpleTerms;

    /// <summary>The two check boxes, null for one the box does not have.</summary>
    public Check[] Checks { get; } = new Check[2];

    bool Flag(string name, bool without) => fields.TryGetValue(name, out var v) ? v is true : without;

    Check CheckAt(int at)
    {
        string label = Field("checkbox" + at);
        if (label.Length == 0 || !Flag($"check{at}Enabled", true)) return null;
        // only these two have a second one; the item's box has one line under the item, for its title or for the check box
        if (at == 1 && Type is not (CheckBoxes or CouponTerms) || Type == CheckedSlot && Field("title").Length > 0) return null;
        return new Check { Label = label, On = at == 0 && Agrees ? Flag("agreement", false) : Flag($"check{at}Selected", false) };
    }

    public void Toggle(int at)
    {
        if (!Open || Checks[at] is not { } check) return;
        check.On = !check.On;
        Changed?.Invoke();
    }

    // ---- the list

    public readonly record struct Row(string Label, IDictionary<string, object> Of);
    public List<Row> Rows { get; } = new();
    public int Chosen { get; private set; }

    public void Choose(int row)
    {
        if (!Open || (uint)row >= (uint)Rows.Count || row == Chosen) return;
        Chosen = row;
        Changed?.Invoke();
    }

    /// <summary>The row of the buff the box was opened with.</summary>
    bool IsOwnBuff(Row row) => row.Of.TryGetValue("effectID", out var id) && id is uint i && i == (uint)Data.BuffId;

    // ---- the packages: how long something goes on by itself, and for how much

    static readonly Dictionary<string, object> NoValues = new();

    /// <summary>A text that names the action, a package's time and its price.</summary>
    string PackageText(string key, int at) => Filled(key, Field("actionName"), Duration((int)Number("autoActionMinute" + at)), PackagePrice(at));

    string Filled(string key, params string[] values)
    {
        string text = L(key);
        for (int i = 0; i < values.Length; i++) text = text.Replace("{" + i.ToString(CultureInfo.InvariantCulture) + "}", values[i]);
        return text;
    }

    static string Whole(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    string Duration(int minutes)
    {
        string hours = minutes < 60 ? "" : Filled("$s_common_hour_duration_param", Whole(minutes / 60)), rest = minutes % 60 == 0 ? "" : Filled("$s_common_min_param", Whole(minutes % 60));
        return hours.Length > 0 && rest.Length > 0 ? hours + " " + rest : hours + rest;
    }

    /// <summary>The full price, and beside it the reduced one while there is a sale (its rate in ten-thousandths, the rest rounded down).</summary>
    string PackagePrice(int at)
    {
        long merat = (long)Number("autoActionMerat" + at), meso = (long)Number("autoActionMeso" + at), rate = (long)Number("saleRate"), price = merat > 0 ? merat : meso;
        string money = merat <= 0 && meso > 0 ? "meso" : Flag("firstUseRedMerat", false) ? "rbmerat" : "merat";
        return rate == 0 ? Filled("$s_autoaction_original_" + money, Whole(price)) : Filled("$s_autoaction_sale_" + money, Whole(price), Whole(price * (10000 - rate) / 10000));
    }

    // ---- the quantity

    /// <summary>The box asks how many of its item.</summary>
    public bool Counts => CountsIn(Type) && fields.ContainsKey("itemCount");
    public static bool CountsIn(int type) => type is ShopTrade or Craft or OpenMany or BuffItem;
    public int Amount { get; private set; }
    /// <summary>The items the chosen count comes to: a pack holds several.</summary>
    long Pieces => Amount * Math.Max(1L, (long)Number("itemUnitCount"));
    /// <summary>The most that can be asked for.</summary>
    public int Most { get; private set; }

    /// <summary>The buttons under the number: the least, one more, ten more, a hundred more, the most.</summary>
    public const int Steps = 5;
    public string StepLabel(int at) => L(at switch { 0 => "$s_msgbox_min", 4 => "$s_msgbox_max", _ => "$s_msgbox_addsome" + at });

    /// <summary>One more or less, for the pad's left and right.</summary>
    public void StepBy(int by)
    {
        if (!Open || !Counts) return;
        SetAmount(Amount + by);
        EntrySet?.Invoke(0);
    }

    public void Step(int at)
    {
        if (!Open || !Counts) return;
        SetAmount(at switch { 0 => 1, 1 => Amount + 1, 2 => Amount + 10, 3 => Amount + 100, _ => Most });
        EntrySet?.Invoke(0);
    }

    void SetAmount(int amount)
    {
        amount = Math.Clamp(amount, 1, Most);
        if (amount == Amount) return;
        Amount = amount;
        Put(0, Said((long)amount));
        Price = PriceNow();
        Changed?.Invoke();
    }

    /// <summary>The price of the whole quantity as html, "" for a box without one. A shop writes it itself, with its currency's sign.</summary>
    public string Price { get; private set; } = "";
    readonly AsObject priceField;

    string PriceNow()
    {
        if (!fields.ContainsKey("itemPrice")) return "";
        long all = (long)Number("itemPrice") * Amount;
        if (priceField != null && fields.TryGetValue("shopTradeChangePriceFuntion", out var f) && f is Func<object[], object> write)
        {
            write(new[] { fields.GetValueOrDefault("shopSerialID"), priceField, (object)(double)all });
            return priceField.GetDynamic("htmlText") as string ?? "";
        }
        // without a function of the shop the price is one of mesos: a trade shows the coin in the text, a craft beside it
        return Type == ShopTrade ? Filled(MessageBoxData.CommonByKey("s_common_payment"), Whole(all), "export_common_icon_meso_h21", "-6") : Whole(all);
    }

    // ---- answers

    /// <summary>The box still waits for an answer.</summary>
    public bool Open { get; private set; } = true;
    public void Close() => Open = false;

    /// <summary>The button may be pressed: the first one waits for the agreement, or for one of the check boxes when the box asks for
    /// that. The original's Enter key passed over the check boxes; here it waits like the button.</summary>
    public bool Ready(int button)
    {
        if (button != 0) return true;
        if (Agrees || Type == InputChecked) return Checks[0]?.On ?? true;
        return !Flag("mustCheck", false) || Array.TrueForAll(Checks, c => c == null) || Array.Exists(Checks, c => c is { On: true });
    }

    static string Said(bool on) => on ? "true" : "false";

    /// <summary>The tag an answer hands over: the box's own, with what is checked or chosen in it.</summary>
    public string Tag
    {
        get
        {
            string own = Data.Extra;
            switch (Type)
            {
                case CheckBoxes:
                    foreach (var c in Checks) if (c != null) own += "," + Said(c.On);
                    return own;
                // told also for a check box without a text
                case CheckedSlot: return Field("title").Length > 0 || !Flag("check0Enabled", true) ? own : $"{own},{Said(Checks[0]?.On == true)}";
                case Terms or CouponTerms or SimpleTerms:
                    for (int i = 0; i < Checks.Length; i++) if (Checks[i] is { } c) own += $",checkbox{i}:{Said(c.On)}";
                    return own;
                case Packages: return $"{Said(Checks[0]?.On == true)},{(Chosen + 1).ToString(CultureInfo.InvariantCulture)}";
                case InputReset: return Said((long)Chosen);
                // both amounts as they are written, without the box's own tag
                case InputFund: return string.Join(":", Entries.ConvertAll(static e => e.Text));
                case ClubBuff: return (Chosen + 1).ToString(CultureInfo.InvariantCulture);
                default: return Entries.Count > 0 ? $"{own},{EntriesSaid}" : own;
            }
        }
    }

    /// <summary>The box answers. The controller closes it, or keeps it open and lets it answer again.</summary>
    public void Answer(int result)
    {
        if (Open) Report?.Invoke("OnClick", new object[] { result, Id, Tag, this });
    }

    /// <summary>A button is clicked.</summary>
    public void Press(int button)
    {
        if (HasButton(button) && Ready(button)) Answer(button);
    }

    /// <summary>The Enter key answers the box as it is now. The quit question wants its button pressed.</summary>
    public bool EnterAnswers => Open && Type != ExitPicture && HasButton(0) && Ready(0);
    /// <summary>The Enter key: the first button.</summary>
    public void Enter() { if (EnterAnswers) Answer(0); }

    /// <summary>What the Escape key, the end of the box's time and the closing of every box answer: the last of the buttons.</summary>
    public int EscapeResult => Type switch
    {
        // all but the item lock's notice say no even when they have one button only
        ExitPicture or InputChecked or UgcTerms or ItemLockConfirm or Craft or Monologue or OpenMany or TwoSlots => 1, ItemLockNotify => 0, Vertical or ClubBuff => -1,
        _ => !HasButton(1) ? 0 : !HasButton(2) ? 1 : 2,
    };
    public void Escape() => Answer(EscapeResult);

    /// <summary>The label of one of the two buttons for a page about players' own designs.</summary>
    public string PageLabel(int page) => L(page == 0 ? "$s_msgbox_ugc_turms_detail_view" : "$s_msgbox_ugc_turms_center_homepage");
    /// <summary>The game's constants turn each of the two off (ugcAttention, ugcInfringementCenter).</summary>
    public bool HasPage(int page) => Type == UgcTerms && Number(page == 0 ? "ugcAttention" : "ugcInfringementCenter") != 0;
    /// <summary>One of those buttons: an answer behind those of the box's own buttons, which keeps the box open.</summary>
    public void OpenPage(int page) { if (HasPage(page)) Answer(2 + page); }

    /// <summary>The text of the link to a page about the box, "" for a box without one. Only the terms have a place for it.</summary>
    public string Link => Type == Terms ? Field("hyperLinkTitle") : "";
    /// <summary>The link is no answer: the page opens and the box stays.</summary>
    public void OpenLink() { if (Open && Link.Length > 0) Report?.Invoke("onHyperLinkClick", Array.Empty<object>()); }

    /// <summary>The button that gives an item back instead of taking it.</summary>
    public bool CanRetract => Type == MarketRetract && Number("retraction") != 0;
    public string RetractLabel => L("$s_meratmarket_market_retract");
    /// <summary>It answers yes under another name: "pickup:1,2" becomes "retraction:1,2".</summary>
    public void Retract()
    {
        if (!Open || !CanRetract) return;
        int colon = Data.Extra.IndexOf(':');
        Report?.Invoke("OnClick", new object[] { 0, Id, colon < 0 ? "" : "retraction" + Data.Extra[colon..], this });
    }

    // ---- time

    /// <summary>The seconds left, -1 for a box without a time.</summary>
    public int Seconds { get; private set; }
    double part;
    public bool Counting => Open && Seconds > 0;

    /// <summary>Lets time pass: each second is told, and the last one answers.</summary>
    public void Advance(double dt)
    {
        if (!Counting) return;
        part += dt;
        while (part >= 1 && Counting)
        {
            part -= 1;
            Seconds--;
            Report?.Invoke("OnChangeTime", new object[] { Seconds });
            if (Seconds > 0 || !Open) continue;
            Report?.Invoke("OnPopupTimerComplete", Array.Empty<object>());
            Escape();
        }
    }
}
