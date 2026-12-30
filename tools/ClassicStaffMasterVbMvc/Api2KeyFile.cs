using System.Text.RegularExpressions;

namespace ClassicStaffMasterVbMvc;

// The API 2 key of the connected database, read from that side's API 2 start file (agreed 30-Dec-2026):
//   CLASSICDEV (lab)                -> LAB_Start-API2-DataApi*.cmd
//   VSPLCLIENT / JAGUAR (production) -> PRODUCT_Start-API2-DataApi*.cmd
// The file is looked for in a "Keys" folder next to the program or above it. Only its "set DataApi__ApiKey=" line is read,
// so a copy holding just that line is enough (no database password needs to travel with the program).
public static class Api2KeyFile
{
    public static string? Prefix(SavedDatabase? db)
    {
        bool Is(string name) => db != null && (db.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase) ||
                                               db.Service.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
        if (Is("CLASSICDEV")) return "LAB_";
        if (Is("VSPLCLIENT") || Is("JAGUAR")) return "PRODUCT_";
        return null;
    }

    // Key = null when there is no file or no key in it; Note says which, for the form
    public static (string? Key, string Note) Read(SavedDatabase? db, string? startFolder = null)
    {
        var prefix = Prefix(db);
        if (prefix == null) return (null, "No API 2 start file is set for this database: type the API 2 key.");
        var pattern = prefix + "Start-API2-DataApi*.cmd";
        for (var dir = new DirectoryInfo(startFolder ?? AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var keys = new DirectoryInfo(Path.Combine(dir.FullName, "Keys"));
            if (!keys.Exists) continue;
            var file = keys.GetFiles(pattern).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (file == null) continue;
            try
            {
                var m = Regex.Match(File.ReadAllText(file.FullName), @"^[ \t]*set[ \t]+""?DataApi__ApiKey=([^\r\n""]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                return m.Success ? (m.Groups[1].Value.Trim(), $"API 2 key taken from {file.Name}.")
                                 : (null, $"{file.Name} has no DataApi__ApiKey line: type the API 2 key.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return (null, $"{file.Name} cannot be read: type the API 2 key."); }
        }
        return (null, $"Keys\\{pattern} was not found next to the program: type the API 2 key.");
    }
}
