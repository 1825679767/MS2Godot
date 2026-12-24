using System.Globalization;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIHomeResizeDialog (ms2/client/ms2/uihomeresizedialog.cpp; UI id 0x4f7e, GetTypeName "HomeResizeDialog" @0x140c2bd20): the
/// interior size panel of the own house in plot mode 3. It shows the area and height levels with extend and shrink buttons;
/// each asks a yes/no box (preset 1) whose yes sends RequestCube 0x25 / 0x26 / 0x2c / 0x2d. Opened by the game scene's open
/// list (uiservice.cpp:759-762) and refreshed after the server's resize answers (FUN_140c2bf40 / FUN_140c2bf70, both the fill).
/// UIUGCHousingPointDialog derives from it (<see cref="HousingPointDialogController"/>).
/// </summary>
public class HomeResizeDialogController : UiController
{
    public const int UiId = 0x4f7e;
    /// <summary>CFeatureManager feature 0xe4: the shrink buttons.</summary>
    public const int ShrinkFeature = 0xe4;

    public override string Movie => "uihomeresizedialog";
    protected override string EntityMethod => "buildInteriorExtension";
    public override string TypeName => "HomeResizeDialog";
    /// <summary>The ctor's SetFlag(0, 1) (uihomeresizedialog.cpp:73): always on (UIDialog::vfunc_56), so the Esc key, the field Esc's
    /// open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846; CUIService::IsDialogClosable,
    /// uiservice.cpp:1005). The housing point window (UIUGCHousingPointDialog) is one of these and keeps it.</summary>
    public override bool AlwaysOn => true;

    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>CubeMapInformationService FUN_1410c3470 (f2f8): the house's area level.</summary>
    public Func<int> Area = () => 0;
    /// <summary>CubeMapInformationService FUN_1410c34b0 (f2fc): the house's height level.</summary>
    public Func<int> Height = () => 0;
    /// <summary>GetMasteryInteriorTable's extend rows; null leaves every step out (no next or previous level).</summary>
    public Func<HousingExtendTable> Table = () => null;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>CContentShutdown content 99 (the global client's 0x66): making the home smaller is shut down, here and in the housing point window.</summary>
    public const int ShrinkContent = 99;
    bool ShrinkShutdown => Host?.Model?.IsContentShutdown(ShrinkContent) == true;
    /// <summary>The movies' shrinkEnable: feature 0xe4 is on and the content is not shut down.</summary>
    public bool ShrinkEnabled => FeatureEnabled(ShrinkFeature) && !ShrinkShutdown;
    /// <summary>CAchieveManager::IsGradeCleared(trophy, grade).</summary>
    public Func<int, int, bool> GradeCleared = (_, _) => false;
    /// <summary>FUN_14093bad0(trophy, grade, format): the trophy's tagged title ("" for none).</summary>
    public Func<int, int, string, string> TaggedTitle = (_, _, _) => "";
    public Func<int, string> Common = MessageBoxData.Common;
    public Func<string, string> CommonByKey = MessageBoxData.CommonByKey;
    /// <summary>FUN_141275260(text, 1, 1) / ShowSystemNotice: the system notice.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The ASDialog vfunc_2 y offset (FUN_1418dd100 @0x1418dd100, uibuiltindialog.cpp:59, DAT_1439f8cd4: 34, never written).</summary>
    public const int AlignY = 34;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_140d73c60 of a box built by CreateMessageBox and given its callback.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    /// <summary>OnLoadComplete (@0x140c2bd70): UIDialog's, then the fill (vfunc_84).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        AfterDialogLoad();
    }

    /// <summary>What follows UIDialog::OnLoadComplete: here the fill; the housing point dialog's own OnLoadComplete replaces it
    /// (it calls UIDialog's directly).</summary>
    protected virtual void AfterDialogLoad() => Refresh();

