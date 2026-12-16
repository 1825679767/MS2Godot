using Ms2.Net.Discord;

namespace Ms2Godot;

/// <summary>
/// Game-side entry point for opt-in Discord Rich Presence (<see cref="DiscordPresenceClient"/>).
/// Driven strictly by scene and field transitions (never per frame): zero per-frame work and zero per-frame allocation.
/// Uses the local Discord IPC socket directly (no proprietary SDK), never blocks the main thread, stays off when
/// <see cref="Settings.DiscordAppId"/> is empty, and clears presence cleanly on exit (<see cref="QuitFinalizers"/>).
/// Character name, guild name, and server address are never passed or sent.
/// </summary>
public static class DiscordPresence
{
    static readonly object gate = new();
    static DiscordPresenceClient client;
    static bool configured;
    static bool hasPending;
    static bool pendingIsMenus;
    static int pendingMapId, pendingDungeonRoomId, pendingLevel, pendingPartySize, pendingPartyMax;
    static string pendingMapName, pendingDungeonName, pendingJobName;

    static DiscordPresenceClient Ensure()
    {
        lock (gate)
        {
            client ??= new DiscordPresenceClient(log: EngineCalls.Print);
            return client;
        }
    }

    /// <summary>Applies the current Discord settings (<see cref="Settings"/>) and optional test IPC hook atomically.</summary>
    public static void ApplySettings()
    {
        if (client == null && !Settings.DiscordPresence) return;
        ApplySettingsCore();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void ApplySettingsCore()
    {
        var c = Ensure();
        c.Configure(Settings.DiscordPresence, Settings.DiscordAppId, Settings.DiscordHideMap, TestHooks.Env(Hook.DISCORD_IPC_PATH));
        configured = true;
        if (Settings.DiscordPresence && hasPending) PublishPending(c);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void PublishPending(DiscordPresenceClient c)
    {
        bool menus;
        int mapId, dungeonRoomId, level, partySize, partyMax;
        string mapName, dungeonName, jobName;
        lock (gate)
        {
            if (!hasPending) return;
            menus = pendingIsMenus;
            mapId = pendingMapId;
            mapName = pendingMapName;
            dungeonRoomId = pendingDungeonRoomId;
            dungeonName = pendingDungeonName;
            level = pendingLevel;
            jobName = pendingJobName;
            partySize = pendingPartySize;
            partyMax = pendingPartyMax;
        }
        if (menus)
        {
            c.SetPresence(new DiscordPresenceInput(
                Kind: DiscordPresenceKind.Menus,
                HideMap: Settings.DiscordHideMap,
                LargeImage: Settings.DiscordLargeImage));
            return;
        }
        c.SetPresence(new DiscordPresenceInput(
            Kind: dungeonRoomId > 0 ? DiscordPresenceKind.Dungeon : DiscordPresenceKind.Field,
            MapId: mapId,
            DungeonRoomId: dungeonRoomId,
            MapName: mapName,
            DungeonName: dungeonName,
            Level: level,
            JobName: jobName,
            PartySize: partySize,
            PartyMax: partyMax,
            HideMap: Settings.DiscordHideMap,
            LargeImage: Settings.DiscordLargeImage));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void PublishNow()
    {
        if (!configured) ApplySettingsCore();
        else PublishPending(Ensure());
    }

    /// <summary>Publishes the menu state ("In menus") when entering Launcher, Login, Lobby, or Character Create.</summary>
    public static void SetMenus()
    {
        lock (gate)
        {
            hasPending = true;
            pendingIsMenus = true;
        }
        if (client == null && !Settings.DiscordPresence) return;
        PublishNow();
    }

    /// <summary>
    /// Publishes field or dungeon presence on field entry / field change.
    /// Map name comes from string table 3 (<c>mapName</c>, worldservice_1.cpp:3317), dungeon name from string table 20
    /// (<c>stringFieldEnterance</c>, Rw_DungeonTitle @0x1416fdc80), dungeon room ID from <c>DAT_143ab2884</c>
    /// (scenestategame.cpp:2344), and job name from string table 6 (<c>jobName</c>, uimainplayerinfo.cpp:1406).
    /// </summary>
    public static void SetField(
        int mapId,
        string mapName,
        int dungeonRoomId,
        string dungeonName,
        int level,
        string jobName,
        int partySize,
        int partyMax)
    {
        lock (gate)
        {
            hasPending = true;
            pendingIsMenus = false;
            pendingMapId = mapId;
            pendingMapName = mapName;
            pendingDungeonRoomId = dungeonRoomId;
            pendingDungeonName = dungeonName;
            pendingLevel = level;
            pendingJobName = jobName;
            pendingPartySize = partySize;
            pendingPartyMax = partyMax;
        }
        if (client == null && !Settings.DiscordPresence) return;
        PublishNow();
    }

    /// <summary>Sends a clear activity frame if connected, closes the IPC socket, and joins the worker thread.</summary>
    public static void Shutdown()
    {
        DiscordPresenceClient c;
        lock (gate)
        {
            c = client;
            client = null;
            configured = false;
            hasPending = false;
        }
        c?.Shutdown(1000);
    }
}
