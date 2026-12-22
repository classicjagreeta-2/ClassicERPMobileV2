using System.Text.Json.Nodes;
using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

// Phone activation and login (agreed 08-Dec-2026, docs\Mobile-Activation-API-Changes.docx Step 10)
public class PhoneLoginTests
{
    const string Key = "0123456789abcdef0123456789abcdef";

    [Fact] public void Phone_id_written_differently_gives_the_same_key_and_hmac()
    {
        Assert.Equal("F2FF51F2157F814D", PhoneIds.Key("f2ff 51f2-157f:814d"));
        Assert.Equal(PhoneIds.Hmac("F2FF 51F2 157F 814D", Key), PhoneIds.Hmac("f2ff51f2157f814d", Key));
    }

    // the same value Oracle gives with DBMS_CRYPTO.MAC(..., HMAC_SH256, ...) in sql\15_client_phone_login.sql
    [Fact] public void Phone_id_hmac_fixed_test_vector() =>
        Assert.Equal("76E944EEF89AE0A40D50134A6954A0C991916872ED15434887E2E51AD12094FE", PhoneIds.Hmac("F2FF51F2157F814D", Key));

    [Fact] public void Phone_id_key_must_be_long_enough() =>
        Assert.Throws<InvalidOperationException>(() => PhoneIds.Hmac("F2FF51F2157F814D", "short"));

    [Fact] public void Plain_phone_format_stores_the_normalised_id() =>
        Assert.Equal("F2FF51F2157F814D", PhoneIds.Stored("f2ff 51f2 157f 814d", "Plain", ""));

