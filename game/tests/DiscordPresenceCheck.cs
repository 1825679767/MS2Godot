using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless end-to-end check for <see cref="DiscordPresence"/> + <see cref="QuitFinalizers"/> against a fake local
/// Discord IPC server pointed to by <see cref="Hook.DISCORD_IPC_PATH"/> (run via a test driver script that starts
/// the fake Unix socket server, launches this scene, and asserts the recorded frames: handshake, menus, field 1,
/// dungeon with party size, hide-map toggle, and clear-on-exit from <see cref="QuitFinalizers._ExitTree"/>).
/// </summary>
public partial class DiscordPresenceCheck : Node
{
    public override async void _Ready()
    {
        var dataDir = Settings.DataDir;
        if (string.IsNullOrEmpty(dataDir))
        {
            GD.PushError("discord check: MS2_DATA is not set");
            GetTree().Quit(2);
            return;
        }

        var packs = PackSet.Shared(dataDir);
        var tables = GameTables.Shared(packs, "en");
        string mapName = tables.MapName(2000001) ?? "";
        string jobName = tables.JobNameOrEmpty(100);
        var room = tables.DungeonRooms.RoomList.FirstOrDefault(r => !string.IsNullOrWhiteSpace(tables.FieldEnteranceName((int)r.Id)));
        if (string.IsNullOrEmpty(mapName) || string.IsNullOrEmpty(jobName) || room == null)
        {
            GD.PushError("discord check: could not resolve map, job, or dungeon room from data");
            GetTree().Quit(3);
            return;
        }
        string dungeonName = tables.FieldEnteranceName((int)room.Id);
        int dungeonMapId = room.FieldIds.Count > 0 ? (int)room.FieldIds[0] : 2000400;
        int partySize = room.MaxUserCount > 1 ? 2 : 1;
        int partyMax = System.Math.Max(partySize, (int)room.GetMaxUserCount((uint)partySize));

        // Verify Settings.DiscordLargeImage is cached (second read and subsequent field changes do no file loads)
        string imgFirst = Settings.DiscordLargeImage;
        int loadsAfterFirst = Settings.DiscordLargeImageLoads;
        string imgSecond = Settings.DiscordLargeImage;
        if (loadsAfterFirst != 1 || Settings.DiscordLargeImageLoads != 1 || imgSecond != imgFirst)
        {
            GD.PushError($"discord check: DiscordLargeImage not cached (loads {loadsAfterFirst} -> {Settings.DiscordLargeImageLoads})");
            GetTree().Quit(4);
            return;
        }

        // 1. Menus
        DiscordPresence.SetMenus();
        await System.Threading.Tasks.Task.Delay(150);

        // 2. Field 1
        DiscordPresence.SetField(2000001, mapName, 0, "", 50, jobName, 0, 0);
        await System.Threading.Tasks.Task.Delay(150);

        // 3. Field 2 (dungeon + party size)
        DiscordPresence.SetField(dungeonMapId, mapName, (int)room.Id, dungeonName, 50, jobName, partySize, partyMax);
        await System.Threading.Tasks.Task.Delay(150);

        // 4. Hide-map sub-toggle
        Settings.DiscordHideMap = true;
        DiscordPresence.ApplySettings();
        await System.Threading.Tasks.Task.Delay(150);

        if (Settings.DiscordLargeImageLoads != 1)
        {
            GD.PushError($"discord check: DiscordLargeImage reloaded across field changes ({Settings.DiscordLargeImageLoads} loads)");
            GetTree().Quit(5);
            return;
        }

        // Verify clearing the cache reloads a changed value from user://settings.cfg when env does not override it
        if (System.Environment.GetEnvironmentVariable("MS2_DISCORD_LARGE_IMAGE") == null)
        {
            var cfg = new ConfigFile();
            cfg.Load(Settings.UserConfig);
            cfg.SetValue("discord", "large_image", "reloaded_logo");
            cfg.Save(Settings.UserConfig);
            if (Settings.DiscordLargeImage != imgFirst || Settings.DiscordLargeImageLoads != 1)
            {
                GD.PushError("discord check: cached value changed before reload");
                GetTree().Quit(6);
                return;
            }
            Settings.ReloadDiscordLargeImage();
            string reloaded = Settings.DiscordLargeImage;
            if (reloaded != "reloaded_logo" || Settings.DiscordLargeImageLoads != 2)
            {
                GD.PushError($"discord check: reload did not pick up updated value ('{reloaded}', loads={Settings.DiscordLargeImageLoads})");
                GetTree().Quit(7);
                return;
            }
            // Restore original value so subsequent runs in the same XDG folder see clean state
            cfg.EraseSectionKey("discord", "large_image");
            cfg.Save(Settings.UserConfig);
            Settings.ReloadDiscordLargeImage();
        }

        GD.Print($"discord check: sent menus, field '{mapName}', dungeon '{dungeonName}' ({partySize}/{partyMax}), hide-map; quitting for clear-on-exit");
        GetTree().Quit(0);
    }
}
