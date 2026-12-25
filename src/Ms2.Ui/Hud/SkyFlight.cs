namespace Ms2.Ui.Hud;

/// <summary>
/// The way the sky fortress takes over the map, with its hunter behind it: forty pixels a second, and every five seconds it goes on or turns
/// by three of its pictures' steps. It turns back before it leaves the map.
/// </summary>
public sealed class SkyFlight
{
    public const double Speed = 40, TurnSeconds = 5, Behind = 200;
    /// <summary>The pictures of a whole turn, and how many of them a turn takes.</summary>
    public const int Frames = 32, TurnFrames = 3;
    const double FrameAngle = 2 * Math.PI / Frames;

    double x, y, left;
    int heading;                       // in picture steps, clockwise from the right
    bool known;
    double width, height;
    uint random = 0x9E3779B9;

    /// <summary>The picture that looks the way it flies.</summary>
    public int Frame => ((Frames - 1 - heading) % Frames + Frames) % Frames;
    public double X => x;
    public double Y => y;

    public void Seed(int seed) => random = (uint)seed * 2654435761u | 1;
    int Next(int n) { random ^= random << 13; random ^= random >> 17; random ^= random << 5; return (int)(random % (uint)n); }

    /// <summary>Another world: it starts from its field again.</summary>
    public void Forget() => known = false;

    public void Start(IReadOnlyList<MapField> flying, int world, double mapWidth, double mapHeight)
    {
        (width, height) = (mapWidth, mapHeight);
        if (flying.Count == 0) { known = false; return; }
        if (!known)
        {
            var first = flying[0];
            foreach (var f in flying) if (f.Type == 1) { first = f; break; }
            (x, y) = (first.X, first.Y);
            (heading, left, known) = (Next(Frames), TurnSeconds, true);
        }
        Put(flying);
    }

    public void Advance(IReadOnlyList<MapField> flying, double dt)
    {
        if (!known) return;
        while (dt > 0)
        {
            double step = Math.Min(dt, left);
            x += Math.Cos(heading * FrameAngle) * Speed * step;
            y += Math.Sin(heading * FrameAngle) * Speed * step;
            dt -= step;
            if ((left -= step) > 0) break;
            left = TurnSeconds;
            Turn();
        }
        Put(flying);
    }

    /// <summary>How near the edge it may come: a turn's way.</summary>
    const double Margin = Speed * TurnSeconds;

    void Turn()
    {
        bool outside = x < Margin || y < Margin || x > width - Margin || y > height - Margin;
        if (!outside) { heading += (Next(3) - 1) * TurnFrames; heading = (heading % Frames + Frames) % Frames; return; }
        // to the side the middle of the map is on
        double cross = Math.Cos(heading * FrameAngle) * (height / 2 - y) - Math.Sin(heading * FrameAngle) * (width / 2 - x);
        heading = ((heading + (cross < 0 ? -TurnFrames : TurnFrames)) % Frames + Frames) % Frames;
    }

    void Put(IReadOnlyList<MapField> flying)
    {
        double dx = Math.Cos(heading * FrameAngle) * Behind, dy = Math.Sin(heading * FrameAngle) * Behind;
        foreach (var f in flying) (f.X, f.Y) = f.Type == 1 ? (x, y) : (x - dx, y - dy);
    }
}
