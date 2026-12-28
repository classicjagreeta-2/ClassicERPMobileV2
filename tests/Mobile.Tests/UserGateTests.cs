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

    [Fact] public void Units_query_reads_units_for_the_user_loca_and_module()
    {
        var q = UserGate.BuildUnits(Link(false), Mvc(), "AYAN");
        Assert.Equal("SELECT DISTINCT TRIM(UNIT) FROM CLASSICNEW.USER_SCHEMA_LINK WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u) AND UPPER(TRIM(MODULE_CODE)) IN (UPPER(:f0)) " +
                     "AND UPPER(TRIM(LOCA)) = UPPER(:loca)", q.Sql);
        Assert.Equal("BSP", q.Binds["loca"]);
        Assert.DoesNotContain(":unit", q.Sql);   // the units are read, not filtered
    }

    [Fact] public void Units_query_without_loca_column_option_does_not_filter_loca()
    {
        var l = Link(false); l.Options["LocaColumn"] = "";
        Assert.DoesNotContain(":loca", UserGate.BuildUnits(l, Mvc(), "AYAN").Sql);
    }

    [Fact] public void Allow_column_adds_an_in_list_of_binds()
    {
        var l = Link(true); l.Options["AllowColumn"] = "API_ALLOW"; l.Options["AllowValues"] = "1, 35";
        var q = UserGate.BuildUnits(l, Mvc(), "AYAN");
        Assert.Contains("TRIM(TO_CHAR(API_ALLOW)) IN (:a0, :a1)", q.Sql);
        Assert.Equal("1", q.Binds["a0"]); Assert.Equal("35", q.Binds["a1"]);
    }

    [Fact] public void Allow_column_without_values_is_refused()
    {
        var l = Link(true); l.Options["AllowColumn"] = "API_ALLOW";
        Assert.Throws<InvalidOperationException>(() => UserGate.BuildUnits(l, Mvc(), "AYAN"));
    }

    [Fact] public void Illegal_column_name_in_options_is_refused()
    {
        var l = Link(true); l.Options["UserColumn"] = "USER_ORA; DROP TABLE X";
        Assert.Throws<InvalidOperationException>(() => UserGate.BuildUnits(l, Mvc(), "AYAN"));
        var u = Link(true); u.Options["UnitColumn"] = "UNIT--";
        Assert.Throws<InvalidOperationException>(() => UserGate.BuildUnits(u, Mvc(), "AYAN"));
    }

    [Fact] public void No_link_rows_means_all_units()
    {
        var (ok, units) = UnitAccess.Decide(Array.Empty<string>(), Mvc());
        Assert.True(ok); Assert.Equal(new[] { "ALL" }, units);
    }

    [Fact] public void Link_rows_give_those_units_and_mvc_unit_must_be_one_of_them()
    {
        var (ok, units) = UnitAccess.Decide(new[] { "dewn ", "BOUG", "DEWN", null }, Mvc());
        Assert.True(ok); Assert.Equal(new[] { "BOUG", "DEWN" }, units);
        Assert.False(UnitAccess.Decide(new[] { "BOUG" }, Mvc()).Allowed);
        Assert.True(UnitAccess.Decide(new[] { "BOUG" }, Vb()).Allowed);   // VB: the list is sealed and returned, not refused here
    }

    static MasterItem PhoneLogin()
    {
        var l = Login(); l.Options["PasswordColumn"] = "USER_PWD"; l.Options["PasswordFormat"] = "Plain";
        return l;
    }

    [Fact] public void Password_query_reads_only_the_password_column_with_role_filter()
    {
        var q = UserGate.BuildPassword(PhoneLogin(), Mvc(), "AYAN");
        Assert.Equal("SELECT ACCESS_STR, USER_ORA FROM CLASSICNEW.USER_JAG WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u) AND UPPER(TRIM(USER_ROLE)) IN (UPPER(:f0), UPPER(:f1))", q.Sql);
        // always ACCESS_STR with the ERP method, whatever OPTIONS say (REMARKS / PASSWORD are never read)
        var remarks = Login(); remarks.Options["PasswordColumn"] = "REMARKS"; remarks.Options["PasswordFormat"] = "Plain";
        Assert.StartsWith("SELECT ACCESS_STR, USER_ORA FROM", UserGate.BuildPassword(remarks, Mvc(), "AYAN").Sql);
        Assert.Equal("ClassicErp", UserGate.PasswordFormat(remarks));
    }

    [Fact] public void Phone_users_query_compares_the_stored_phone_value_as_a_bind()
    {
        var q = UserGate.BuildPhoneUsers(PhoneLogin(), Mvc(), "ABC123");
        Assert.Contains("FROM CLASSICNEW.USER_JAG WHERE INSTR(',' || UPPER(REPLACE(REPLACE(REPLACE(REPLACE(TRIM(PHONE_ID)", q.Sql);
        Assert.Equal("ABC123", q.Binds["ph"]);
    }

    [Fact] public void Every_call_check_needs_user_role_and_this_phone_in_one_query()
    {
        var q = UserGate.BuildStillRegistered(PhoneLogin(), Mvc(), "AMRITA", "ABC123");
        Assert.Equal("SELECT COUNT(*) FROM CLASSICNEW.USER_JAG WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u) AND " +
                     "INSTR(',' || UPPER(REPLACE(REPLACE(REPLACE(REPLACE(TRIM(PHONE_ID), ' ', ''), '-', ''), ':', ''), ';', ',')) || ',', ',' || :ph || ',') > 0 AND " +
                     "UPPER(TRIM(USER_ROLE)) IN (UPPER(:f0), UPPER(:f1))", q.Sql);
        Assert.Equal("AMRITA", q.Binds["u"]); Assert.Equal("ABC123", q.Binds["ph"]);
    }

    [Fact] public void Phone_is_checked_by_machine_only_when_the_option_says_so()
    {
        var l = PhoneLogin();
        Assert.False(UserGate.PhoneByMachine(l));   // not set: one phone per user, as before
        l.Options["PhoneCheck"] = "machine";
        Assert.True(UserGate.PhoneByMachine(l));
        l.Options["PhoneCheck"] = "Other";
        Assert.False(UserGate.PhoneByMachine(l));
    }

    [Fact] public void Phone_check_none_means_no_phone_check_at_the_client()
    {
        var l = PhoneLogin();
        Assert.False(UserGate.PhoneNotChecked(l));
        l.Options["PhoneCheck"] = "none";
        Assert.True(UserGate.PhoneNotChecked(l)); Assert.False(UserGate.PhoneByMachine(l));
    }

    [Fact] public void User_list_is_served_without_password_or_phone_columns()
    {
        var l = PhoneLogin(); l.Options["PasswordColumn"] = "REMARKS"; l.Options["PhoneColumn"] = "MOBILE_NO";
        l.Columns.AddRange(new[] { "ACCESS_STR", "USER_PWD", "remarks", "PHONE_ID", "MOBILE_NO" });
        l.Aliases["PIN"] = "ACCESS_STR"; l.Aliases["NAME"] = "USER_NAME";
        Assert.False(UserGate.IsHiddenMaster(l));
        var sent = UserGate.ForPhone(l);
        Assert.Equal(new[] { "USER_ORA", "USER_NAME", "USER_ROLE" }, sent.Columns);
        Assert.Equal(new[] { "NAME" }, sent.Aliases.Keys);
        Assert.Equal("USER_ROLE", sent.FilterColumn);
        Assert.Contains("ACCESS_STR", l.Columns);   // the server's own item is not changed
        Assert.Contains(PlanBuilder.Build(new[] { l }), p => p.key == "user-login");
    }

    [Fact] public void User_list_with_only_secret_columns_is_not_served()
    {
        var l = PhoneLogin(); l.Columns.Clear(); l.Columns.AddRange(new[] { "ACCESS_STR", "PHONE_ID" });
        Assert.True(UserGate.IsHiddenMaster(l));
        Assert.DoesNotContain(PlanBuilder.Build(new[] { l }), p => p.key == "user-login");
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
