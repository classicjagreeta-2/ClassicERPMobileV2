using Mobile.Common;
using Xunit;

public class GatewaySidesTests
{
    static readonly string[] Sides = { "production", "lab" };

    static Func<string, Task<ControlRow?>> Rows(string? production, string? lab) => side =>
    {
        var hash = side == "production" ? production : lab;
        return Task.FromResult(hash == null ? null : new ControlRow { SecretHash = hash });
    };

    [Theory]
    [InlineData("aaa", "bbb", "aaa", "production")]
    [InlineData("aaa", "bbb", "bbb", "lab")]        // the same phone in both databases: the secret decides
    [InlineData(null, "bbb", "bbb", "lab")]
    public async Task Renew_goes_to_the_database_that_holds_the_secret(string? production, string? lab, string given, string expected)
    {
        var (side, row, matched) = await GatewaySides.BySecret(Sides, Rows(production, lab), given);
        Assert.True(matched);
        Assert.Equal(expected, side);
        Assert.Equal(given, row!.SecretHash);
    }

    [Fact]
    public async Task Wrong_or_unknown_secret_matches_neither()
    {
        var wrong = await GatewaySides.BySecret(Sides, Rows("aaa", null), "zzz");
        Assert.False(wrong.Matched);
        Assert.NotNull(wrong.Row);
        var unknown = await GatewaySides.BySecret(Sides, Rows(null, null), "zzz");
        Assert.False(unknown.Matched);
        Assert.Null(unknown.Row);
    }

    // row state per database: none, waiting (not yet activated), used (already activated), stopped
    static Func<string, Task<ControlRow?>> Phones(string production, string lab) => side =>
    {
        var state = side == "production" ? production : lab;
        return Task.FromResult(state == "none" ? null : new ControlRow { Active = state != "stopped", SecretHash = state == "used" ? "x" : null });
    };

    [Theory]
    [InlineData("waiting", "none", "production")]
    [InlineData("none", "waiting", "lab")]
    [InlineData("used", "waiting", "lab")]
    [InlineData("waiting", "waiting", "production")]
    [InlineData("stopped", "used", "lab")]
    [InlineData("none", "none", "production")]
    public async Task With_a_shared_key_the_phone_id_picks_the_database(string production, string lab, string expected)
    {
        var (side, _) = await GatewaySides.ByPhone(Sides, Phones(production, lab), DateTime.Today);
        Assert.Equal(expected, side);
    }
}
