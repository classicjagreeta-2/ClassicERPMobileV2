using System.Security.Cryptography;
using System.Text;

namespace Mobile.Common;

// One API 1 serving two databases (30-Dec-2026): the production one (Gateway__ConnectionString) and, optionally, the lab one
// (Gateway__Lab__ConnectionString). The choice is automatic:
//   activate  by the app's API key: a Gateway__Lab__ApkKeys key = lab, a Gateway__ApkKeys key = production.
//             A key that is in BOTH lists (both apps built with it) cannot tell them apart: then by the Phone ID (ByPhone)
//   renew     the app sends no API key there, so by the phone's secret: the database whose row for this phone holds it
public static class GatewaySides
{
    // The database to activate this phone in, when the app's key allows more than one. Best first: the phone is waiting to be activated
    // there; else it has a usable row there; else any row. Equal = the earlier side (production). A database error is not caught.
    public static async Task<(T Side, ControlRow? Row)> ByPhone<T>(IReadOnlyList<T> sides, Func<T, Task<ControlRow?>> find, DateTime today)
    {
        var best = sides[0]; ControlRow? bestRow = null; var bestRank = 0;
        foreach (var side in sides)
        {
            var row = await find(side);
            var rank = row == null ? 0 : !row.Active || !row.IsCurrent(today) ? 1 : row.SecretHash != null ? 2 : 3;
            if (rank > bestRank) { best = side; bestRow = row; bestRank = rank; }
            if (bestRank == 3) break;
        }
        return (best, bestRow);
    }

    // Looks up the sides in order and stops at the first whose row holds this secret. When none does, Row is the first row found
    // (for the log: "wrong secret" rather than "not activated"). A database error is not caught: "cannot tell" must not read as "not activated".
    public static async Task<(T Side, ControlRow? Row, bool Matched)> BySecret<T>(IReadOnlyList<T> sides, Func<T, Task<ControlRow?>> find, string secretHash)
    {
        ControlRow? first = null;
        var given = Encoding.UTF8.GetBytes(secretHash);
        foreach (var side in sides)
        {
            var row = await find(side);
            if (row?.SecretHash is { } h && CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(h))) return (side, row, true);
            first ??= row;
        }
        return (sides[0], first, false);
    }
}
