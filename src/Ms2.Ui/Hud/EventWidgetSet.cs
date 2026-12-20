namespace Ms2.Ui.Hud;

/// <summary>
/// UIEventWidgetDialog::FUN_140c59350 (@0x140c59350), which CUIService::FUN_141ad9e50(0x620001d) runs at every field entry
/// (uiservice.cpp:777): each event widget kind not open yet whose event is on (vfunc_84, <see cref="EventWidgetController.ShouldOpen"/>)
/// opens; a kind already open stays as it is, so a field entry never opens a second one.
/// </summary>
public static class EventWidgetSet
{
    /// <summary>The <paramref name="candidates"/> to open now: those whose kind <paramref name="isOpen"/> does not hold and whose
    /// event is on, in the given order.</summary>
    public static List<EventWidgetController> ToOpen(IEnumerable<EventWidgetController> candidates, Func<Type, bool> isOpen)
        => candidates.Where(c => c != null && !isOpen(c.GetType()) && c.ShouldOpen()).ToList();
}
