using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    [Test]
    [GameData]
    public void EveryOpenMassiveItemChecksTheWorldInTheClientsOrderThenAsksForTheText()
    {
        // OpenMassive @0x140d20710 (itemfunctiondispatch.cpp:1782): shutdown, a portal under the player, ten tipped portals, no field
        // data (silent), the field type, the massive event field, the instance type (a wedding hall for weddingParty), the state and
        // the scene; then a type 5 box (input 5, 6 characters) tagged "openMassive"; its yes (@0x1419ff130) checks again and uses it.
        var ids = ItemsOfFunction("OpenMassive");
        if (ids.Count == 0) Assert.Ignore("the data has no OpenMassive item");
        var unnamed = new List<string>();
        foreach (int id in ids)
        {
            var (c, model, item, sent, boxes, raised) = UseSetup("OpenMassive", id);
            var notices = new List<string>();
            c.NoticeText += notices.Add;
            c.FieldName = f => $"map{f}";
            if (string.IsNullOrEmpty(model.Tables.MapName(item.Data.FunctionXmlInt("fieldID")))) unnamed.Add($"{id}:{item.Data.FunctionXmlInt("fieldID")} [{item.Data.FunctionParameter}]");
            string flag = item.Data.FunctionXmlString("weddingParty");
            bool wedding = flag == "1" || flag.Equals("true", StringComparison.OrdinalIgnoreCase);
            var good = new OpenMassiveFacts(false, true, 0, 0, true, 0, wedding ? 0xf : 0, 0, 1, FieldReactors.FieldSubSceneId);
            var world = good;
            c.OpenMassiveWorld = () => world;
            string what = $"item {id}{(wedding ? " (wedding)" : "")}";
            string K(string key) => model.Tables.Common(key) ?? "";
            void Refuses(OpenMassiveFacts w, string text, string why)
            {
                world = w; notices.Clear();
                Assert.That(c.UseItem(item, true), Is.False, $"{what}: {why}");
                Assert.That((notices.Count == 0 ? null : notices.Single(), boxes.Count, sent.Count, raised.Count), Is.EqualTo((text, 0, 0, 0)), $"{what}: {why}");
            }
            Refuses(good with { Shutdown = true }, model.Tables.Common(0x2f7) ?? "", "shut down");
            Refuses(good with { PlayerPortals = 1 }, K(OpenMassiveCheck.AnotherPortalKey), "a portal under the player");
            Refuses(good with { TippedPortals = 10 }, K(OpenMassiveCheck.TooManyPortalsKey), "ten tipped portals");
            Refuses(good with { HasFieldData = false }, null, "no field data");
            Refuses(good with { FieldType = 2 }, K(OpenMassiveCheck.CantOpenKey), "field type");
            Refuses(good with { MassiveEventField = 1 }, K(OpenMassiveCheck.CantOpenKey), "massive event field");
            Refuses(good with { InstanceType = wedding ? 0 : 8 }, K(OpenMassiveCheck.CantOpenKey), "instance type");
            Refuses(good with { StateId = 2 }, K(OpenMassiveCheck.InvalidStateKey), "state");
            Refuses(good with { SubSceneId = 0 }, K(OpenMassiveCheck.InvalidStateKey), "scene");

            world = good; notices.Clear();
            Assert.That(c.UseItem(item, true), Is.True, what);
            var box = boxes.Single();
            int field = item.Data.FunctionXmlInt("fieldID");
            uint ms = (uint)(item.Data.HasFunctionXmlKey("portalDurationTick") ? item.Data.FunctionXmlInt("portalDurationTick") : 60000);
            int max = item.Data.HasFunctionXmlKey("maxCount") ? item.Data.FunctionXmlInt("maxCount") : 1;
            string fmt = wedding ? K(OpenMassiveCheck.OpenWeddingKey) : "";
            if (fmt.Length == 0) fmt = K(OpenMassiveCheck.OpenKey);
            Assert.That((box.Type, box.Extra, box.ItemUid, box.InputType, box.InputMaxChars, box.Msg, notices.Count, sent.Count),
                Is.EqualTo((5, InventoryController.OpenMassiveTag, 50L, 5, 6,
                            ClientFormat.Format(fmt, $"map{field}", max,
                                                CharacterListController.TimeSpanText(ms / 1000, false)), 0, 0)), what);

            var mb = new MessageBoxController { UseOpenMassive = c.ConfirmOpenMassive, data = box };
            world = good with { PlayerPortals = 1 };
            Assert.That(mb.HandleOpenMassiveButton(0, "7"), Is.False, $"{what}: the yes checks again");
            Assert.That((notices.Single(), sent.Count), Is.EqualTo((K(OpenMassiveCheck.AnotherPortalKey), 0)), what);
            Assert.That(mb.HandleOpenMassiveButton(1, "7"), Is.True, $"{what}: the other button");
            world = good;
            Assert.That(mb.HandleOpenMassiveButton(0, "7"), Is.True, what);
            Assert.That(sent, Is.EqualTo(new[] { (50L, "7") }), $"{what}: the item is used with the typed text");
        }
        TestContext.Out.WriteLine($"OpenMassive items checked: {ids.Count} ({string.Join(",", ids.Take(8))}); no map name in the table (item:field): {string.Join(",", unnamed)}");
    }

    [Test]
    [GameData]
    public void OpenMassiveWithoutTheWorldHostTakesTheOldNotice()
    {
        var ids = ItemsOfFunction("OpenMassive");
        if (ids.Count == 0) Assert.Ignore("the data has no OpenMassive item");
        var (c, _, item, sent, boxes, raised) = UseSetup("OpenMassive", ids[0]);
        c.UseItem(item, true);
        Assert.That((raised, sent.Count, boxes.Count), Is.EqualTo((new[] { "notifySlotUse" }, 0, 0)));
    }

    [Test]
    public void FunctionXmlWithASpaceAfterTheBracketIsRead()
    {
        // The data writes the massive items as "< v fieldID=... />"; the values are read like the glued form.
        var d = new Ms2.Ui.Items.ItemData { FunctionName = "OpenMassive", FunctionParameter = "< v fieldID=\"84000003\" portalDurationTick=\"180000\" maxCount=\"70\" weddingParty=\"1\" />" };
        Assert.That((d.FunctionXmlInt("fieldID"), d.FunctionXmlInt("maxCount"), d.FunctionXmlString("weddingParty"), d.HasFunctionXmlKey("portalDurationTick")),
            Is.EqualTo((84000003, 70, "1", true)));
        var glued = new Ms2.Ui.Items.ItemData { FunctionParameter = "<v fieldID=\"5\" />" };
        Assert.That((glued.FunctionXmlInt("fieldID"), glued.FunctionXmlInt("none")), Is.EqualTo((5, 0)));
    }

    [Test]
    [GameData]
    public void EveryFunctionXmlOfTheDataParses()
    {
        // Whole list: an item whose function parameter is "<...>" must give its values (a key of the data, here any attribute).
        var packs = Packs();
        var table = new Ms2.Ui.Items.ItemDataTable(packs);
        var bad = new List<string>();
        int xml = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (table.Get(id) is not { HasFunction: true, HasFunctionXml: true } d) continue;
            xml++;
            string inner = d.FunctionParameter.Substring(1).TrimStart();
            int eq = inner.IndexOf('=');
            if (eq < 0) continue;                       // no attribute
            var name = System.Text.RegularExpressions.Regex.Match(inner, @"\s([A-Za-z_][\w]*)\s*=");
            if (!name.Success) continue;
            if (!d.HasFunctionXmlKey(name.Groups[1].Value)) bad.Add($"{id}:{d.FunctionParameter}");
        }
        TestContext.Out.WriteLine($"function xml items: {xml}, unreadable: {bad.Count} {string.Join(" | ", bad.Take(5))}");
        Assert.That(bad, Is.Empty);
    }
}
