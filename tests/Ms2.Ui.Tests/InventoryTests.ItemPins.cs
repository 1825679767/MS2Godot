using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    ItemData PinnedItem(int id)
    {
        if (new ItemDataTable(Packs()).Get(id) is not { HasFunction: true } d) { Assert.Ignore($"the data has no item {id}"); return null; }
        return d;
    }

    [Test]
    [GameData]
    public void OpenMassiveItemsReadTheirLiteralValues()
    {
        // Literal pins outside the sweeps (the sweeps re-derive their numbers with the handler's own readers).
        var plain = PinnedItem(20301054);
        Assert.That((plain.FunctionName, plain.FunctionXmlInt("fieldID"), plain.FunctionXmlInt("maxCount"), plain.FunctionXmlInt("portalDurationTick"),
                     plain.FunctionXmlString("weddingParty")), Is.EqualTo(("OpenMassive", 81000002, 50, 180000, "")));
        var wedding = PinnedItem(20001698);
        Assert.That((wedding.FunctionXmlInt("fieldID"), wedding.FunctionXmlInt("maxCount"), wedding.FunctionXmlInt("portalDurationTick"),
                     wedding.FunctionXmlString("weddingParty")), Is.EqualTo((84000003, 70, 180000, "1")));
    }

    [Test]
    [GameData]
    public void OpenMassiveBoxTextsOfTheLiteralItems()
    {
        var (c, model, item, _, boxes, _) = UseSetup("OpenMassive", 20301054);
        var savedCommon = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = k => model.Tables.Common(k) ?? "";   // the span text reads the static table
        try
        {
            c.FieldName = f => $"map{f}";
            c.OpenMassiveWorld = () => new OpenMassiveFacts(false, true, 0, 0, true, 0, 0, 0, 1, FieldReactors.FieldSubSceneId);
            Assert.That(c.UseItem(item, true), Is.True);
            Assert.That(boxes.Single().Msg, Does.Contain("map81000002").And.Contain("50").And.Contain("3 min"));
            var (c2, model2, item2, _, boxes2, _) = UseSetup("OpenMassive", 20001698);
            c2.FieldName = f => $"map{f}";
            c2.OpenMassiveWorld = () => new OpenMassiveFacts(false, true, 0, 0, true, 0, 0xf, 0, 1, FieldReactors.FieldSubSceneId);
            Assert.That(c2.UseItem(item2, true), Is.True);
            // s_msg_item_open_massive_open_wedding: the data may carry no text for it (the client then shows an empty text as well)
            if ((model2.Tables.Common(OpenMassiveCheck.OpenWeddingKey) ?? "").Length == 0)
                Assert.That(boxes2.Single().Msg, Is.Empty);
            else
                Assert.That(boxes2.Single().Msg, Does.Contain("map84000003").And.Contain("70").And.Contain("3 min"));
        }
        finally { MessageBoxData.CommonByKey = savedCommon; }
    }

    [Test]
    [GameData]
    public void OpenWebPageItemReadsItsLiteralAddress()
    {
        var d = PinnedItem(20300259);
        Assert.That((d.FunctionName, d.FunctionArgs.ToArray()), Is.EqualTo(("OpenWebPage", new[] { "http://maplestory2.nexon.com/cashshop/address" })));
        var (c, _, item, _, _, _) = UseSetup("OpenWebPage", 20300259);
        var opened = new List<(string, bool)>();
        c.OpenWebPageHost = (url, inGame) => opened.Add((url, inGame));
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That(opened, Is.EqualTo(new[] { ("http://maplestory2.nexon.com/cashshop/address", false) }));
    }

    [Test]
    public void TheFunctionXmlIsParsedOncePerParameterNotOnEveryRead()
    {
        // The spaced form throws once on the plain parse; reading it six times (a use, a hover) must not throw again.
        var d = new ItemData { FunctionName = "OpenMassive", FunctionParameter = "< v fieldID=\"84000003\" maxCount=\"70\" weddingParty=\"1\" />" };
        int thrown = 0, me = Environment.CurrentManagedThreadId;
        System.EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> h = (_, e) => { if (Environment.CurrentManagedThreadId == me && e.Exception is System.Xml.XmlException) thrown++; };
        AppDomain.CurrentDomain.FirstChanceException += h;
        try
        {
            for (int i = 0; i < 6; i++) Assert.That((d.FunctionXmlInt("fieldID"), d.HasFunctionXmlKey("maxCount"), d.FunctionXmlString("weddingParty")), Is.EqualTo((84000003, true, "1")));
        }
        finally { AppDomain.CurrentDomain.FirstChanceException -= h; }
        Assert.That(thrown, Is.LessThanOrEqualTo(1), "parse exceptions over six reads");
    }

    [Test]
    public void TheParsedFunctionXmlIsKeptUntilTheParameterChanges()
    {
        var d = new ItemData { FunctionParameter = "< v fieldID=\"84000003\" />" };
        Assert.That(d.FunctionXml, Is.SameAs(d.FunctionXml));
        var first = d.FunctionXml;
        d.FunctionParameter = "<v fieldID=\"5\" />";
        Assert.That(d.FunctionXml, Is.Not.SameAs(first));
        Assert.That(d.FunctionXmlInt("fieldID"), Is.EqualTo(5));
    }

    [Test]
    [GameData]
    public void QuestItemsWithAnUnknownQuestStateTakeThePlainNotice()
    {
        // No field or own user yet (right after a field change): not "completed", not the start box, not 0x5f4.
        foreach (string function in new[] { "QuestStart", "QuestScroll" })
        {
            var ids = ItemsOfFunction(function);
            if (ids.Count == 0) continue;
            var (c, _, item, sent, boxes, raised) = UseSetup(function, ids[0]);
            new QuestFake { Records = { 1 } }.Wire(c);
            c.QuestStateKnown = () => false;
            c.UseItem(item, true);
            Assert.That((boxes.Count, sent.Count, raised), Is.EqualTo((0, 0, new[] { "notifySlotUse" })), function);
        }
    }

    [Test]
    [GameData]
    public void TheOpenMassiveYesChecksTheShutdownBeforeLookingForTheItem()
    {
        // uimessagebox.cpp:2199: content 0x3b shut down is answered even when the item is already gone from the bag.
        var ids = ItemsOfFunction("OpenMassive");
        if (ids.Count == 0) Assert.Ignore("the data has no OpenMassive item");
        var (c, model, _, sent, _, _) = UseSetup("OpenMassive", ids[0]);
        var notices = new List<string>();
        c.NoticeText += notices.Add;
        c.OpenMassiveWorld = () => new OpenMassiveFacts(true, true, 0, 0, true, 0, 0, 0, 1, FieldReactors.FieldSubSceneId);
        Assert.That(c.ConfirmOpenMassive(123456789012L, "7"), Is.False);
        Assert.That((notices.Single(), sent.Count), Is.EqualTo((model.Tables.Common(0x2f7) ?? "", 0)));
    }
}
