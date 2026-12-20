namespace Ms2.Ui;

/// <summary>
/// A dialog's placed position in its <c>&lt;TypeName&gt;.xml</c> (the transform element) and its ratio to the stage, the
/// steps UIDialog shares between saving (vfunc_4 / vfunc_53, uidialog.cpp:261, :296), loading (vfunc_5 / vfunc_54,
/// uidialog.cpp:279, :324) and a window resize (vfunc_18, uidialog.cpp:734, and vfunc_17, :764). Used by
/// <see cref="UiController"/> for the movie dialogs and by <see cref="Hud.HudBadgePlacement"/> for our native HUD badge, so
/// both follow one rule.
/// </summary>
public static class DialogTransform
{
    const string Element = "transform";

    /// <summary>Writes transform.x and y, then with <paramref name="rates"/> (a drag bar) transform.rateX / rateY, the
    /// position over the stage size (uidialog.cpp:261: the client size times the UI scale).</summary>
    public static void Write(DialogSettings s, float x, float y, bool rates, double stageW, double stageH)
    {
        s.Set(Element, "x", x);
        s.Set(Element, "y", y);
        if (!rates) return;
        s.Set(Element, "rateX", x / (float)stageW);
        s.Set(Element, "rateY", y / (float)stageH);
    }

    /// <summary>The saved position on a stage of <paramref name="stageW"/> x <paramref name="stageH"/> (uidialog.cpp:324):
    /// transform.x and y, or, when a saved rateX or rateY is 0 or more, the rates times the stage size (both; a missing
    /// rate counts as -1). <c>Realign</c> is set when a rate is above 1: the client then re-aligns the dialog (m_60)
    /// instead of keeping the position.</summary>
    public static (float X, float Y, bool Realign) Read(DialogSettings s, double stageW, double stageH)
    {
        float x = 0f, y = 0f, rateX = -1f, rateY = -1f;
        s.Get(Element, "x", ref x);
        s.Get(Element, "y", ref y);
        s.Get(Element, "rateX", ref rateX);
        s.Get(Element, "rateY", ref rateY);
        if (rateX >= 0f || rateY >= 0f)
        {
            x = rateX * (float)stageW;
            y = rateY * (float)stageH;
        }
        return (x, y, rateX > 1f || rateY > 1f);
    }

    /// <summary>A window resize (uidialog.cpp:734, :764): the position keeps its ratio to the stage, from the stage size
    /// before the resize to the new one (both whole pixels, as the client's ints). The caller clamps it.</summary>
    public static (float X, float Y) Rescale(float x, float y, double oldW, double oldH, double newW, double newH)
    {
        float rateX = x / (float)(int)oldW, rateY = y / (float)(int)oldH;
        return ((float)(int)newW * rateX, (float)(int)newH * rateY);
    }
}
