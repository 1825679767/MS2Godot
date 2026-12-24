using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

/// <summary>A mark the player set on a map: its name and its place in the field.</summary>
public sealed record MapPin(string Name, Vec3 At);

/// <summary>
/// The marks a character set on its maps, in one file of the character's folder (<see cref="FileName"/>: one <c>map</c> per map id
/// with a <c>pin</c> per mark). Each change reads the file again first, so two games of one character lose nothing to each other.
/// A file that cannot be read shows no pins; the first new pin puts it aside as <see cref="UnreadName"/>.
/// </summary>
public sealed class MapPins
{
    public const string FileName = "MapPins.xml", UnreadName = "MapPins.unread.xml";
    public const int MaxPerMap = 12, MaxNameLength = 16;
    public const string Full = "This map has all its 12 pins.", NoName = "Enter a name first.", Gone = "This pin is gone.", NotSaved = "The pin could not be saved.",
        NoPlace = "Pins are kept for characters in the game only.";

    readonly ICharacterFolder folder;

    public MapPins(ICharacterFolder folder) => this.folder = folder;

    /// <summary>The marks of a map were changed.</summary>
    public event Action<int> Changed;

    /// <summary>A name as it is kept: without control characters and the angle brackets a tooltip reads as markup, white space at the
    /// ends off, cut to the length; empty when nothing is left. A cut never splits a character of two code units.</summary>
    public static string CleanName(string text)
    {
        var sb = new StringBuilder();
        foreach (var rune in (text ?? "").EnumerateRunes())
            if (!Rune.IsControl(rune) && rune != Rune.ReplacementChar && rune.Value is not ('<' or '>') && (!rune.IsBmp || XmlConvert.IsXmlChar((char)rune.Value))) sb.Append(rune);
        string name = sb.ToString().Trim();
        if (name.Length <= MaxNameLength) return name;
        int end = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return name[..end].TrimEnd();
    }

    /// <summary>The marks of a map in the order they were set.</summary>
    public IReadOnlyList<MapPin> Of(int map)
    {
        var pins = new List<MapPin>();
        if (MapOf(Load(), map) is not { } m) return pins;
        foreach (var e in m.Elements("pin"))
            if (pins.Count < MaxPerMap && Pin(e) is { } p) pins.Add(p);
        return pins;
    }

    /// <summary>A name no mark of these has.</summary>
    public static string FreeName(IReadOnlyList<MapPin> pins)
    {
        for (int i = 1; ; i++)
        {
            string name = "Pin " + i.ToString(CultureInfo.InvariantCulture);
            if (!pins.Any(p => p.Name == name)) return name;
        }
    }

    /// <summary>Sets a mark. Returns why not, null when it stands.</summary>
    public string Add(int map, string name, Vec3 at)
    {
        if (folder == null) return NoPlace;
        if (CleanName(name) is not { Length: > 0 } clean) return NoName;
        if (!Real(at)) return NotSaved;
        var root = Load(out string unread);
        root ??= new XElement("MapPins", new XAttribute("version", 1));
        var m = MapOf(root, map);
        if (m == null) root.Add(m = new XElement("map", new XAttribute("id", map)));
        if (m.Elements("pin").Count(e => Pin(e) != null) >= MaxPerMap) return Full;
        if (unread != null) folder.Write(UnreadName, unread);
        var e = new XElement("pin", new XAttribute("name", clean), new XAttribute("x", Text(at.X)), new XAttribute("y", Text(at.Y)), new XAttribute("z", Text(at.Z)));
        m.Add(e);
        return Store(root, map, Pin(e));
    }

    /// <summary>Gives a mark another name. Returns why not, null when it has it.</summary>
    public string Rename(int map, MapPin pin, string name)
    {
        if (CleanName(name) is not { Length: > 0 } clean) return NoName;
        var root = Load();
        if (Find(root, map, pin) is not { } e) return Gone;
        e.SetAttributeValue("name", clean);
        return Store(root, map, Pin(e));
    }

    /// <summary>Takes a mark off. One that is gone already is no error.</summary>
    public void Remove(int map, MapPin pin)
    {
        var root = Load();
        if (Find(root, map, pin) is not { } e) return;
        var m = e.Parent;
        e.Remove();
        if (!m.HasElements) m.Remove();
        Store(root, map, null);
    }

    XElement Load() => Load(out _);

    /// <summary>The file, null when there is none or it cannot be read; <paramref name="unread"/> is the text that cannot be.</summary>
    XElement Load(out string unread)
    {
        unread = null;
        if (folder?.Read(FileName) is not { Length: > 0 } text) return null;
        try { if (XElement.Parse(text) is { Name.LocalName: "MapPins" } root) return root; }
        catch (XmlException) { }
        unread = text;
        return null;
    }

    /// <summary>Writes the file. Returns why this mark is not in it: the folder itself only warns.</summary>
    string Store(XElement root, int map, MapPin stands)
    {
        folder.Write(FileName, root.ToString());
        Changed?.Invoke(map);
        return stands == null || Of(map).Contains(stands) ? null : NotSaved;
    }

    static XElement MapOf(XElement root, int map) => root?.Elements("map").FirstOrDefault(m => (string)m.Attribute("id") == map.ToString(CultureInfo.InvariantCulture));

    static XElement Find(XElement root, int map, MapPin pin) => MapOf(root, map)?.Elements("pin").FirstOrDefault(e => pin.Equals(Pin(e)));

    static MapPin Pin(XElement e)
    {
        if (CleanName((string)e.Attribute("name")) is not { Length: > 0 } name) return null;
        var at = new Vec3(Number(e, "x"), Number(e, "y"), Number(e, "z"));
        return Real(at) ? new MapPin(name, at) : null;
    }

    static bool Real(Vec3 at) => double.IsFinite(at.X) && double.IsFinite(at.Y) && double.IsFinite(at.Z);
    static string Text(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
    static double Number(XElement e, string name) =>
        double.TryParse((string)e.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
}
