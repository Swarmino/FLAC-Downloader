using System.Text.Json;

namespace PlaylistFlac;

internal sealed class Preferences
{
    public string Username { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string OutputDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "FLAC-Downloader");
    public string LastCsv { get; set; }
    public string LastImportedSource { get; set; }
    public string LastImportedName { get; set; }
    public bool AutoRetryMissing { get; set; } = true;
    public bool StrictMatch { get; set; } = true;
    public int ParallelTracks { get; set; } = 20;
    public string QualityProfile { get; set; } = "Balanced";
}

internal static class AppState
{
    public static string Root => AppContext.BaseDirectory;
    public static string StateDirectory { get; } = Path.GetFullPath(Environment.GetEnvironmentVariable("FLAC_DOWNLOADER_STATE") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "FLAC-Downloader"));

    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(StateDirectory, "settings.json"))) ?? new(); }
        catch (IOException) { return new(); }
        catch (JsonException) { return new(); }
    }

    public static void Save(Preferences settings)
    {
        Directory.CreateDirectory(StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        IndexStore.AtomicWrite(Path.Combine(StateDirectory, "settings.json"), JsonSerializer.Serialize(settings));
    }

    public static string PlaylistFolder(string root, string name, string source) => CollectionFolders.Resolve(root, name, source);
}
