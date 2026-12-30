using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using System.Diagnostics;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PlaylistFlac;

internal static class QueueRegression
{
    internal static void Run(string root, string cachedCsv, Playlist playlist)
    {
        AppState.Save(new Preferences
        {
            LastCsv = cachedCsv,
            LastImportedSource = playlist.Source,
            LastImportedName = playlist.Name,
            OutputDirectory = Path.Combine(root, "ui-music"),
            Username = "synthetic-user"
        });
        AppBuilder.Configure<MacApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var queue = window.GetVisualDescendants().OfType<ListBox>().Single();
            var query = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Watermark == "Filter by title, artist or album");

            // A realized virtualizing list container clears Content to null before
            // recycling it. Rendering null used to crash from the item template.
            if (queue.ItemTemplate.Build(null) == null) throw new Exception("Null queue rows must render safely.");

            if (queue.ItemCount != 2) throw new Exception("The fixture queue did not restore.");
            queue.SelectedIndex = 0;
            query.Text = "Another";
            Dispatcher.UIThread.RunJobs();
            if (queue.ItemCount != 1) throw new Exception("Filtering failed.");
            query.Text = "";
            Dispatcher.UIThread.RunJobs();
            if (queue.ItemCount != 2) throw new Exception("Clearing the filter failed.");
            query.Text = "no matches";
            Dispatcher.UIThread.RunJobs();
            if (queue.ItemCount != 0) throw new Exception("Empty filtering failed.");
            query.Text = "";
            Dispatcher.UIThread.RunJobs();
            if (queue.ItemCount != 2) throw new Exception("Restoring the queue failed.");
            Console.WriteLine("PASS: queue recycling, selection, filtering and empty results.");
            CheckDownloadStart(window, queue);
        }
        finally { window.Close(); }
    }

    private static void CheckDownloadStart(MainWindow window, ListBox queue)
    {
        // Use a test-only engine in the test build directory. A non-success exit
        // avoids all subsequent network-based lookup stages.
        string engineDirectory = Path.Combine(AppState.Root, "engine");
        Directory.CreateDirectory(engineDirectory);
        string executable = Path.Combine(engineDirectory, "sockseek");
        using (var file = new FileStream(executable, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(file))
            writer.Write("#!/bin/bash\necho 'offline queue regression engine'\nexit 2\n");
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var password = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Watermark == "Soulseek password");
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Download FLAC"));
            password.Text = "synthetic-password";
            queue.SelectedIndex = 0;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timeout = Stopwatch.StartNew();
            while (timeout.Elapsed < TimeSpan.FromSeconds(10))
            {
                Dispatcher.UIThread.RunJobs();
                if (window.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == "Engine stopped (exit 2)."))
                {
                    if (!window.GetVisualDescendants().OfType<TextBox>().Any(b => b.Text?.Contains("offline queue regression engine") == true))
                        throw new Exception("Mock engine output was not received.");
                    Console.WriteLine("PASS: download-start queue refresh and UI-thread isolation.");
                    return;
                }
                Thread.Sleep(10);
            }
            throw new Exception("Download did not reach the mocked engine.");
        }
        finally { File.Delete(executable); }
    }
}
