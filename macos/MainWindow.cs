using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PlaylistFlac;

internal sealed class MainWindow : Window
{
    private readonly Preferences preferences = AppState.Load();
    private readonly SpotifyImporter spotify = new();
    private readonly TextBox source = new() { Watermark = "Spotify album or playlist link" };
    private readonly TextBox username = new() { Watermark = "Soulseek username" };
    private readonly TextBox password = new() { Watermark = "Soulseek password", PasswordChar = '●' };
    private readonly TextBox clientId = new() { Watermark = "Spotify client ID (optional)" };
    private readonly TextBox destination = new();
    private readonly TextBox query = new() { Watermark = "Filter by title, artist or album" };
    private readonly ComboBox statusFilter = new() { ItemsSource = new[] { "All statuses", "Ready", "Downloaded", "Failed", "Review versions" }, SelectedIndex = 0 };
    private readonly ComboBox quality = new() { ItemsSource = new[] { "Fast FLAC", "Balanced", "Prefer high resolution" } };
    private readonly ComboBox jobs = new() { ItemsSource = new[] { 8, 20, 32 } };
    private readonly CheckBox autoRetry = new() { Content = "Automatically retry missing tracks" };
    private readonly CheckBox strict = new() { Content = "Strict matching" };
    private readonly TextBlock summary = new() { Text = "No tracklist", FontSize = 20, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock status = new() { Text = "Import a tracklist to begin.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock engineLabel = new();
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100, Height = 5 };
    private readonly TextBox log = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 125 };
    private readonly ListBox queue = new() { SelectionMode = SelectionMode.Multiple };
    private readonly List<Control> idleControls = new();
    private readonly Dictionary<string, TrackDetails> trackDetails = new();
    private readonly Dictionary<string, string> failureReasons = new();
    private readonly DispatcherTimer retryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool retriesArmed, rowsDirty;
    private readonly Button stop = new() { Content = "Stop", IsEnabled = false };
    private CancellationTokenSource operation;
    private Playlist playlist;
    private string folder;
    private Dictionary<string, string> statuses = new();
    private bool closePending;

    private static string EnginePath => Path.Combine(AppState.Root, "engine", "sockseek");

