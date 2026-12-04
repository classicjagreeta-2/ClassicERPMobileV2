using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

public class UserGateTests
{
    static ControlRow Mvc() => new() { CtrlId = 5, Loca = "BSP", Unit = "DEWN", SchemaName = "PAY_BOUGHTLEAF2027", Active = true };
    static ControlRow Vb() => new() { CtrlId = 1, Loca = "BTE", Unit = null, MainUnit = "ANAN", SchemaName = "PAY_BATE_NOR2027", Active = true };

    static MasterItem Login() => new()
    {
        ItemKey = "user-login", Op = OpType.Read, SchemaSource = "CLASSICNEW", Table = "USER_JAG",
        Columns = { "USER_ORA", "USER_NAME", "USER_ROLE" }, FilterColumn = "USER_ROLE", FilterValues = { "CL", "SU" }
    };

    static MasterItem Link(bool unit) => new()
    {
        ItemKey = "user-schema-link", Op = OpType.Read, SchemaSource = "CLASSICNEW", Table = "USER_SCHEMA_LINK", UnitFilter = unit,
        Columns = { "LOCA", "UNIT", "USER_ORA", "MODULE_CODE", "MODULE_NAME", "API_ALLOW" }, FilterColumn = "MODULE_CODE", FilterValues = { "GP" }
    };

    [Fact] public void User_check_uses_first_column_role_filter_and_binds()
    {
        var q = UserGate.BuildUserExists(Login(), Mvc(), "AYAN");
        Assert.Equal("SELECT COUNT(*) FROM CLASSICNEW.USER_JAG WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u) AND UPPER(TRIM(USER_ROLE)) IN (UPPER(:f0), UPPER(:f1))", q.Sql);
        Assert.Equal("AYAN", q.Binds["u"]);
        Assert.DoesNotContain("AYAN", q.Sql);
    }

    [Fact] public void User_value_can_never_reach_the_sql_text()
    {
        var q = UserGate.BuildUserExists(Login(), Mvc(), "X' OR '1'='1");
        Assert.DoesNotContain("OR '1'", q.Sql);
        Assert.Equal("X' OR '1'='1", q.Binds["u"]);
    }

    [Fact] public void Access_check_in_mvc_needs_loca_and_unit_of_the_company()
    {
        var q = UserGate.BuildAccess(Link(true), Mvc(), "AYAN");
        Assert.Contains("UPPER(TRIM(USER_ORA)) = UPPER(:u)", q.Sql);
        Assert.Contains("MODULE_CODE", q.Sql);
        Assert.Contains("LOCA = :loca AND UNIT = :unit", q.Sql);
        Assert.Equal("BSP", q.Binds["loca"]); Assert.Equal("DEWN", q.Binds["unit"]);
    }

    [Fact] public void Access_check_without_unit_filter_does_not_look_at_loca()
    {
        var q = UserGate.BuildAccess(Link(false), Mvc(), "AYAN");
        Assert.DoesNotContain(":loca", q.Sql);
    }

    [Fact] public void Access_check_in_vb_filters_by_loca_only_when_the_table_has_it()
    {
        var withLoca = UserGate.BuildAccess(Link(true), Vb(), "AYAN", new HashSet<string> { "LOCA" });
        Assert.Contains("LOCA = :loca", withLoca.Sql);
        Assert.DoesNotContain(":unit", withLoca.Sql);
        var without = UserGate.BuildAccess(Link(true), Vb(), "AYAN", new HashSet<string>());
        Assert.DoesNotContain(":loca", without.Sql);
    }

    [Fact] public void Allow_column_adds_an_in_list_of_binds()
    {
        var l = Link(true); l.Options["AllowColumn"] = "API_ALLOW"; l.Options["AllowValues"] = "1, 35";
        var q = UserGate.BuildAccess(l, Mvc(), "AYAN");
        Assert.Contains("TRIM(TO_CHAR(API_ALLOW)) IN (:a0, :a1)", q.Sql);
        Assert.Equal("1", q.Binds["a0"]); Assert.Equal("35", q.Binds["a1"]);
    }

    [Fact] public void Allow_column_without_values_is_refused()
    {
        var l = Link(true); l.Options["AllowColumn"] = "API_ALLOW";
        Assert.Throws<InvalidOperationException>(() => UserGate.BuildAccess(l, Mvc(), "AYAN"));
    }

    [Fact] public void Illegal_column_name_in_options_is_refused()
    {
        var l = Link(true); l.Options["UserColumn"] = "USER_ORA; DROP TABLE X";
        Assert.Throws<InvalidOperationException>(() => UserGate.BuildAccess(l, Mvc(), "AYAN"));
    }

    [Fact] public void Token_carries_the_checked_user_and_old_tokens_without_it_still_open()
    {
        var s = new ConfigSealer("0123456789abcdef0123456789abcdef", ConfigSealer.Api2Access);
        var cfg = new ClientConfig { CtrlId = 5, AppUser = "AYAN", Exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() };
        Assert.Equal("AYAN", s.Open(s.Seal(cfg)).Config!.AppUser);
        cfg.AppUser = null;
        Assert.Null(s.Open(s.Seal(cfg)).Config!.AppUser);
    }
}