    [Fact] public void Password_formats()
    {
        Assert.True(PasswordCheck.Verify("Plain", "Secret1", "Secret1 "));
        Assert.False(PasswordCheck.Verify("Plain", "secret1", "Secret1"));
        Assert.True(PasswordCheck.Verify("PlainIgnoreCase", "secret1", "SECRET1"));
        Assert.True(PasswordCheck.Verify("Sha256Hex", "abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
        Assert.True(PasswordCheck.Verify("Pbkdf2", "abc", Hashing.HashPassword("abc")));
        Assert.False(PasswordCheck.Verify("Plain", "", ""));
        Assert.False(PasswordCheck.Verify("Plain", "x", null));
        Assert.Throws<InvalidOperationException>(() => PasswordCheck.Verify("Rot13", "x", "x"));
    }

    [Fact] public void Apk_keys_one_per_release_and_withdrawn_key_is_refused()
    {
        var keys = ApkKeys.Parse("2.1.0=aaaaaaaaaaaaaaaaaaaa; 2.2.0=bbbbbbbbbbbbbbbbbbbb; bad=short");
        Assert.Equal(2, keys.Count);
        Assert.Equal("2.2.0", ApkKeys.Match(keys, "bbbbbbbbbbbbbbbbbbbb"));
        Assert.Null(ApkKeys.Match(keys, "cccccccccccccccccccc"));
        Assert.Null(ApkKeys.Match(keys, ""));
        Assert.Null(ApkKeys.Match(ApkKeys.Parse("2.2.0=bbbbbbbbbbbbbbbbbbbb"), "aaaaaaaaaaaaaaaaaaaa"));
    }

    static readonly DateTime Mobile = new(2026, 12, 7, 18, 30, 0);

    [Theory]
    [InlineData(2, true)]    // 02-Dec-2026: 5 days back, allowed
    [InlineData(7, true)]    // the mobile date itself
    [InlineData(1, false)]   // 6 days back
    [InlineData(8, false)]   // after the mobile date
    public void Date_rule_five_days_back(int day, bool ok) =>
        Assert.Equal(ok, TransactionDateRule.Check(new DateTime(2026, 12, day), Mobile, 5) == null);

    [Fact] public void Date_rule_boundary_is_by_date_not_time()
    {
        var justAfterMidnight = new DateTime(2026, 12, 7, 0, 0, 1);
        Assert.Null(TransactionDateRule.Check(new DateTime(2026, 12, 2, 23, 59, 0), justAfterMidnight, 5));
        Assert.Contains("02-Dec-2026 and 07-Dec-2026", TransactionDateRule.Check(new DateTime(2026, 12, 1), justAfterMidnight, 5));
    }

    [Fact] public void Phone_clock_ahead_of_server_is_refused()
    {
        var server = new DateTime(2026, 12, 7, 18, 0, 0);
        Assert.Null(TransactionDateRule.ClockAhead(server.AddMinutes(9), server));
        Assert.NotNull(TransactionDateRule.ClockAhead(server.AddMinutes(11), server));
    }

    static JsonObject Row(string? uEntdt = "2026-12-07T18:30:00", string transdate = "2026-12-05")
    {
        var o = new JsonObject { ["rectype"] = "A", ["transdate"] = transdate, ["ecode"] = "E1", ["app_record_id"] = "R1" };
        if (uEntdt != null) o["u_entdt"] = uEntdt;
        return o;
    }

    [Fact] public void Import_eye_keeps_the_time_of_u_entdt()
    {
        Assert.Empty(ImportEyeParser.Parse(Row(), out var v));
        Assert.Equal(Mobile, v["U_ENTDT"]);
        Assert.Contains("u_entdt: use yyyy-MM-ddTHH:mm:ss.", ImportEyeParser.Parse(Row("07-12-2026"), out _));
    }

    [Fact] public void Import_eye_u_entdt_required_only_for_phone_login()
    {
        Assert.Empty(ImportEyeParser.Parse(Row(null), out _));
        Assert.Contains("u_entdt: required.", ImportEyeParser.Parse(Row(null), out _, requireEntryTime: true));
    }

    [Fact] public void Import_eye_refuses_phone_id_and_app_user_sent_by_the_phone()
    {
        var o = Row(); o["phone_id"] = "X"; o["app_user"] = "Y";
        var errs = ImportEyeParser.Parse(o, out _);
        Assert.Contains("phone_id: unknown field.", errs);
        Assert.Contains("app_user: unknown field.", errs);
    }

    [Fact] public void Import_eye_date_rule_uses_u_entdt_and_skips_rows_without_it()
    {
        var server = new DateTime(2026, 12, 7, 19, 0, 0);
        ImportEyeParser.Parse(Row(transdate: "2026-12-01"), out var bad);
        Assert.Single(ImportEyeParser.DateRule(bad, 5, server));
        ImportEyeParser.Parse(Row(transdate: "2026-12-02"), out var good);
        Assert.Empty(ImportEyeParser.DateRule(good, 5, server));
        ImportEyeParser.Parse(Row(null, "2020-01-01"), out var old);
        Assert.Empty(ImportEyeParser.DateRule(old, 5, server));   // older APK: no u_entdt, not checked
        Assert.Empty(ImportEyeParser.DateRule(bad, -1, server));  // rule switched off
    }

    [Fact] public void Token_carries_phone_machine_and_units()
    {
        var s = new ConfigSealer(Key, ConfigSealer.Api2Access);
        var cfg = new ClientConfig { CtrlId = 41, PhoneId = "F2FF51F2157F814D", AppUser = "AMRITA", MachineCode = "MOB001", Units = new() { "ALL" },
            Exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() };
        var back = s.Open(s.Seal(cfg)).Config!;
        Assert.Equal("F2FF51F2157F814D", back.PhoneId);
        Assert.Equal("MOB001", back.MachineCode);
        Assert.Equal(new[] { "ALL" }, back.Units);
    }

    [Fact] public void Secret_vault_opens_only_with_the_same_key()
    {
        var secret = DeviceRepository.NewSecret();
        var enc = SecretVault.Seal(Key, secret);
        Assert.StartsWith("s1.", enc);
        Assert.True(enc.Length <= 200);   // MOBILE_CONTROL.SECRET_ENC VARCHAR2(200)
        Assert.Equal(secret, SecretVault.Open(Key, enc));
        Assert.Null(SecretVault.Open("another-key-another-key-another-key", enc));
        Assert.Null(SecretVault.Open(Key, enc[..^2] + "AA"));
        Assert.Null(SecretVault.Open(Key, null));
    }

    [Fact] public void User_jag_phone_statements_use_binds_and_checked_names()
    {
        var set = UserJagPhone.SetPhone("CLASSICNEW", "PHONE_ID", "AMRITA", "ABC");
        Assert.Equal("UPDATE CLASSICNEW.USER_JAG SET PHONE_ID = :ph WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u)", set.Sql);
        Assert.Equal("ABC", set.Binds["ph"]); Assert.Equal("AMRITA", set.Binds["u"]);
        Assert.Null(UserJagPhone.SetPhone("CLASSICNEW", "PHONE_ID", "AMRITA", null).Binds["ph"]);
        Assert.Throws<InvalidOperationException>(() => UserJagPhone.SetPhone("CLASSICNEW", "X = 1 --", "A", "B"));
        Assert.Throws<InvalidOperationException>(() => UserJagPhone.UserExists("CLASSICNEW; DROP", "A"));
    }

    [Fact] public void Machine_statements_scope_by_the_phone_loca_and_unit()
    {
        var mvc = new ControlRow { Loca = "BSP", Unit = "DEWN" };
        var s = MachinePhone.ScopeFor(mvc, hasLoca: true, hasUnit: true);
        var set = MachinePhone.SetPhone("PAY_BOUGHTLEAF2027", s, "MOB001", "F2FF51F2157F814D");
        Assert.Equal("UPDATE PAY_BOUGHTLEAF2027.M_MACHINE SET PHONE_ID = :ph WHERE TRIM(CODE) = :code AND TRIM(LOCA) = :loca AND TRIM(UNIT) = :unit", set.Sql);
        Assert.Equal("F2FF51F2157F814D", set.Binds["ph"]); Assert.Equal("DEWN", set.Binds["unit"]);
        // VB (no UNIT on the control row) and a table without LOCA: no scope conditions
        var vb = MachinePhone.ScopeFor(new ControlRow { Loca = "BTE" }, hasLoca: false, hasUnit: true);
        Assert.DoesNotContain(":loca", MachinePhone.List("PAY_BATE2027", vb).Sql);
        Assert.Contains("REPLACE(REPLACE(REPLACE(TRIM(PHONE_ID)", MachinePhone.WithPhone("PAY_X", s, "ABC").Sql);
        Assert.Throws<InvalidOperationException>(() => MachinePhone.List("PAY X", s));
    }

    [Fact] public void Per_phone_row_is_recognised()
    {
        // phone row = USER_ID blank and PHONE_ID filled; PhoneKey is PHONE_ID cleaned up (no column of its own)
        var phone = new ControlRow { PhoneId = "f2ff 51f2-157f 814d" };
        Assert.True(phone.IsPhoneRow);
        Assert.Equal("F2FF51F2157F814D", phone.PhoneKey);
        // a company row with a bound device (USER_ID filled) is not a phone row
        var company = new ControlRow { UserId = "BTLADMIN", PhoneId = "F2FF51F2157F814D" };
        Assert.False(company.IsPhoneRow);
        Assert.Null(company.PhoneKey);
    }

    [Fact] public void Delete_takes_one_phone_row_and_never_a_company_row()
    {
        Assert.Equal("DELETE FROM CLASSICNEW.MOBILE_CONTROL WHERE CTRL_ID = :id AND TRIM(USER_ID) IS NULL AND PHONE_ID IS NOT NULL",
            ControlRepository.DeletePhoneSql);
    }

    [Fact] public async Task Delete_company_needs_its_login_and_leaves_the_default_setup()
    {
        Assert.EndsWith("WHERE CTRL_ID = :id AND UPPER(TRIM(USER_ID)) = UPPER(TRIM(:u))", ControlRepository.DeleteCompanySql);
        Assert.EndsWith("WHERE CTRL_ID = :id", ControlRepository.DeleteCompanySetupSql);
        await Assert.ThrowsAsync<ArgumentException>(() => new ControlRepository("Data Source=none").DeleteCompany(5, " "));
    }

    [Fact] public void New_phone_row_with_typed_details_is_checked()
    {
        ControlRow Good() => new() { ClientName = "Demo Tea", Loca = "BSP", Unit = "DEWN", IpAddress = "10.0.0.1", HostedPort = 94, DatabaseName = "DEMO", SchemaName = "PAY_DEMO2027",
            PhoneId = "F2FF 51F2 157F 814D", Api2Key = "0123456789abcdef", TokenMinutes = 0, Active = true };
        Assert.Empty(ControlValidator.Validate(Good(), phoneRow: true).Errors);              // no login needed
        Assert.Contains(ControlValidator.Validate(Good()).Errors, x => x.StartsWith("Login")); // a company row still needs one
        var c = Good(); c.PhoneId = "--"; Assert.Single(ControlValidator.Validate(c, phoneRow: true).Errors);
        c = Good(); c.Api2Key = "short"; Assert.Single(ControlValidator.Validate(c, phoneRow: true).Errors);
        // every bind of the statement is there once, and the login columns are never written
        var sql = ControlRepository.InsertPhoneRowSql;
        Assert.DoesNotContain("USER_ID", sql); Assert.DoesNotContain("PASSWORD_HASH", sql);
        var cols = sql[(sql.IndexOf('(') + 1)..sql.IndexOf(')')].Split(',').Length;
        var vals = sql[(sql.IndexOf("VALUES (") + 8)..sql.LastIndexOf(')')].Split(',').Length;
        Assert.Equal(cols, vals);
    }

    [Fact] public void Edit_changes_only_this_phones_row()
    {
        var sql = ControlRepository.UpdatePhoneRowSql; var set = sql[..sql.IndexOf(" WHERE ")]; var where = sql[sql.IndexOf(" WHERE ")..];
        Assert.DoesNotContain("PHONE_ID", set); Assert.DoesNotContain("SECRET", set); Assert.DoesNotContain("USER_ID", set);
        Assert.Contains("CTRL_ID = :b_id", where); Assert.Contains("TRIM(USER_ID) IS NULL", where); Assert.Contains(":b_phone", where);
        // New and Edit share their binds: every one of them is in both statements
        foreach (var b in new[] { "name", "loca", "unit", "main", "schema", "doc", "ip", "hp", "key", "tm", "dbp", "db", "ad", "mv", "phone" })
        { Assert.Matches($":b_{b}\\b", sql); Assert.Matches($":b_{b}\\b", ControlRepository.InsertPhoneRowSql); }
    }

    [Fact] public void Row_lock_takes_the_rows_of_the_update_and_does_not_wait_for_ever()
    {
        var user = RowLock.For(UserJagPhone.SetPhone("CLASSICNEW", "PHONE_ID", "AMRITA", "ABC"));
        Assert.Equal("SELECT 1 FROM CLASSICNEW.USER_JAG WHERE UPPER(TRIM(USER_ORA)) = UPPER(:u) FOR UPDATE WAIT 5", user.Sql);
        Assert.Equal(new[] { "u" }, user.Binds.Keys);
        var machine = RowLock.For(MachinePhone.SetPhone("PAY_X", new MachinePhone.Scope("BSP", "DEWN"), "000076", null));
        Assert.Equal("SELECT 1 FROM PAY_X.M_MACHINE WHERE TRIM(CODE) = :code AND TRIM(LOCA) = :loca AND TRIM(UNIT) = :unit FOR UPDATE WAIT 5", machine.Sql);
        Assert.Equal(new[] { "code", "loca", "unit" }, machine.Binds.Keys.OrderBy(k => k));
        Assert.True(RowLock.IsBusy(30006)); Assert.False(RowLock.IsBusy(1));
        Assert.Throws<InvalidOperationException>(() => RowLock.For(UserJagPhone.UserExists("CLASSICNEW", "A")));
    }

    [Fact] public void Staff_master_reads_the_phone_check_setting_and_the_users_phone()
    {
        var q = UserJagPhone.CheckedByMachine("CLASSICNEW");
        Assert.StartsWith("SELECT MIN(CASE WHEN UPPER(OPTIONS) LIKE '%PHONECHECK=MACHINE%' THEN 1 ELSE 0 END) FROM CLASSICNEW.MOBILE_MASTER_CONFIG", q.Sql);
        Assert.Equal("AMRITA", UserJagPhone.PhoneOf("CLASSICNEW", "PHONE_ID", "AMRITA").Binds["u"]);
        Assert.Throws<InvalidOperationException>(() => UserJagPhone.CheckedByMachine("X; DROP"));
    }

    [Fact] public void One_user_can_hold_several_phones_in_one_column()
    {
        var a = PhoneIds.Hmac("F2FF51F2157F814D", "0123456789abcdef0123456789abcdef");
        var b = PhoneIds.Hmac("DDE4FCD60D43589C", "0123456789abcdef0123456789abcdef");
        var both = PhoneList.Add(PhoneList.Add(null, a), b);
        Assert.Equal(a + "," + b, both);
        Assert.Equal(both, PhoneList.Add(both, a.ToLowerInvariant()));                 // no duplicate
        Assert.True(PhoneList.Contains(both, a)); Assert.True(PhoneList.Contains(both, b)); Assert.False(PhoneList.Contains(a, b));
        Assert.Equal(b, PhoneList.Remove(both, a));
        Assert.Null(PhoneList.Remove(a, a));
        Assert.Equal(new[] { a, b }, PhoneList.Split(" " + a + " ; " + b.ToLowerInvariant() + ","));
        Assert.Equal(new[] { a, b }, PhoneList.Merge(new[] { a, null, a + "," + b }));
        // 15 phones fit the widened column
        Assert.True(string.Join(",", Enumerable.Repeat(a, 15)).Length <= PhoneList.ColumnLength);
        Assert.Null(PhoneColumnSize.Problem("CLASSICNEW", "USER_JAG", "PHONE_ID", "VARCHAR2", 1000, both, PhoneList.ColumnLength));
        Assert.Contains("MODIFY (PHONE_ID VARCHAR2(1000));", PhoneColumnSize.Problem("CLASSICNEW", "USER_JAG", "PHONE_ID", "VARCHAR2", 100, both + "," + a + "," + b + "," + a + "," + b + "," + a + "," + b + "," + a + "," + b + "," + a + "," + b, PhoneList.ColumnLength));
        Assert.Contains("INSTR(", UserJagPhone.UsersWithPhone("CLASSICNEW", "PHONE_ID", a).Sql);
    }

    [Fact] public void Short_phone_column_is_named_with_its_fix_before_writing()
    {
        var stored = PhoneIds.Hmac("F2FF51F2157F814D", "0123456789abcdef0123456789abcdef");
        Assert.Equal(64, stored.Length);
        var bad = PhoneColumnSize.Problem("pay_boughtleaf2027", "M_MACHINE", "PHONE_ID", "VARCHAR2", 60, stored);
        Assert.Contains("PAY_BOUGHTLEAF2027.M_MACHINE.PHONE_ID holds 60", bad);
        Assert.Contains("ALTER TABLE PAY_BOUGHTLEAF2027.M_MACHINE MODIFY (PHONE_ID VARCHAR2(100));", bad);
        Assert.Null(PhoneColumnSize.Problem("CLASSICNEW", "USER_JAG", "PHONE_ID", "VARCHAR2", 100, stored));
        Assert.Null(PhoneColumnSize.Problem("CLASSICNEW", "USER_JAG", "PHONE_ID", "VARCHAR2", 64, stored));
        Assert.Contains("does not exist", PhoneColumnSize.Problem("CLASSICNEW", "USER_JAG", "PHONE_ID", null, 0, stored));
        Assert.Contains("must be text", PhoneColumnSize.Problem("CLASSICNEW", "USER_JAG", "PHONE_ID", "NUMBER", 22, stored));
        Assert.Equal("CLASSICNEW", PhoneColumnSize.Of("classicnew", "user_jag", "phone_id").Binds["o"]);
    }

    [Fact] public void Classic_erp_password_is_decoded_from_access_str_with_the_user_name()
    {
        var acc = ClassicErpPassword.Encode("CORETEAM", "Abc@123")!;
        Assert.Equal(10, acc.Length);
        Assert.Equal("Abc@123", ClassicErpPassword.Decode("CORETEAM", acc));
        Assert.True(PasswordCheck.Verify("ClassicErp", "Abc@123", acc, "CORETEAM"));
        Assert.False(PasswordCheck.Verify("ClassicErp", "abc@123", acc, "CORETEAM"));    // case matters, as in the ERP
        Assert.False(PasswordCheck.Verify("ClassicErp", "Abc@123", acc, "AMRITA"));      // the key comes from the user name
        Assert.False(PasswordCheck.Verify("ClassicErp", "Abc@123", acc, null));
        Assert.Null(ClassicErpPassword.Decode("CORETEAM", "SHORT"));                     // the ERP needs 10 characters
        Assert.Equal(ClassicErpPassword.Decode("CORETEAM", acc), ClassicErpPassword.Decode("CORETEAM  ", acc));   // padded to 10 either way
    }
}
