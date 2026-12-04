using System.Text.Json;

namespace MobileKeyManager;

// What is remembered between runs. NEVER the database password, a key or a password.
public class AppSettings
{
    public string Host { get; set; } = "103.234.116.64";
    public string Port { get; set; } = "1521";
    public string Service { get; set; } = "CLASSICDEV";
    public string User { get; set; } = "CLASSICNEW";
    public string Api1Address { get; set; } = "";   // printed on the phone setup card, e.g. http://103.234.116.64:90/

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MobileKeyManager");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
        catch { /* settings are a convenience only */ }
    }

    // who did what to which company and when - no key, no password, no connection details
    public static void Audit(string action, long ctrlId, string company, string login)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, "audit.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{Environment.UserName}@{Environment.MachineName}\t{action}\tcontrol={ctrlId}\t{company}\t{login}{Environment.NewLine}");
        }
        catch { }
    }

    // master data setup changes
    public static void AuditConfig(string action, long cfgId, string scope, string key)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(Path.Combine(Dir, "audit.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{Environment.UserName}@{Environment.MachineName}\t{action}\tconfig={cfgId}\t{scope}\t{key}{Environment.NewLine}");
        }
        catch { }
    }

    public static string AuditPath => Path.Combine(Dir, "audit.log");
}

// puts a secret on the clipboard and removes it again after a minute, if nothing else has replaced it
public static class ClipboardGuard
{
    public static void Copy(string text)
    {
        Clipboard.SetText(text);
        var ctx = SynchronizationContext.Current;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(60));
            ctx?.Post(_ => { try { if (Clipboard.ContainsText() && Clipboard.GetText() == text) Clipboard.Clear(); } catch { } }, null);
        });
    }
}
