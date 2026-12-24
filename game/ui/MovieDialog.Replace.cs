namespace Ms2Godot.Ui;

public partial class MovieDialog
{
    /// <summary>
    /// The same controller gets another dialog in this one's place while it runs (its movie, or a window without one): this one
    /// saves its place, unloads and goes, and <paramref name="make"/> gives the dialog that takes its slot among the layers. The
    /// controller loads again, so what it showed is its own to show again.
    /// </summary>
    public MovieDialog ReplacedBy(System.Func<MovieDialog> make)
    {
        var parent = GetParent();
        bool shown = Visible;
        if (Host.Controller is { IsClosed: false } c) c.SaveTransform();
        Host.Unload();
        native?.Release();    // its freeing comes later: the controller must find the next one's clip
        QueueFree();
        var next = make();
        next.Visible = shown;
        parent.AddChild(next);
        // the released dialog keeps its slot until its nodes are freed: the new one stands just below it
        parent.MoveChild(next, GetIndex());
        return next;
    }
}
