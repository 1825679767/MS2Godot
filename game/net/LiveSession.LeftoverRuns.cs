#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's small-UI-leftover steps (MS2_LIVE_COMBAT_STEP), each through the game's own path:
/// leftover:tombdie:&lt;name&gt; the named own character killed by the GM command, its own tomb waited for (a second client's run, so the
/// other client sees a remote tomb); leftover:tombown:&lt;name&gt; the same, then a right click on the own tomb's body and the popup it
/// opens; leftover:tombremote a right click on another player's standing tomb and the popup it opens;
/// leftover:pickup:&lt;ugc|petname|petgem&gt; a picked-up drop of that item run through the pickup path (the reward toast shows the
/// item's own name and icon); leftover:beautycolor logs the colour the open beauty shop's preview item wears; leftover:beautyguide the guide movie the shop plays and the spread of the pixels under its box;
/// leftover:quickdrag:&lt;world|window&gt;:&lt;skill id, 0 the first skill on a quick slot&gt; a skill dragged from its quick slot by the mouse and dropped on the world (the slot empties)
/// or over a window (the slot keeps it).
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> LeftoverStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("leftover:")) return false;
        var a = step.Split(':');
        switch (a[1])
        {
            case "tombdie":
            case "tombown":
            {
                hud.SubmitChatLine("/kill player " + a[2]);
                await until(() => Tomb != null && GodotObject.IsInstanceValid(Tomb) && Tomb.IsInsideTree(), 60 * 15);
                check($"{step}: the own tomb stands", Tomb != null && GodotObject.IsInstanceValid(Tomb));
                await frames(120);
                if (a[1] == "tombdie") { shot("leftover_tombdie.png"); break; }
                var items = hud.TombRightClickScripted(Tomb);
                await frames(30);
                GD.Print($"live: leftover tombown: popup {(items == null ? "none" : string.Join(",", items))}");
                shot("leftover_tombown.png");
                break;
            }
            case "tombremote":
            {
                await until(() => remote?.StandingTomb() != null, 60 * 240);
                var tomb = remote?.StandingTomb();
                check($"{step}: another player's tomb stands", tomb != null);
                if (tomb == null) break;
                await frames(60);
                var items = hud.TombRightClickScripted(tomb);
                await frames(30);
                GD.Print($"live: leftover tombremote: popup {(items == null ? "none" : string.Join(",", items))}");
                shot("leftover_tombremote.png");
                break;
            }
            case "pickup":
            {
                var p = triggerField?.Packs;
                var tables = p != null ? Ms2.Ui.GameTables.Shared(p, GameOptions.StringLanguage) : null;
                check($"{step}: the tables", tables != null);
                if (tables == null) break;
                int plainId = Enumerable.Range(20000000, 1000000).First(i => tables.Items.Get(i) is { IconPath.Length: > 0, IsPetItem: false, IsScoreItem: false, IsGemItem: false } && !string.IsNullOrEmpty(tables.ItemName(i)));
                uint petId = tables.Pets.Ids.First(i => tables.Items.Get((int)tables.Pets.Find(i).GetItemId()) is { IconPath.Length: > 0 });
                var petItem = tables.Items.Get((int)tables.Pets.Find(petId).GetItemId());
                var record = a[2] switch
                {
                    "ugc" => new EquipItem { Id = plainId, Uid = 3, Rarity = 2, Amount = 1, HasUgc = true, Ugc = new UgcLook { Uid = 5, Flag30 = 1, Url = "item/ms2/01/11400607/48.m2u", ItemName = "My Own Chair" } },
                    "petname" => new EquipItem { Id = petItem.Id, Uid = 4, Rarity = 1, Amount = 1, PetName = "Bibi" },
                    _ => new EquipItem { Id = plainId, Uid = 6, Rarity = 1, Amount = 1, GemType = 11, GemPetId = (int)petId },
                };
                hud.CloseAllDialogsScripted(); await frames(30);      // the first-login guide window covers the toast
                DropPickedByMe(new FieldAddItem { ObjectId = 1, ItemId = record.Id, Amount = 1, Rarity = record.Rarity, Item = record });
                await frames(40);
                GD.Print($"live: leftover pickup {a[2]}: item {record.Id}, table name \"{tables.ItemName(record.Id)}\"");
                shot($"leftover_pickup_{a[2]}.png");
                break;
            }
            case "beautycolor":
                GD.Print($"live: leftover beautycolor: {hud.BeautyEditColorScripted()}");
                shot("leftover_beautycolor.png");
                break;
            case "beautyguide":
                await frames(240);       // the usm opens and decodes its first pictures
                GD.Print($"live: leftover beautyguide: {hud.BeautyGuideVideoScripted()}");
                shot("leftover_beautyguide.png");
                break;
            case "quickdrag":
            {
                bool world = a[2] == "world";
                uint sid = uint.Parse(a[3]);
                if (sid == 0) for (int q = 0; q < 25 && sid == 0; q++) sid = (uint)hud.QuickSlotShownSkill(q);      // a skill already on a slot
                int slot = hud.QuickSlotOfSkill(sid);
                if (slot < 0)
                {
                    hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    int target = hud.QuickSlotEmptyScripted();
                    check($"{step}: an empty slot for the skill", target >= 0);
                    if (target >= 0) { hud.SkillBookDragScripted(sid, target); await until(() => hud.QuickSlotOfSkill(sid) == target, 60 * 5); }
                    slot = hud.QuickSlotOfSkill(sid);
                    if (!world) { await frames(30); }
                    else { for (int e = 0; e < 3 && hud.SkillBookShown; e++) { hud.EscScripted(); await frames(60); } }
                }
                check($"{step}: skill {sid} on quick slot {slot}", slot >= 0);
                if (slot < 0) break;
                hud.CloseAllDialogsScripted(); await frames(20);
                if (!world) { hud.SkillBookOpenScripted(); await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30); }
                var from = hud.QuickSlotPointScripted(slot);
                check($"{step}: the slot's point", from != null);
                if (from is not { } f) break;
                var to = world ? new Vector2(640, 250) : new Vector2(640, 360);
                hud.SendMouseScripted(to, null, false); await frames(4);
                bool overUi = hud.CursorOverUiNow();
                GD.Print($"live: leftover quickdrag {a[2]}: drop point {to}, over a window {overUi}");
                check($"{step}: the drop point is {(world ? "the world" : "a window")}", overUi != world);
                hud.SendMouseScripted(f, null, false); await frames(2);
                hud.SendMouseScripted(f, true, false); await frames(3);
                for (int i = 1; i <= 10; i++) { hud.SendMouseScripted(f + (to - f) * (i / 10f), null, false); await frames(3); }
                shot($"leftover_quickdrag_{a[2]}_held.png");
                hud.SendMouseScripted(to, false, false);
                await frames(60);
                int now = hud.QuickSlotShownSkill(slot);
                GD.Print($"live: leftover quickdrag {a[2]}: slot {slot} showed {sid}, shows {now} after the drop");
                shot($"leftover_quickdrag_{a[2]}.png");
                check($"{step}: the slot {(world ? "is emptied" : "keeps the skill")}", world ? now == 0 : now == (int)sid);
                break;
            }
            default:
                check($"{step}: a known leftover step", false);
                break;
        }
        return true;
    }
}
#endif