    /// <summary>vfunc_43 (@0x140c2bdb0): the ASDialog's align 5 with the shared y offset.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 5, 0, AlignY);
    }

    /// <summary>vfunc_28 (@0x140c2be50): UIDialog's, then (_stricmp) the four buttons, each answered.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onshrinkarea": OnShrink(true); return true;
            case "onshrinkheight": OnShrink(false); return true;
            case "onextensionarea": OnExtensionArea(); return true;
            case "onextensionheight": OnExtensionHeight(); return true;
        }
        return false;
    }

    protected string K(string key, params object[] args) => ClientFormat.Format(CommonByKey(key) ?? "", args);

    /// <summary>FUN_1418fec00(1, price, false): s_common_payment with the grouped meso and the meso icon (export_common_icon_meso_h21, -6).</summary>
    string Payment(long price) => K("s_common_payment", NumberText.MesoText(price.ToString(CultureInfo.InvariantCulture)), "export_common_icon_meso_h21", -6);

    /// <summary>
    /// OnShrinkArea (@0x140c2bfa0) / OnShrinkHeight (@0x140c2c2f0): shut down, notice 0x2f7; else with feature 0xe4 the previous
    /// level: none, the "can't shrink" notice; else box type 1 (s_home_shrink_area_messagebox / s_home_shrink_height_messagebox
    /// with the current and previous level), preset 1, whose yes sends 0x26 / 0x2d.
    /// </summary>
    void OnShrink(bool area)
    {
        if (ShrinkShutdown) { Notice(Common(0x2f7)); return; }
        if (!FeatureEnabled(ShrinkFeature)) return;
        int cur = area ? Area() : Height();
        int? prev = area ? Table()?.PreviousArea(cur)?.Area : Table()?.PreviousHeight(cur)?.Height;
        if (prev is not int p)
        {
            Notice(CommonByKey(area ? "s_ugcmap_cant_shrink_area_level_anymore" : "s_ugcmap_cant_shrink_height_level_anymore"));
            return;
        }
        Ask(K(area ? "s_home_shrink_area_messagebox" : "s_home_shrink_height_messagebox", cur, p),
            area ? HomeResizeRequest.AreaDown : HomeResizeRequest.HeightDown);
    }

    /// <summary>
    /// OnExtensionArea (@0x140c2c640): no next level, notice 0xcaa; else the price text and the next row's trophy title (Width and
    /// Length hold the trophy id and grade); s_home_extension_area_trophy_messagebox, or s_home_extension_area_messagebox when the
    /// title is empty or the grade is cleared; yes sends 0x25.
    /// </summary>
    void OnExtensionArea()
    {
        int cur = Area();
        if (Table()?.NextArea(cur) is not { } next) { Notice(Common(0xcaa)); return; }
        string price = Payment(next.Price);
        string trophy = TaggedTitle(next.Width, next.Length, "") ?? "";
        string text = trophy.Length == 0 || GradeCleared(next.Width, next.Length)
            ? K("s_home_extension_area_messagebox", cur, next.Area, price)
            : K("s_home_extension_area_trophy_messagebox", cur, next.Area, trophy, price);
        Ask(text, HomeResizeRequest.AreaUp);
    }

    /// <summary>OnExtensionHeight (@0x140c2cac0): no next level, notice 0xcab; else s_home_extension_height_messagebox; yes sends 0x2c.</summary>
    void OnExtensionHeight()
    {
        int cur = Height();
        if (Table()?.NextHeight(cur) is not { } next) { Notice(Common(0xcab)); return; }
        Ask(K("s_home_extension_height_messagebox", cur, next.Height, Payment(next.Price)), HomeResizeRequest.HeightUp);
    }

    /// <summary>CreateMessageBox(1, text), SetButtonPreset(1), the SendRequestCubeMode callback (uihomeresizedialog.cpp:220-262):
    /// answer 0 sends the mode; every answer returns true.</summary>
    void Ask(string text, byte mode)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) =>
        {
            if (button == 0) Send(new HomeResizeRequest(mode));
            return true;
        });
        box.SetButtonPreset(1);
        ShowBox(box);
    }

    /// <summary>
    /// vfunc_84 (@0x140c2cf50): needs a player; shrinkEnable = feature 0xe4 and not shut down, extensionEnable always;
    /// extensionArea / extensionHeight the s_home_info_area / s_home_info_height texts of the current levels; then
    /// "buildInteriorExtension".
    /// </summary>
    public virtual void Refresh()
    {
        if (!HasPlayer() || Host?.Entity is not { } e) return;
        Host.Invoke(e, "buildInteriorExtension", Host.Obj(
            ("extensionArea", K("s_home_info_area", Area())),
            ("extensionHeight", K("s_home_info_height", Height())),
            ("shrinkEnable", ShrinkEnabled),
            ("extensionEnable", true)));
    }
}
