using System.Globalization;

namespace MollysShoppingList.Game;

/// <summary>
/// Everything the plugin does, one file per day, written straight to disk so a crash can't lose it.
/// Character names are never written, so a log can be shared.
/// </summary>
public sealed class RunLog : IDisposable
{
    private const int DaysKept = 14;
    private readonly object gate = new();
    private StreamWriter? writer;
    private string date = "";

    public string Folder { get; } = Path.Combine(Plugin.Interface.GetPluginConfigDirectory(), "logs");
    public string CurrentFile { get; private set; } = "";

    public void Write(string message)
    {
        Plugin.Log.Information(message);
        lock (gate)
        {
            try
            {
                var now = DateTime.Now;
                if (now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) != date) Open(now);
                writer!.WriteLine($"{now:HH:mm:ss.fff} {message}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                Plugin.Log.Warning(e, "Couldn't write the run log");
            }
        }
    }

    public void Write(Exception e, string message) => Write($"ERROR {message}: {e}");

    private void Open(DateTime now)
    {
        writer?.Dispose();
        Directory.CreateDirectory(Folder);
        foreach (var old in Directory.GetFiles(Folder, "molly-*.log").Where(f => File.GetLastWriteTime(f) < now.AddDays(-DaysKept)))
            File.Delete(old);
        date = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        CurrentFile = Path.Combine(Folder, $"molly-{date}.log");
        writer = new StreamWriter(new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
    }

    public void Dispose()
    {
        lock (gate) writer?.Dispose();
    }
}
