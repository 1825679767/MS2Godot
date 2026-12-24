using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Shop;

/// <summary>
/// What the player sees of a refused market request: CMeratMarketMan::OnErrorReply (@0x140d5f610, meratmarketman.cpp:2804-2905), the
/// MeretMarket mode 0x00 answer. The manager shows the box or the notice itself, with no market window open too; only
/// 0x8b and 0xad also empty inputs of an open one. The request's own side (HandleErrorByRequestKind, :2745) is
/// <see cref="MeratHeldProducts"/>'s: the settlement and the emptied search list.
/// <para>HandleErrorByRequestKind also puts string 0xa20 under the input of a box tagged "inputSeller" when a seller could not be
/// added (kind 0x17). No code of the client makes a box with that tag, so nothing is shown there.</para>
/// </summary>
public sealed class MeratMarketErrors
{
    /// <summary>The bag's warning voice with code 0x89 (s_warningBag, :131).</summary>
    public const string BagWarningSound = "system_notice_error_warningBag";
    /// <summary>The number in the box of code 0x79 (FormatStringId(0xa29, 100)).</summary>
    public const int ListingLimit = 100;
    /// <summary>The request kind of a purchase (the buy request's mode, 0x1e).</summary>
    public const byte PurchaseKind = 0x1e;

    /// <summary>GetStringCommon(id) and GetStringCommonByKey(key).</summary>
    public Func<int, string> Text = _ => "";
    public Func<string, string> TextKey = _ => "";
    /// <summary>The PropertyProtectionTime constant (+0x6aa8), the number of code 0xb6's text.</summary>
    public Func<int> ProtectionTime = () => 0;
    /// <summary>ShowMessageBox(text, 0, 0, "").</summary>
    public Action<string> ShowBox = _ => { };
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>PlaySystemSound(key, "").</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>CUIService::FUN_141add1f0, the box about the lack of merets that leads to the charge page.</summary>
    public Action LackMerat = () => { };
    /// <summary>UIMeratMarketRegisterDialog::ClearTagInputs of the open listing window (0x4ec5).</summary>
    public Action ClearTagInputs = () => { };
    /// <summary>ClearSearchInput of the open blueprint market (true) or market (false).</summary>
    public Action<bool> ClearSearchInput = _ => { };
    /// <summary>m_n2a0 = 0 (:2904): no queued purchase waits for its answer any more. The client leaves the rest of the queue and its
    /// bill window as they are; the caller ends the run (<see cref="MeratPurchaseQueue.Cancel"/>), so nothing is bought twice. The
    /// client drops the flag for every refusal; here only a refused purchase (<see cref="PurchaseKind"/>) ends the run, because a
    /// refused listing or search says nothing about the purchase that is still waiting for its own answer.</summary>
    public Action EndPurchases = () => { };

    /// <summary>String 0xa0b (s_meratmarket_error_bancheck_desc_or_tags). Neither data set has a row for its key, so the client's box is
    /// empty; the texts of the two cases it covers, the description's and the tags', stand in for it.</summary>
    string BannedDescriptionOrTags() => Text(0xa0b) is { Length: > 0 } text ? text : Text(0xa09) + "\n" + Text(0xa0a);

    /// <summary>One refused request.</summary>
    public void OnError(MeratMarketError error)
    {
        if (error == null) return;
        switch (error.Code)
        {
            case 0x89: Notice(Text(0x43)); PlaySound(BagWarningSound); break;
            case 0x88: LackMerat(); break;
            case 0x6a: Notice(Text(0x88)); break;
            case 0x99: ShowBox(Text(0x9f1)); break;
            case 0x98: ShowBox(Text(0xa3f)); break;
            case 0x7d: ShowBox(Text(0xa05)); break;
            case 0x82: ShowBox(ClientFormat.Format(Text(0xa06), error.Code)); break;
            case 0x77: ShowBox(Text(0xa0e)); break;
            case 0x8e or 0x8f: ShowBox(Text(0xa0d)); break;
            case 0x8d: ShowBox(Text(0x444)); break;
            case 0x8a: ShowBox(Text(0xa09)); break;
            case 0x8b: ClearTagInputs(); ShowBox(Text(0xa0a)); break;
            case 0x8c: ShowBox(BannedDescriptionOrTags()); break;
            case 0x79: ShowBox(ClientFormat.Format(Text(0xa29), ListingLimit)); break;
            case 0x9a or 0xb9: ShowBox(Text(0xa07)); break;
            case 0x9b: ShowBox(Text(0xa08)); break;
            case 0xad: ClearSearchInput(error.BlueprintDialog == 1); ShowBox(Text(0x8b7)); break;
            case 0xaa: Notice(TextKey("s_meratmarket_error_search_ing")); break;
            case 0xb6: Notice(ClientFormat.Format(Text(0x688), ProtectionTime(), ClientFormat.Format(Text(0x5a7)))); break;
            case 0xbc: break;
            default: Notice(ClientFormat.Format(Text(0xa0c), error.ShownCode)); break;     // 0x68 and 0x7c too
        }
        if (error.Kind == PurchaseKind) EndPurchases();
    }
}
