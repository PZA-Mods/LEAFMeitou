// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Where Kenshi is. LEAF used to take the folder two above its own, which is right in Kenshi\mods\LEAFMeitou and wrong for a Workshop
// subscription (steamapps\workshop\content\233860\<id>): there data\mods.cfg was never found, so no other mod's leaf.json or leaf-flags.json was read.
using System.Runtime.CompilerServices;

namespace PZA.LEAF.Meitou.Cloth;

public static class KenshiFolder
{
    const string App = "233860";

    /// <summary>
    /// Kenshi's folder for LEAF's own folder <paramref name="modFolder"/>, and how it was found: a mod in a "mods" folder sits in Kenshi itself;
    /// anywhere else it is the install Meitou runs (<paramref name="meitou"/>), else the one in the same Steam library. ("", why) when there is none.
    /// </summary>
    public static (string Dir, string How) Find(string modFolder, Func<string?>? meitou = null)
    {
        string own = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modFolder));
        string? parent = Path.GetDirectoryName(own), up = parent is null ? null : Path.GetDirectoryName(parent);
        if (up is not null && string.Equals(Path.GetFileName(parent), "mods", StringComparison.OrdinalIgnoreCase)) return (up, "LEAF is in its mods folder");

        try { if ((meitou ?? FromMeitou)() is { Length: > 0 } root && IsKenshi(root)) return (Path.GetFullPath(root), "from Meitou"); }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException or IOException or UnauthorizedAccessException) { }

        if (WorkshopOf(own) is { } items && Path.GetFullPath(Path.Combine(items, "..", "..", "..", "common", "Kenshi")) is var steam && IsKenshi(steam))
            return (steam, "from the Steam library LEAF is in");
        return ("", "not found from " + own);
    }

    /// <summary>
    /// The folder of Kenshi's Workshop items: the one in <paramref name="kenshi"/>'s Steam library, else the one LEAF itself is in (on macOS Kenshi is a
    /// copy outside Steam's library). Null when there is none.
    /// </summary>
    public static string? Workshop(string kenshi, string modFolder)
    {
        if (kenshi.Length > 0 && Path.GetFullPath(Path.Combine(kenshi, "..", "..", "workshop", "content", App)) is var beside && Directory.Exists(beside)) return beside;
        return modFolder.Length > 0 ? WorkshopOf(Path.TrimEndingDirectorySeparator(Path.GetFullPath(modFolder))) : null;
    }

    static string? WorkshopOf(string own) => Path.GetDirectoryName(own) is { } items && Path.GetFileName(items) == App ? items : null;

    static bool IsKenshi(string root) => File.Exists(Path.Combine(root, "data", "gamedata.base"));

    /// <summary>Meitou's own answer, by the rules it starts with. In a method of its own, so a Meitou without it only costs this one source.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? FromMeitou() => global::Meitou.Content.GameInstall.Locate()?.Root;
}
