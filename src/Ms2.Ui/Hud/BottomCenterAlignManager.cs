namespace Ms2.Ui.Hud;

/// <summary>
/// UIBottomCenterAlignManager (uibottomcenteralignmanager.cpp): stacks the bottom-centre dialogs, the highlight menu
/// (UIHighlightGameMenu, 0x4f75) under the recall notices (UIRecallScrollNotifyDialog, 0x4edd). The client finds each by its
/// UI id (CUIService::FindObject, :28 and :39); here the HUD sets the two it made.
/// </summary>
public sealed class BottomCenterAlignManager
{
    /// <summary>The height each active dialog takes (60 px).</summary>
    public const int Step = 60;

    public HighlightGameMenuController Menu;
    public RecallScrollNotifyController Recall;

    /// <summary>The height all active ones take together.</summary>
    public int Height => (Menu is { IsActive: true } ? Step : 0) + (Recall is { IsActive: true } ? Step : 0);

    /// <summary>
    /// FUN_140bc1730 (@0x140bc1730, :51): the offset starts at 0; an active menu takes <see cref="Step"/>; an active recall
    /// dialog gets the offset (SetOffset), is laid out again (vfunc_43), and takes <see cref="Step"/>. An inactive recall
    /// dialog keeps its old offset.
    /// </summary>
    public void Restack()
    {
        int offset = 0;
        if (Menu != null && Menu.IsActive) offset -= Step;
        if (Recall != null && Recall.IsActive)
        {
            Recall.SetOffset(offset);
            Recall.Relayout();
            offset -= Step;
        }
    }
}
