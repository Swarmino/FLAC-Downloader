namespace PlaylistFlac;

internal static class SmokeTest
{
    public static int Main()
    {
        string root = Path.Combine("/private/tmp", "flac-mac-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("FLAC_DOWNLOADER_STATE", Path.Combine(root, "unused", "..", "state"));
        try
        {
            var playlist = PastedTracklist.Parse("Synthetic Artist - Synthetic Title\nAnother Artist - Another Title");
            string cache = ImportedTracklistCache.Save(Path.Combine(root, "imports"), playlist);
            var restored = ImportedTracklistCache.Read(Path.Combine(root, "imports"), cache, playlist.Source, playlist.Name);
            if (restored.Tracks.Count != 2 || restored.Name != playlist.Name) throw new Exception("Import roundtrip failed.");
            string folder = Path.Combine(root, "music");
            Directory.CreateDirectory(folder);
            var snapshot = LibraryStatus.Read(folder, restored);
            if (snapshot.Total != 2 || snapshot.Ready != 2) throw new Exception("Library state failed.");
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            if (json.DeserializeObject("{\"items\":[1]}") is not Dictionary<string, object> obj || obj["items"] is not object[]) throw new Exception("JSON shape failed.");
            string fixture = Path.Combine(folder, "Synthetic Title.flac");
            File.WriteAllBytes(fixture, new byte[] { 0x66, 0x4c, 0x61, 0x43 });
            LibraryLayout.Prepare(folder, CancellationToken.None);
            var item = new SavedTrack { Track = restored.Tracks[0], Path = fixture, State = 1 };
            IndexStore.Save(folder, new Dictionary<string, SavedTrack> { [IndexStore.Key(item.Track)] = item }, restored);
            if (LibraryStatus.Read(folder, restored).Completed != 1) throw new Exception("Saved index roundtrip failed.");
            if (!File.ReadAllText(LibraryLayout.PathFor(folder, "_index.csv")).Contains("./Synthetic Title.flac")) throw new Exception("Relative index paths failed.");
            CheckEngine(root, cache);
            CheckLoginFailure(root, cache);
            foreach (var test in new (string Name, Action Run)[] {
                ("Import", ImportTests.Run), ("Public album", PublicAlbumTests.Run), ("Search names", SearchNameTests.Run),
                ("Recording identity", RecordingIdentityTests.Run), ("Transfer telemetry", TransferTelemetryTests.Run),
                ("Retry list", RetryListTests.Run), ("Album availability", AlbumAvailabilityTests.Run), ("Missing export", MissingTrackExportTests.Run)
            })
            {
                test.Run();
                Console.WriteLine("PASS: " + test.Name);
            }
            QueueRegression.Run(root, cache, playlist);
            Console.WriteLine("PASS: macOS import, local library and mocked process integration.");
            return 0;
        }
        finally { Directory.Delete(root, true); }
    }

    private static void CheckEngine(string root, string cache)
    {
        string executable = Path.Combine(root, "mock engine");
        string output = Path.Combine(root, "music folder");
        string state = Path.Combine(root, "engine state");
        string index = Path.Combine(root, "index.csv");
        string m3u = Path.Combine(root, "playlist.m3u8");
        File.WriteAllText(executable, """
            #!/bin/bash
            set -eu
            config="$2"
            [ "$(stat -f %Lp "$config")" = 600 ]
            [ -f "$4" ]
            [ "$(stat -f %Lp "$(dirname "$config")")" = 700 ]
            echo '{"type":"track_list","data":{"total":2,"existing":0,"notFound":0}}'
            echo 'mock engine passed'
            """);
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var engine = new DownloadEngine(state, 0);
        int count = 0;
        engine.Progress += e => count = e.Total;
        int result = engine.RunWithIndexAsync(executable, cache, output, "synthetic-user", "synthetic-password", true, index, m3u,
            CancellationToken.None).GetAwaiter().GetResult();
        if (result != 0 || count != 2) throw new Exception("Mock engine process or progress failed: " + result);
        if (Directory.EnumerateFiles(state, "session.conf", SearchOption.AllDirectories).Any()) throw new Exception("Temporary credentials were retained.");
    }

    private static void CheckLoginFailure(string root, string cache)
    {
        string executable = Path.Combine(root, "login failure engine");
        string state = Path.Combine(root, "login failure state");
        string output = Path.Combine(root, "login failure output");
        File.WriteAllText(executable, """
            #!/bin/bash
            echo '[error] [soulseek] Initial Soulseek login failed. Reconnection will be attempted automatically in the background.' >&2
            exec sleep 30
            """);
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var engine = new DownloadEngine(state, 0);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        bool reported = false;
        try
        {
            engine.RunWithIndexAsync(executable, cache, output, "synthetic-user", "synthetic-password", true,
                Path.Combine(root, "login-index.csv"), Path.Combine(root, "login-playlist.m3u8"), timeout.Token).GetAwaiter().GetResult();
        }
        catch (IOException ex)
        {
            reported = ex.Message.Contains("Soulseek could not sign in", StringComparison.Ordinal);
        }
        if (!reported || clock.Elapsed >= TimeSpan.FromSeconds(8))
            throw new Exception("Initial login failures must stop the reconnect loop and report the sign-in problem.");
        if (Directory.EnumerateFiles(state, "session.conf", SearchOption.AllDirectories).Any())
            throw new Exception("Temporary credentials were retained after login failure.");
        Console.WriteLine("PASS: initial login failure stops automatic reconnect and removes credentials.");
    }
}
