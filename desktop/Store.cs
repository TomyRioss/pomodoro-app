using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pomodoro;

/// Data folder and crash-safe JSON writes shared by state.json and history.json.
static class Store
{
    static readonly string DefaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pomodoro");

    /// POMODORO_DATA_DIR overrides the folder (test runs must not touch the real data).
    public static readonly string Dir = Environment.GetEnvironmentVariable("POMODORO_DATA_DIR") is { Length: > 0 } custom
        ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(custom)) : DefaultDir;

    /// Single-instance names are per data folder. The default folder keeps the original names.
    public static readonly string InstanceSuffix = Dir.Equals(DefaultDir, StringComparison.OrdinalIgnoreCase)
        ? "" : "_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Dir.ToUpperInvariant())))[..16];

    public static bool Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                JsonSerializer.Serialize(fs, value);
                fs.Flush(true); // force bytes to disk, else a power cut leaves a file of zeros
            }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true); // atomic, keeps previous save as backup
            else File.Move(tmp, path);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save {path}: {ex}");
            return false;
        }
    }
}
