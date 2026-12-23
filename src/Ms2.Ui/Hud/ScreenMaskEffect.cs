using System;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// A screenMasking post effect's clock and mask strength (ScreenMaskingEffect @0x140dca1b0, screenmaskingeffectparam.cpp:54-137):
/// <see cref="PostEffectClock"/>'s value is the share of the mask texture over the screen (post step 8).
/// The node (<c>ScreenMaskEffectNode</c>) multiplies the mask texture's own alpha by <see cref="Blend"/> via
/// <c>SelfModulate.A</c>, matching ScreenMaskingRenderStep's blend of the texture with the mask constant.
/// </summary>
public sealed class ScreenMaskEffect : PostEffectClock
{
    public ScreenMaskEffect(EffectScreenMaskParam param) : base(param) => Texture = param.Texture;

    /// <summary>The texture's file name under Image/ScreenMask.</summary>
    public string Texture { get; }
    /// <summary>The mask shader constant (DAT_143ae5340): the share of the screen the mask covers, 0 to 1.</summary>
    public float Blend => Value;
}
