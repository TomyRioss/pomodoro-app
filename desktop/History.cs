using System.Text.Json;

namespace Pomodoro;

/// What happened in one logical day (4am to 4am). Tasks is filled only in archived days: today's list is live.
public class DayRecord
{
    public string Date { get; set; } = "";
    public bool Started { get; set; } // the timer ran today: stopped time counts as paused from then on
    public double WorkedSeconds { get; set; }
    public double PausedSeconds { get; set; }
    public double BreakSeconds { get; set; }
    public List<TaskItem> Tasks { get; set; } = new();

    internal double Total => WorkedSeconds + PausedSeconds + BreakSeconds;
}

/// Past days, in history.json. Written only when a day is archived.
public sealed class History
{
    readonly string path;
    bool loaded;

    public List<DayRecord> Days { get; private set; } = new();
    public string? Error { get; private set; }

    public History(string? file = null)
    {
        path = file ?? Path.Combine(Store.Dir, "history.json");
        Load();
    }

    void Load()
    {
        string bak = path + ".bak";
        try
        {
            try
            {
                Days = File.Exists(path) ? Parse(path) : File.Exists(bak) ? Parse(bak) : new();
                Error = null;
            }
            catch (JsonException)
            {
                try { File.Copy(path, path + ".bad", true); } catch { } // keep corrupt file for recovery
                try { Days = Parse(bak); Error = "History file was damaged. Restored the previous backup."; }
                catch (Exception ex) when (ex is JsonException or FileNotFoundException)
                {
                    Days = new();
                    Error = "History file was damaged and has no usable backup. It was kept as history.json.bad.";
                }
            }
            loaded = true;
        }
        catch (Exception ex) // locked or unreadable, not corrupt: never overwrite it, retry on the next archive
        {
            System.Diagnostics.Debug.WriteLine($"Failed to read history: {ex}");
            Error = "Could not read the history file.";
        }
    }

    static List<DayRecord> Parse(string file) =>
        JsonSerializer.Deserialize<List<DayRecord>>(File.ReadAllText(file)) ?? throw new JsonException("Empty history");

    public DayRecord? Find(string date) => Days.Find(d => d.Date == date);

    /// One record per date. Archiving a date again keeps the fuller record, so a retry never duplicates or shrinks a day.
    public bool Archive(IEnumerable<DayRecord> days)
    {
        if (!loaded) Load();
        if (!loaded) return false;
        var next = Days.ToList();
        foreach (var d in days)
        {
            int i = next.FindIndex(x => x.Date == d.Date);
            if (i < 0) next.Add(d);
            else if (d.Total >= next[i].Total) next[i] = d;
        }
        next.Sort((a, b) => string.CompareOrdinal(a.Date, b.Date));
        if (!Store.Write(path, next)) return false;
        Days = next;
        return true;
    }
}