    public MainWindow()
    {
        Title = "FLAC-Downloader";
        Background = Brush.Parse("#10161E");
        queue.Background = Brush.Parse("#19212A");
        Width = 1130;
        Height = 790;
        MinWidth = 800;
        MinHeight = 650;
        username.Text = preferences.Username;
        clientId.Text = preferences.ClientId;
        destination.Text = preferences.OutputDirectory;
        quality.SelectedItem = DownloadTuning.NormalizeQuality(preferences.QualityProfile);
        jobs.SelectedItem = DownloadTuning.NormalizeParallelTracks(preferences.ParallelTracks);
        strict.IsChecked = preferences.StrictMatch;
        autoRetry.IsChecked = preferences.AutoRetryMissing;
        engineLabel.Text = File.Exists(EnginePath) ? "● Native engine ready" : "Engine missing";
        engineLabel.Foreground = File.Exists(EnginePath) ? Brush.Parse("#8DE4B5") : Brushes.Orange;
        destination.LostFocus += (_, _) =>
        {
            if (operation != null) return;
            try { RefreshLibrary(); SaveSettings(); }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        destination.TextChanged += (_, _) => { retriesArmed = false; if (operation == null) stop.IsEnabled = false; };
        autoRetry.IsCheckedChanged += (_, _) => { if (autoRetry.IsChecked != true) { retriesArmed = false; if (operation == null) stop.IsEnabled = false; } };
        queue.ItemTemplate = new FuncDataTemplate<Track>((track, _) => Row(track));
        query.TextChanged += (_, _) => RefreshRows();
        statusFilter.SelectionChanged += (_, _) => RefreshRows();
        stop.Click += (_, _) =>
        {
            retriesArmed = false;
            operation?.Cancel();
            stop.IsEnabled = operation != null;
        };
        retryTimer.Tick += async (_, _) => await RetryWaiting();
        refreshTimer.Tick += (_, _) =>
        {
            if (!rowsDirty) return;
            rowsDirty = false;
            RefreshRows();
        };
        retryTimer.Start();
        refreshTimer.Start();
        Closing += (_, e) =>
        {
            if (operation != null) { e.Cancel = true; closePending = true; operation.Cancel(); }
            else { retryTimer.Stop(); refreshTimer.Stop(); SaveSettings(); spotify.Dispose(); }
        };
        Content = BuildContent();
        if (!string.IsNullOrEmpty(preferences.LastCsv) && File.Exists(preferences.LastCsv))
        {
            try { SetPlaylist(ImportedTracklistCache.Read(ImportsDirectory, preferences.LastCsv, preferences.LastImportedSource, preferences.LastImportedName), false); }
            catch (Exception ex) { status.Text = "Could not restore last import. " + ex.Message; }
        }
    }

    private static string ImportsDirectory => Path.Combine(AppState.StateDirectory, "imports");

    private Control BuildContent()
    {
        var heading = new TextBlock { Text = "FLAC-Downloader", FontSize = 27, FontWeight = FontWeight.Bold };
        var header = new Grid { ColumnDefinitions = new("*,Auto") };
        header.Children.Add(heading);
        Grid.SetColumn(engineLabel, 1);
        engineLabel.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(engineLabel);

        var account = new StackPanel { Spacing = 8, Children = {
            Label("Soulseek account"), username, password,
            Label("Spotify integration"), clientId, Action("Connect Spotify", async () => await Run(async ct => {
                await spotify.ConnectAsync(clientId.Text, ct);
                status.Text = "Spotify connected.";
            })),
            Label("Music destination"), destination, Action("Choose folder…", ChooseFolder),
            Label("Download preferences"), strict, autoRetry, Label("Quality"), quality, Label("Concurrent jobs"), jobs,
            Action("Open collection in Finder", OpenCollection)
        }};
        var sidebar = new Border { Background = Brush.Parse("#19212A"), Padding = new Thickness(16), CornerRadius = new CornerRadius(10),
            Child = new ScrollViewer { Content = account } };
        var import = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 7 };
        import.Children.Add(source);
        AddColumn(import, Action("Load link", () => Run(async ct => SetPlaylist(await spotify.LoadAsync(source.Text, ct)))), 1);
        AddColumn(import, Action("Import CSV", ImportCsv), 2);
        AddColumn(import, Action("Paste tracks", PasteTracks), 3);

        var filter = new Grid { ColumnDefinitions = new("*,180"), ColumnSpacing = 8 };
        filter.Children.Add(query);
        AddColumn(filter, statusFilter, 1);

        var commands = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 7 };
        var start = Action("Download FLAC", () => Download(false, false));
        start.Background = Brush.Parse("#8DE4B5");
        start.Foreground = Brush.Parse("#14231C");
        commands.Children.Add(start);
        commands.Children.Add(Action("Download selected", () => Download(false, true)));
        commands.Children.Add(Action("Retry missing", () => Download(true, false)));
        commands.Children.Add(stop);
        commands.Children.Add(Action("Verify FLAC", Verify));
        commands.Children.Add(Action("Repair preview", RepairPreview));
        commands.Children.Add(Action("Export missing", ExportMissing));
        commands.Children.Add(Action("Diagnostics", Diagnostics));
        commands.Children.Add(Action("Full decode check", FullVerify));
        commands.Children.Add(Action("Album availability", Albums));
        commands.Children.Add(Action("Reveal saved file", Reveal));
        var details = new Button { Content = "Track details" };
        details.Click += async (_, _) =>
        {
            try { await Details(); } catch (Exception ex) { status.Text = ex.Message; }
        };
        commands.Children.Add(details);

        var main = new Grid { RowDefinitions = new("Auto,Auto,Auto,Auto,*,Auto,Auto,Auto,Auto"), RowSpacing = 10 };
        AddRow(main, import, 0);
        AddRow(main, summary, 1);
        AddRow(main, filter, 2);
        AddRow(main, HeaderRow(), 3);
        AddRow(main, queue, 4);
        AddRow(main, commands, 5);
        AddRow(main, progress, 6);
        AddRow(main, status, 7);
        AddRow(main, log, 8);

