using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>Draws <see cref="PhoneEnchantWindow"/>. <paramref name="clips"/> are the pictures of the enchant movie, for the film.</summary>
sealed partial class PhoneEnchantCanvas(PhoneEnchantHost host, UiAssets assets, PhoneSet set, NativePictures clips, Func<string, Texture2D> image, Action<string> missing)
    : PhoneUpgradeCanvas(host, host.Window, assets, set, image, missing)
{
    static readonly StringName NodeName = "PhoneEnchantCanvas";

    public PhoneEnchantWindow Window { get; } = host.Window;
    readonly Func<string, string> words = assets.Str;

    public override void _Ready()
    {
        Name = NodeName;
        base._Ready();
    }

    protected override PanelFilm NewFilm() => new EnchantFilm(this, clips, words, Window.State);
    protected override string BindingOf(int shown) => shown == ChosenSlot ? Window.State.Shown?.EnchantItem : Window.State.Outcome?.Binding;
    protected override bool SlotMembers(string binding, List<(string Name, object Value)> members) => Window.State.SlotMembers(binding, members);
    protected override (bool Moved, bool Shown) TakeFilm()
    {
        var what = Window.TakeFilm();
        return (what != EnchantDirty.None, (what & (EnchantDirty.Info | EnchantDirty.Result)) != 0);
    }
}
