namespace PlaylistFlac;

internal static class CrashLog
{
    internal static void Record(Exception exception)
    {
        try
        {
            // Record exception types and managed frames, without messages, local paths,
            // credential values, search queries, or playlist contents.
            var text = new System.Text.StringBuilder();
            text.AppendLine(DateTime.UtcNow.ToString("O"));
            text.AppendLine($"Version: {typeof(CrashLog).Assembly.GetName().Version}");
            for (var cause = exception; cause != null; cause = cause.InnerException)
            {
                text.AppendLine(cause.GetType().FullName);
                var trace = new System.Diagnostics.StackTrace(cause, false);
                foreach (var frame in trace.GetFrames())
                {
                    var method = frame.GetMethod();
                    if (method != null) text.AppendLine($"  at {method.DeclaringType?.FullName}.{method.Name}");
                }
            }
            Directory.CreateDirectory(AppState.StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            IndexStore.AtomicWrite(Path.Combine(AppState.StateDirectory, "crash.log"), text.ToString());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
