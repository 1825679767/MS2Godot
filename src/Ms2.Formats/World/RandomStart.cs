namespace Ms2.Formats.World;

/// <summary>
/// The late start of a placed prop with a "RandomStartDelay" (property 0x8e10aea5, whole seconds). As the field adds the entity it is made
/// static and gets an expiry of the server's clock plus rand() % delay (worldservice_1.cpp:10416-10424); at the first tick on or past the
/// expiry it is made dynamic again and every controller under it starts from time 0 (WorldService::ExpireTimedEntities @0x141bda780). Until
/// then it holds the pose of its one update, long past a clamped controller's end: in the data that is alpha 0 with no particle alive, so
/// the prop is not seen (RandomStartTests).
/// </summary>
public static class RandomStart
{
    /// <summary>The seconds from <paramref name="now"/> to the start. The server's clock counts whole seconds
    /// (CMainSystem::GetServerTime), so every start falls on a full second, and a roll of 0 starts at once.</summary>
    public static double Wait(int range, int roll, double now) =>
        range <= 0 ? 0 : Math.Max(0, Math.Floor(now) + roll % range - now);
}
