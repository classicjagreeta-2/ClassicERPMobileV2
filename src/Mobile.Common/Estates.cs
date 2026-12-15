using System.Text.RegularExpressions;

namespace Mobile.Common;

// One phone for several estates of the SAME company schema (VB only; decided for Dewan, 15-Dec-2026: all 42 divisions).
// Item OPTIONS  Locas=DEWAN,LABAC,BURTOLL : the item is read for all these LOCAs instead of only the phone's own one.
//   * It counts only when the phone's own LOCA is in the list, so it is safe on a default row shared by several companies.
//   * It never applies to the machine / user checks: those items do not carry the option.
// Attendance is then saved under the LOCA of its division, never blindly under the phone's LOCA (DivisionLocas below).
public static class Estates
{
    public const string Option = "Locas";
    static readonly Regex Loca = new("^[A-Za-z0-9_-]{1,10}$", RegexOptions.Compiled);

    public static List<string> Parse(string? value) =>
        (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.ToUpperInvariant()).Distinct().ToList();

    public static bool IsValid(string loca) => Loca.IsMatch(loca);

    // the LOCAs this item covers for this phone, its own first; empty = only its own (no option, MVC, filter off, or another company's list)
    public static List<string> Of(MasterItem m, ControlRow c)
    {
        var none = new List<string>();
        if (!m.UnitFilter || c.Mode != AppMode.VB || string.IsNullOrWhiteSpace(c.Loca)) return none;
        var list = Parse(m.Opt(Option, ""));
        if (list.Count == 0) return none;
        if (list.FirstOrDefault(x => !IsValid(x)) is { } bad) throw new InvalidOperationException($"{m.ItemKey}: {Option} has a wrong LOCA '{bad}'");
        var own = c.Loca.Trim();
        if (!list.Contains(own, StringComparer.OrdinalIgnoreCase)) return none;
        list.RemoveAll(x => x.Equals(own, StringComparison.OrdinalIgnoreCase));
        if (list.Count == 0) return none;
        list.Insert(0, own);
        return list;
    }
}

// Which LOCA a division belongs to. The key is code + type (W / S): a code alone can exist in two estates (Dewan: B501 is DEWAN for
// workers and LABAC for staff).
public class DivisionLocas
{
    readonly List<(string Code, string Ptype, string Loca)> _rows;
    public DivisionLocas(IEnumerable<(string? Code, string? Ptype, string? Loca)> rows) =>
        _rows = rows.Select(r => (N(r.Code), N(r.Ptype), (r.Loca ?? "").Trim())).Where(r => r.Item1 != "" && r.Item3 != "").ToList();

    static string N(string? s) => (s ?? "").Trim().ToUpperInvariant();

    // LOCA of one attendance row, or the reason it cannot be decided (the row is then refused, never saved under a guessed estate)
    public (string? Loca, string? Error) Find(string? division, string? ptype)
    {
        var code = N(division); var type = N(ptype);
        if (code == "") return (null, "division: required (this phone covers more than one estate).");
        var hits = _rows.Where(r => r.Code == code && (type == "" || r.Ptype == type)).Select(r => r.Loca).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return hits.Count switch
        {
            1 => (hits[0], null),
            0 => (null, $"division: {code}{(type == "" ? "" : " / " + type)} is not in the Division master."),
            _ => (null, type == "" ? $"ptype: required, division {code} exists in more than one estate." : $"division: {code} / {type} exists in more than one estate.")
        };
    }
}
