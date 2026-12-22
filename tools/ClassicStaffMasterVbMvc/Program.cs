using System.Text.Json;

namespace ClassicStaffMasterVbMvc;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

// What is remembered between runs (per Windows user), in its own folder so the first Classic Staff Master keeps its own:
//   %APPDATA%\ClassicStaffMasterVbMvc\settings.json
// The saved databases (name, host, port, service, user) and the one used last. NEVER a password or a key.
public class Settings
{
    public List<SavedDatabase> Databases { get; set; } = new();
    public string? LastDatabase { get; set; }
    // the single database of the first version of this file (before 19-Dec-2026): moved into Databases when read
    public string? Host { get; set; }
    public string? Port { get; set; }
    public string? Service { get; set; }
    public string? User { get; set; }

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClassicStaffMasterVbMvc");
    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { s = new(); }
        SavedDatabase? old = s.Service == null ? null
            : new() { Name = s.Service, Host = s.Host ?? "", Port = int.TryParse(s.Port, out var p) ? p : 1521, Service = s.Service, User = s.User ?? "" };
        s.Databases = SavedDatabases.Normalize(s.Databases, old);
        s.Host = s.Port = s.Service = s.User = null;
        return s;
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
        catch { }   // only a convenience: not remembered = typed again next time
    }
}
