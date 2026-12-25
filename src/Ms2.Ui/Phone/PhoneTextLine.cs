using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Phone;

/// <summary>A phone window's line to write in: the runtime's field, seen only while it has the focus. The window draws its text otherwise.</summary>
public sealed class PhoneTextLine(Player player, AsTextField field) : ITextLine
{
    public AsTextField Field => field;
    public string Text => field.Text;
    public bool Focused => ReferenceEquals(player.Focus, field) && field.OnStage;
    public event Action Changed;
    public event Action<bool> FocusChanged;

    public void SetText(string text)
    {
        text ??= "";
        if (field.Text != text) field.text = text;
        field.setSelection(text.Length, text.Length);
    }

    public void Focus(bool on)
    {
        if (on == Focused) return;
        if (on) field.visible = true;
        player.SetFocus(on ? field : null, null);
    }

    internal void Typed() => Changed?.Invoke();
    internal void Focusing(bool on)
    {
        if (!on) field.visible = false;
        FocusChanged?.Invoke(on);
    }
}