        var body = new Grid { ColumnDefinitions = new("285,*"), ColumnSpacing = 20 };
        body.Children.Add(sidebar);
        AddColumn(body, main, 1);
        var layout = new Grid { Margin = new Thickness(20), RowDefinitions = new("Auto,*"), RowSpacing = 18 };
        layout.Children.Add(header);
        AddRow(layout, body, 1);
        return layout;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
    private static void AddColumn(Grid grid, Control child, int column) { Grid.SetColumn(child, column); grid.Children.Add(child); }
    private static void AddRow(Grid grid, Control child, int row) { Grid.SetRow(child, row); grid.Children.Add(child); }

    private Button Action(string name, Func<Task> callback)
    {
        var button = new Button { Content = name };
        idleControls.Add(button);
        button.Click += async (_, _) =>
        {
            try { await callback(); }
            catch (Exception ex) { status.Text = ex.Message; AddLog(ex.Message); }
        };
        return button;
    }

    private Grid HeaderRow() => TrackGrid("TITLE", "ARTIST", "ALBUM", "STATUS", Brushes.LightGray);
    private Grid Row(Track track)
    {
        // Avalonia clears a recycled list container's content before reusing it.
        // Its data template is invoked with null during that transition.
        if (track == null) return new Grid();
        string value = statuses.GetValueOrDefault(IndexStore.Key(track), "Ready");
        IBrush color = value == "Downloaded" ? Brush.Parse("#8DE4B5") : value == "Failed" ? Brushes.OrangeRed : Brushes.LightGray;
        return TrackGrid(track.Title, track.Artist, track.Album, value, color);
    }

    private static Grid TrackGrid(string title, string artist, string album, string state, IBrush color)
    {
        var row = new Grid { ColumnDefinitions = new("2*,1.4*,1.4*,115"), ColumnSpacing = 9, Margin = new Thickness(8, 4) };
        foreach (var item in new[] { title, artist, album, state })
        {
            var text = new TextBlock { Text = item, TextTrimming = TextTrimming.CharacterEllipsis };
            int column = row.Children.Count;
            if (column == 3) text.Foreground = color;
            AddColumn(row, text, column);
        }
        return row;
    }

