using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Auto pad prompt style (GitHub issue #241) picks its art from the connected pad. The engine hands over the pad's name, its SDL GUID and the USB vendor / product
/// ids (no gamepad type), so <see cref="PadModels.Identify"/> is a table: ids first (a name differs by OS and driver), then the ids inside the GUID, then the name.
/// A pad no rule knows is drawn with the Generic style, no pad with the client's own prompts.
/// </summary>
public class PadModelTests
{
    // name only (no ids known)
    [TestCase("Xbox 360 Controller", PadModel.Xbox)]
    [TestCase("Xbox Wireless Controller", PadModel.Xbox)]
    [TestCase("Microsoft X-Box One pad", PadModel.Xbox)]
    [TestCase("XInput Gamepad", PadModel.Xbox)]
    [TestCase("Steam Virtual Gamepad", PadModel.Xbox)]
    [TestCase("PS4 Controller", PadModel.DualShock4)]
    [TestCase("Sony DualShock 4", PadModel.DualShock4)]
    [TestCase("Wireless Controller", PadModel.DualShock4)]
    [TestCase("PS3 Controller", PadModel.DualShock4)]
    [TestCase("PS5 Controller", PadModel.DualSense)]
    [TestCase("DualSense Wireless Controller", PadModel.DualSense)]
    [TestCase("Sony Interactive Entertainment DualSense Edge Wireless Controller", PadModel.DualSense)]
    [TestCase("Nintendo Switch Pro Controller", PadModel.SwitchPro)]
    [TestCase("Switch Pro Controller", PadModel.SwitchPro)]
    [TestCase("Nintendo Switch Joy-Con (L/R)", PadModel.SwitchPro)]
    [TestCase("Joy-Con (R)", PadModel.SwitchPro)]
    [TestCase("Nintendo Switch 2 Pro Controller", PadModel.Switch2)]
    [TestCase("Switch2 Pro Controller", PadModel.Switch2)]
    [TestCase("Joy-Con 2 (L/R)", PadModel.Switch2)]
    [TestCase("Steam Deck", PadModel.SteamDeck)]
    [TestCase("Valve Steam Deck Controller", PadModel.SteamDeck)]
    [TestCase("Steam Controller", PadModel.SteamController)]
    [TestCase("Generic USB Joystick", PadModel.Unknown)]
    [TestCase("8BitDo Pro 2", PadModel.Unknown)]
    [TestCase("", PadModel.Unknown)]
    [TestCase(null, PadModel.Unknown)]
    public void TheNameAloneNamesTheModel(string name, PadModel model) =>
        Assert.That(PadModels.Identify(name, null, -1, -1), Is.EqualTo(model));

    // USB ids beat the name
    [TestCase(0x054c, 0x05c4, "Generic", PadModel.DualShock4)]
    [TestCase(0x054c, 0x09cc, "Wireless Controller", PadModel.DualShock4)]
    [TestCase(0x054c, 0x0ce6, "Wireless Controller", PadModel.DualSense)]
    [TestCase(0x054c, 0x0df2, "Generic", PadModel.DualSense)]
    [TestCase(0x057e, 0x2009, "Generic", PadModel.SwitchPro)]
    [TestCase(0x057e, 0x2006, "Generic", PadModel.SwitchPro)]
    [TestCase(0x057e, 0x2007, "Generic", PadModel.SwitchPro)]
    [TestCase(0x057e, 0x2069, "Generic", PadModel.Switch2)]
    [TestCase(0x057e, 0x2066, "Generic", PadModel.Switch2)]
    [TestCase(0x28de, 0x1205, "Generic", PadModel.SteamDeck)]
    [TestCase(0x28de, 0x1102, "Generic", PadModel.SteamController)]
    [TestCase(0x28de, 0x1302, "Generic", PadModel.SteamController)]
    [TestCase(0x28de, 0x11ff, "Generic", PadModel.Xbox)]
    [TestCase(0x045e, 0x02ea, "Generic", PadModel.Xbox)]
    [TestCase(0x1234, 0x5678, "Generic", PadModel.Unknown)]
    [TestCase(0x1234, 0x5678, "Xbox Clone", PadModel.Xbox)]   // unknown ids fall to the name
    [TestCase(0x054c, 0x9999, "Generic", PadModel.Unknown)]   // a Sony id that no rule lists, unknown
    public void TheUsbIdsNameTheModel(int vendor, int product, string name, PadModel model) =>
        Assert.That(PadModels.Identify(name, null, vendor, product), Is.EqualTo(model));

    // SDL GUIDs: bus (USB 3 / Bluetooth 5), vendor at hex digits 8-11 and product at 16-19, little endian words
    [TestCase("030000004c050000cc09000000006800", 0x054c, 0x09cc)]
    [TestCase("030000004c050000e60c000000006800", 0x054c, 0x0ce6)]
    [TestCase("030000007e0500000920000000006800", 0x057e, 0x2009)]
    [TestCase("050000007e0500000920000001000000", 0x057e, 0x2009)]
    [TestCase("03000000de2800000512000000006800", 0x28de, 0x1205)]
    [TestCase("0300000047656e6572696320555342000", -1, -1)]   // 33 digits
    [TestCase("0300000047656e657269632055534200", -1, -1)]    // a name hash where the ids would be
    [TestCase("000000004c050000cc09000000006800", -1, -1)]    // not USB or Bluetooth
    [TestCase("zz0000004c050000cc09000000006800", -1, -1)]    // not hex
    [TestCase("", -1, -1)]
    [TestCase(null, -1, -1)]
    public void TheGuidCarriesTheUsbIds(string guid, int vendor, int product) =>
        Assert.That(PadModels.IdsOfGuid(guid), Is.EqualTo((vendor, product)));

    [TestCase("030000004c050000cc09000000006800", "Controller", PadModel.DualShock4)]
    [TestCase("030000004c050000e60c000000006800", "Wireless Controller", PadModel.DualSense)]
    [TestCase("030000007e0500000920000000006800", "Controller", PadModel.SwitchPro)]
    [TestCase("050000007e0500006920000001000000", "Controller", PadModel.Switch2)]
    [TestCase("03000000de2800000512000000006800", "Controller", PadModel.SteamDeck)]
    [TestCase("03000000de2800000211000000006800", "Controller", PadModel.SteamController)]
    [TestCase("0300000047656e657269632055534200", "Generic USB Joystick", PadModel.Unknown)]
    public void TheGuidAloneNamesTheModelWhenTheInfoHasNoIds(string guid, string name, PadModel model) =>
        Assert.That(PadModels.Identify(name, guid, -1, -1), Is.EqualTo(model));

    // Auto: model -> style. Unknown pad -> Generic, no pad -> Original (the client's own prompts), DualShock 4 and DualSense -> PlayStation
    [TestCase(PadModel.None, PadPromptStyle.Original)]
    [TestCase(PadModel.Unknown, PadPromptStyle.Generic)]
    [TestCase(PadModel.Xbox, PadPromptStyle.Xbox)]
    [TestCase(PadModel.DualShock4, PadPromptStyle.PlayStation)]
    [TestCase(PadModel.DualSense, PadPromptStyle.PlayStation)]
    [TestCase(PadModel.SwitchPro, PadPromptStyle.NintendoSwitch)]
    [TestCase(PadModel.Switch2, PadPromptStyle.NintendoSwitch2)]
    [TestCase(PadModel.SteamDeck, PadPromptStyle.SteamDeck)]
    [TestCase(PadModel.SteamController, PadPromptStyle.SteamController)]
    public void AutoPicksTheStyleOfTheModel(PadModel model, PadPromptStyle style)
    {
        Assert.That(PadModels.StyleOf(model), Is.EqualTo(style));
        Assert.That(PadPrompts.Resolve(PadPromptStyle.Auto, model), Is.EqualTo(style));
        // a style the player picked is never changed by the pad
        foreach (var chosen in new[] { PadPromptStyle.Original, PadPromptStyle.Xbox, PadPromptStyle.NintendoSwitch, PadPromptStyle.Generic })
            Assert.That(PadPrompts.Resolve(chosen, model), Is.EqualTo(chosen));
    }

    [Test]
    public void EveryModelHasAStyleAndNoModelIsLeftOut()
    {
        foreach (var model in Enum.GetValues<PadModel>())
        {
            var style = PadModels.StyleOf(model);
            Assert.That(style, Is.Not.EqualTo(PadPromptStyle.Auto), model.ToString());
            Assert.That(model == PadModel.None, Is.EqualTo(style == PadPromptStyle.Original), model.ToString());
        }
        // Identify never says "no pad": a pad that is there is at worst Unknown
        Assert.That(PadModels.Identify("whatever", "", -1, -1), Is.EqualTo(PadModel.Unknown));
    }
}