    private async Task ImportCsv()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "Import a tracklist", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("CSV tracklist") { Patterns = new[] { "*.csv" } } }
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path) SetPlaylist(CsvPlaylist.Read(path));
    }

    private async Task PasteTracks()
    {
        var input = new TextBox { Watermark = "Artist - Title (one song per line)", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 260 };
        var dialog = new Window { Title = "Paste tracks", Width = 570, Height = 380, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var apply = new Button { Content = "Import" };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
        apply.Click += (_, _) =>
        {
            try { SetPlaylist(PastedTracklist.Parse(input.Text)); dialog.Close(); }
            catch (Exception ex) { note.Text = ex.Message; }
        };
        dialog.Content = new StackPanel { Margin = new Thickness(18), Spacing = 10, Children = { input, note, apply } };
        await dialog.ShowDialog(this);
    }

    private async Task ChooseFolder()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose music destination", AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not string path) return;
        destination.Text = path;
        RefreshLibrary();
        SaveSettings();
    }

    private void SetPlaylist(Playlist list, bool remember = true)
    {
        if (list.Tracks.Count == 0) throw new FormatException("The imported tracklist is empty.");
        playlist = list;
        retriesArmed = false;
        trackDetails.Clear();
        failureReasons.Clear();
        stop.IsEnabled = operation != null;
        if (remember)
        {
            preferences.LastCsv = File.Exists(list.Source) ? list.Source : ImportedTracklistCache.Save(ImportsDirectory, list);
            preferences.LastImportedName = list.Name;
            preferences.LastImportedSource = list.Source;
        }
        RefreshLibrary();
        SaveSettings();
        status.Text = "Tracklist imported. Review the queue before downloading.";
    }

    private void RefreshLibrary()
    {
        if (playlist == null) return;
        folder = AppState.PlaylistFolder(destination.Text.Trim(), playlist.Name, playlist.Source);
        var snapshot = LibraryStatus.Read(folder, playlist);
        statuses = snapshot.Statuses.ToDictionary(p => p.Key, p => p.Value);
        RefreshRows();
    }

    private void RefreshRows()
    {
        if (playlist == null) return;
        string search = query.Text?.Trim() ?? "";
        string filter = statusFilter.SelectedItem as string;
        var selected = queue.SelectedItems?.OfType<Track>().ToArray() ?? Array.Empty<Track>();
        queue.ItemsSource = playlist.Tracks.Where(t => (filter == "All statuses" || statuses.GetValueOrDefault(IndexStore.Key(t), "Ready") == filter)
            && (search.Length == 0 || $"{t.Title} {t.Artist} {t.Album}".Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var track in selected)
            if (queue.Items.Contains(track) && !queue.SelectedItems.Contains(track))
                queue.SelectedItems.Add(track);
        int done = playlist.Tracks.Count(t => statuses.GetValueOrDefault(IndexStore.Key(t)) == "Downloaded");
        int failed = playlist.Tracks.Count(t => statuses.GetValueOrDefault(IndexStore.Key(t)) == "Failed");
        summary.Text = $"{playlist.Name}   ·   {playlist.Tracks.Count} tracks   ·   {done} saved   ·   {failed} missing";
        progress.Value = 100.0 * (done + failed) / playlist.Tracks.Count;
    }

    private async Task Download(bool retry, bool selected, HashSet<string> due = null)
    {
        if (playlist == null) throw new InvalidOperationException("Import a tracklist first.");
        if (!File.Exists(EnginePath)) throw new FileNotFoundException("Native Sockseek engine is missing.");
        var keys = due ?? (selected ? queue.SelectedItems?.OfType<Track>().Select(IndexStore.Key).ToHashSet() : null);
        if (selected && (keys == null || keys.Count == 0)) throw new InvalidOperationException("Select tracks in the queue first.");
        DownloadEngine.ValidateCredential(username.Text, "Soulseek username");
        DownloadEngine.ValidateCredential(password.Text, "Soulseek password");
        RefreshLibrary();
        SaveSettings();
        failureReasons.Clear();
        // Read Avalonia control values on the UI thread before doing filesystem
        // work in Task.Run. The worker must never access a UI control.
        string outputBase = destination.Text.Trim();
        var imported = playlist;
        string account = username.Text.Trim();
        string secret = password.Text;
        bool strictMatching = strict.IsChecked == true;
        var tuning = new DownloadTuning((int)jobs.SelectedItem, (string)quality.SelectedItem);
        bool completed = false;
        await Run(async ct =>
        {
            folder = await Task.Run(() => CollectionFolders.Organize(outputBase, imported, ct), ct);
            using var engine = new SmartDownloader();
            engine.Log += message => Dispatcher.UIThread.Post(() => AddLog(message));
            engine.Progress += e => Dispatcher.UIThread.Post(() =>
            {
                if (!string.IsNullOrEmpty(e.Status)) status.Text = e.Status;
                if (e.Total > 0) progress.Value = Math.Clamp(e.Percent, 0, 100);
                if (string.IsNullOrEmpty(e.TrackKey) || !statuses.ContainsKey(e.TrackKey)) return;
                if (!trackDetails.TryGetValue(e.TrackKey, out var detail)) trackDetails[e.TrackKey] = detail = new TrackDetails();
                detail.Observe(e);
                string next = e.Status ?? "";
                if (next == "Succeeded" || next == "1") next = "Downloaded";
                else if (next.StartsWith("Failed", StringComparison.Ordinal) || next.StartsWith("PartialSuccess", StringComparison.Ordinal) || next == "2" || next == "5")
                {
                    failureReasons[e.TrackKey] = next;
                    next = "Failed";
                }
                if (next.Length > 0 && next != "None" && next != "0" && statuses[e.TrackKey] != "Downloaded")
                {
                    statuses[e.TrackKey] = next;
                    rowsDirty = true;
                }
            });
            int code = await engine.RunAsync(EnginePath, imported, folder, account, secret, strictMatching, retry, ct,
                keys, tuning, Path.Combine(AppState.StateDirectory, "covers"), Path.Combine(AppState.StateDirectory, "catalog"));
            RefreshLibrary();
            if (code != 0 && code != 1)
            {
                status.Text = code == 130 ? "Stopped. Existing files are preserved." : $"Engine stopped (exit {code}).";
                return;
            }
            var retryList = new RetryList(AppState.StateDirectory, folder, playlist);
            retryList.Update(playlist, statuses, keys ?? playlist.Tracks.Select(IndexStore.Key).ToHashSet(), DateTime.UtcNow, failureReasons);
            var audit = await Task.Run(() => FlacAudit.CheckFolder(folder, ct), ct);
            AddLog($"{audit.ValidHeaders} valid FLAC headers, {audit.InvalidHeaders} invalid.");
            status.Text = $"{(code == 0 ? "Download session complete" : "Some tracks need review or are missing")}. {retryList.Count} waiting to retry.";
            completed = true;
        });
        if (!completed) retriesArmed = false;
        else if (!selected && due == null) retriesArmed = autoRetry.IsChecked == true;
        stop.IsEnabled = retriesArmed;
    }

    private async Task RetryWaiting()
    {
        if (operation != null || !retriesArmed || autoRetry.IsChecked != true || playlist == null) return;
        if (string.IsNullOrWhiteSpace(username.Text) || string.IsNullOrEmpty(password.Text)) return;
        try
        {
            var retryList = new RetryList(AppState.StateDirectory, folder, playlist);
            var due = retryList.Due(DateTime.UtcNow, 8);
            if (due.Count > 0) await Download(true, false, due);
        }
        catch (Exception ex)
        {
            retriesArmed = false;
            stop.IsEnabled = false;
            AddLog("Automatic retry paused. " + ex.Message);
        }
    }

    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (operation != null) return;
        operation = new CancellationTokenSource();
        SetBusy(true);
        try { await action(operation.Token); }
        catch (OperationCanceledException) { status.Text = "Stopped."; }
        catch (Exception ex) { status.Text = ex.Message; AddLog(ex.Message); }
        finally
        {
            operation.Dispose();
            operation = null;
            SetBusy(false);
            if (closePending) Close();
        }
    }

    private void SetBusy(bool busy)
    {
        foreach (var control in idleControls) control.IsEnabled = !busy;
        foreach (var control in new Control[] { source, username, password, clientId, destination, quality, jobs, strict, autoRetry }) control.IsEnabled = !busy;
        stop.IsEnabled = busy || retriesArmed;
    }

    private Task OpenCollection()
    {
        string path = playlist == null ? destination.Text : folder;
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("The music folder does not exist yet.");
        Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { path } });
        return Task.CompletedTask;
    }

    private Task Verify() => Run(async ct =>
    {
        if (playlist == null || !Directory.Exists(folder)) throw new InvalidOperationException("Choose an existing music collection.");
        var result = await Task.Run(() => FlacAudit.CheckFolder(folder, ct), ct);
        status.Text = $"{result.ValidHeaders} valid headers, {result.InvalidHeaders} invalid. Report: {result.ReportPath}";
    });

    private Task RepairPreview() => Run(async ct =>
    {
        if (playlist == null || !Directory.Exists(folder)) throw new InvalidOperationException("Choose an existing music collection.");
        string report = await Task.Run(() => LibraryRepairPreview.Describe(folder, playlist, ct), ct);
        var dialog = new Window { Title = "Library repair preview", Width = 720, Height = 470, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var apply = new Button { Content = "Apply repairs" };
        bool applying = false;
        dialog.Closing += (_, e) => { if (applying) e.Cancel = true; };
        apply.Click += async (_, _) =>
        {
            apply.IsEnabled = false;
            applying = true;
            try
            {
                using var engine = new SmartDownloader();
                await engine.FixLibraryAsync(playlist, folder, Path.Combine(AppState.StateDirectory, "covers"), ct);
                RefreshLibrary();
                applying = false;
                dialog.Close();
                status.Text = "Repairs completed.";
            }
            catch (Exception ex) { applying = false; status.Text = ex.Message; dialog.Close(); }
        };
        dialog.Content = new DockPanel { Margin = new Thickness(14), Children = { apply, new TextBox { Text = report, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap } } };
        DockPanel.SetDock(apply, Dock.Bottom);
        await dialog.ShowDialog(this);
    });

    private async Task ExportMissing()
    {
        if (playlist == null) throw new InvalidOperationException("Import a tracklist first.");
        var missing = MissingTrackExport.Select(playlist, statuses);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = "missing-tracks.csv", DefaultExtension = "csv" });
        if (file?.TryGetLocalPath() is string path) CsvPlaylist.Write(path, missing);
    }

    private async Task FullVerify()
    {
        if (playlist == null || !Directory.Exists(folder)) throw new InvalidOperationException("Choose an existing collection.");
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Select the official FLAC decoder executable", AllowMultiple = false });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string decoder) return;
        await Run(async ct =>
        {
            var result = await Task.Run(() => FlacAudit.CheckFolder(folder, ct, decoder), ct);
            status.Text = $"{result.ValidHeaders} valid, {result.InvalidHeaders} invalid. Report: {result.ReportPath}";
        });
    }

    private Task Albums()
    {
        if (playlist == null) throw new InvalidOperationException("Import a tracklist first.");
        return ShowReport("Album availability", AlbumAvailability.Describe(playlist, statuses));
    }

    private Track SelectedTrack()
    {
        if (playlist == null || queue.SelectedItem is not Track track) throw new InvalidOperationException("Select a track in the queue.");
        return track;
    }

    private Task Details()
    {
        var track = SelectedTrack();
        string key = IndexStore.Key(track);
        string text = trackDetails.GetValueOrDefault(key, new TrackDetails()).Describe(track, statuses.GetValueOrDefault(key, "Ready"), (string)quality.SelectedItem, strict.IsChecked == true);
        if (statuses.GetValueOrDefault(key) == "Downloaded")
        {
            try { text += Environment.NewLine + TrackDetails.DescribeLocalHeader(TrackFileActions.Resolve(folder, playlist, track)); }
            catch (IOException) { }
        }
        return ShowReport("Track details", text);
    }

    private Task Reveal()
    {
        var track = SelectedTrack();
        string path = TrackFileActions.Resolve(folder, playlist, track);
        Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-R", path } });
        return Task.CompletedTask;
    }

    private Task ShowReport(string title, string report)
    {
        var dialog = new Window { Title = title, Width = 620, Height = 440, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        dialog.Content = new TextBox { Text = report, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14) };
        return dialog.ShowDialog(this);
    }

    private Task Diagnostics()
    {
        int total = playlist?.Tracks.Count ?? 0;
        int downloaded = statuses.Values.Count(s => s == "Downloaded");
        int failed = statuses.Values.Count(s => s == "Failed");
        int review = statuses.Values.Count(s => s == "Review versions");
        string report = SafeDiagnostics.Create(total, downloaded, failed, review, File.Exists(EnginePath),
            (int)jobs.SelectedItem, (string)quality.SelectedItem, strict.IsChecked == true, operation != null);
        return ShowReport("Safe diagnostics", report);
    }

    private void AddLog(string message)
    {
        string next = (log.Text ?? "") + message + Environment.NewLine;
        log.Text = next.Length > 60000 ? next[^50000..] : next;
        log.CaretIndex = log.Text.Length;
    }

    private void SaveSettings()
    {
        preferences.Username = username.Text?.Trim() ?? "";
        preferences.ClientId = SpotifyImporter.ClientIdForStorage(clientId.Text);
        preferences.OutputDirectory = destination.Text?.Trim() ?? "";
        preferences.StrictMatch = strict.IsChecked == true;
        preferences.AutoRetryMissing = autoRetry.IsChecked == true;
        preferences.ParallelTracks = jobs.SelectedItem is int count ? count : 20;
        preferences.QualityProfile = quality.SelectedItem as string;
        AppState.Save(preferences);
    }
}
