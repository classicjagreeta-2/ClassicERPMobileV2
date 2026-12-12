using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

public class CoreTests
{
    static ControlRow Vb() => new() { CtrlId = 1, Loca = "BTL", Unit = null, MainUnit = "ANAN", SchemaName = "PAY_BATE_NOR2027", Active = true };
    static ControlRow Mvc() => new() { CtrlId = 2, Loca = "BTL", Unit = "ANAN", MainUnit = "ANAN", SchemaName = "PAY_BTFL2027", Active = true };
    static MasterItem Item(bool unit = false) => new()
    {
        ItemKey = "division", Op = OpType.Read, Table = "M_DVSN", Columns = { "CODE", "DESCN" }, UnitFilter = unit,
        FilterColumn = "PTYPE", FilterValues = { "W", "S" }
    };

    [Fact] public void Mode_is_decided_by_unit() { Assert.Equal(AppMode.VB, Vb().Mode); Assert.Equal(AppMode.MVC, Mvc().Mode); }

    [Fact] public void Vb_query_has_no_unit_filter()
    {
        var q = MasterQuery.BuildSelect(Item(false), Vb());
        Assert.Equal("SELECT CODE, DESCN FROM PAY_BATE_NOR2027.M_DVSN WHERE UPPER(TRIM(PTYPE)) IN (UPPER(:f0), UPPER(:f1))", q.Sql);
        Assert.DoesNotContain("loca", q.Binds.Keys);
    }

    [Fact] public void Mvc_query_filters_by_loca_and_unit_with_binds()
    {
        var q = MasterQuery.BuildSelect(Item(true), Mvc());
        Assert.Contains("LOCA = :loca AND UNIT = :unit", q.Sql);
        Assert.Equal("BTL", q.Binds["loca"]); Assert.Equal("ANAN", q.Binds["unit"]);
        Assert.DoesNotContain("BTL", q.Sql);
    }

    [Fact] public void Empty_main_unit_skips_listing_check_and_reads_schema_directly()
    {
        var item = Item(); item.RequireListing = true;
        var c = Vb(); c.MainUnit = null;
        Assert.False(MasterQuery.NeedsListingCheck(item, c));
        Assert.StartsWith("SELECT CODE, DESCN FROM PAY_BATE_NOR2027.M_DVSN", MasterQuery.BuildSelect(item, c).Sql);
        c.MainUnit = "ANAN";
        Assert.True(MasterQuery.NeedsListingCheck(item, c));
    }

    [Fact] public void Mvc_doc_year_filter_uses_control_doc_year_or_schema_suffix()
    {
        var m = Item(true); m.DocYearFilter = true;
        var c = Mvc();                                   // DOC_YEAR blank -> 2027 from PAY_BTFL2027
        var q = MasterQuery.BuildSelect(m, c);
        Assert.Contains("LOCA = :loca AND UNIT = :unit AND DOC_YEAR = :docyear", q.Sql);
        Assert.Equal("2027", q.Binds["docyear"]);
        c.DocYear = "2026"; Assert.Equal("2026", MasterQuery.BuildSelect(m, c).Binds["docyear"]);
        var noDoc = Item(true); Assert.DoesNotContain("DOC_YEAR", MasterQuery.BuildSelect(noDoc, Mvc()).Sql);
    }

    [Fact] public void Vb_doc_year_needs_the_loca_filter_switched_on()
    {
        var m = Item(false); m.DocYearFilter = true;     // DocYear only applies together with the LOCA (unit) filter
        Assert.DoesNotContain("DOC_YEAR", MasterQuery.BuildSelect(m, Vb()).Sql);
    }

    [Fact] public void Vb_filters_by_loca_and_doc_year_but_never_unit()
    {
        var m = Item(true); m.DocYearFilter = true;
        var q = MasterQuery.BuildSelect(m, Vb());        // columns not checked -> both conditions
        Assert.Contains("LOCA = :loca AND DOC_YEAR = :docyear", q.Sql);
        Assert.DoesNotContain("UNIT", q.Sql);
        Assert.Equal("BTL", q.Binds["loca"]); Assert.Equal("2027", q.Binds["docyear"]);   // year from PAY_BATE_NOR2027
    }

    [Fact] public void Vb_skips_a_filter_column_the_table_does_not_have()
    {
        var m = Item(true); m.DocYearFilter = true;
        var q = MasterQuery.BuildSelect(m, Vb(), new HashSet<string> { "LOCA", "UNIT" });   // no DOC_YEAR column in this VB table
        Assert.Contains("LOCA = :loca", q.Sql); Assert.DoesNotContain("DOC_YEAR", q.Sql);
        var none = MasterQuery.BuildSelect(m, Vb(), new HashSet<string>());                 // neither column -> unfiltered
        Assert.DoesNotContain("LOCA", none.Sql);
    }

    [Fact] public void Mvc_is_strict_about_its_filter_columns_and_vb_needs_loca()
    {
        var m = Item(true); m.DocYearFilter = true;
        var q = MasterQuery.BuildSelect(m, Mvc(), new HashSet<string>());   // MVC never drops a condition; empty set = table not seen, not judged
        Assert.Contains("LOCA = :loca AND UNIT = :unit AND DOC_YEAR = :docyear", q.Sql);
        // table seen without DOC_YEAR (Shift Master, M_SHIFT): read without the year, even with DOC_YEAR_FILTER on
        var shift = MasterQuery.BuildSelect(m, Mvc(), new HashSet<string> { "LOCA", "UNIT" });
        Assert.Contains("LOCA = :loca AND UNIT = :unit", shift.Sql);
        Assert.DoesNotContain("DOC_YEAR", shift.Sql); Assert.DoesNotContain("docyear", shift.Binds.Keys);
        // a missing LOCA / UNIT is still a clear setup error, not ORA-00904
        Assert.Contains("no UNIT column", Assert.Throws<InvalidOperationException>(() => MasterQuery.BuildSelect(Item(true), Mvc(), new HashSet<string> { "LOCA" })).Message);
        Assert.Contains("DOC_YEAR = :docyear", MasterQuery.BuildSelect(m, Mvc(), new HashSet<string> { "LOCA", "UNIT", "DOC_YEAR" }).Sql);
        var noLoca = Vb(); noLoca.Loca = null;
        Assert.Throws<InvalidOperationException>(() => MasterQuery.BuildSelect(Item(true), noLoca));
    }

    [Fact] public void Options_are_parsed_from_the_options_column()
    {
        var m = Item(); m.Options = MasterItem.ParseOptions("RequireConsent=Y; MaxVectorLength=2000;SkipDuplicates=N;ForceMcid=M001");
        Assert.True(m.OptBool("RequireConsent", false)); Assert.False(m.OptBool("SkipDuplicates", true));
        Assert.Equal(2000, m.OptInt("MaxVectorLength", 4000)); Assert.Equal("M001", m.Opt("ForceMcid", ""));
        Assert.Equal(500, m.OptInt("MaxRows", 500)); Assert.True(m.OptBool("Missing", true));   // defaults when the option is absent
    }

    static List<string> Imp(string json, out Dictionary<string, object?> v, string? mcid = null) =>
        ImportEyeParser.Parse((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!, out v, mcid);

    [Fact] public void ImportEye_valid_row_numbers_default_to_zero_and_mcid_is_forced()
    {
        var errs = Imp("""{"rectype":"3","transdate":"2026-09-29","ecode":"15154","app_record_id":"abc","hazira_code":"N1","mcid":"X9"}""", out var v, "M001");
        Assert.Empty(errs);
        Assert.Equal("M001", v["MCID"]); Assert.Equal(0m, v["NETTWT1"]); Assert.Equal(new DateTime(2026, 9, 29), v["TRANSDATE"]);
    }

    [Fact] public void ImportEye_bad_rows_are_rejected_with_reasons()
    {
        Assert.Contains(Imp("""{"rectype":"3","transdate":"2026-09-29","ecode":"1"}""", out _), e => e.StartsWith("app_record_id"));
        Assert.Contains(Imp("""{"rectype":"3","transdate":"29/09/2026","ecode":"1","app_record_id":"a"}""", out _), e => e.StartsWith("transdate"));
        Assert.Contains(Imp("""{"rectype":"3","transdate":"2026-09-29","ecode":"1","app_record_id":"a","hazira_code":"ABC"}""", out _), e => e.StartsWith("hazira_code"));
        Assert.Contains(Imp("""{"rectype":"3","transdate":"2026-09-29","ecode":"1","app_record_id":"a","time1":"25:00"}""", out _), e => e.StartsWith("time1"));
        Assert.Contains(Imp("""{"rectype":"3","transdate":"2026-09-29","ecode":"1","app_record_id":"a","evil":"x"}""", out _), e => e.StartsWith("evil"));
        Assert.Contains(Imp("""{"rectype":"3","transdate":"2026-09-29","ecode":"1","app_record_id":"a","h":"1.5"}""", out _), e => e.StartsWith("h:"));
    }

    [Fact] public void ImportEye_any_hazira_type_in_the_master_is_accepted()
    {
        Assert.Empty(Imp("""{"rectype":"3","transdate":"2026-11-14","ecode":"1","app_record_id":"a","hazira_code":"c1"}""", out var c1));
        Assert.Equal("C1", c1["HAZIRA_CODE"]);   // stored upper-case
        Imp("""{"rectype":"3","transdate":"2026-11-14","ecode":"1","app_record_id":"b","hazira_code":"ZZ"}""", out var zz);
        Imp("""{"rectype":"3","transdate":"2026-11-14","ecode":"1","app_record_id":"c"}""", out var none);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "N1", "E1", "O1", "C1", "B" };
        var bad = ImportEyeParser.UnknownHaziraCodes(new[] { c1, zz, none }, known);
        Assert.Equal(2, Assert.Single(bad).Row);   // only ZZ; C1 accepted, row without a code not checked
    }

    [Fact] public void Device_key_matches_with_or_without_spaces_and_case()
    {
        Assert.True(ControlRepository.SameDevice("E10F 575B DB09 7DEA", "e10f575bdb097dea"));
        Assert.True(ControlRepository.SameDevice("E10F 575B DB09 7DEA", "E10F-575B-DB09-7DEA"));
        Assert.False(ControlRepository.SameDevice("E10F 575B DB09 7DEA", "E10F 575B DB09 7DEB"));
        Assert.False(ControlRepository.SameDevice(null, "E10F"));
        Assert.False(ControlRepository.SameDevice("E10F", " "));
    }

    [Fact] public void Blank_phone_id_lets_every_company_phone_sign_in_filled_one_only_that_phone()
    {
        Assert.True(ControlRepository.DeviceAllowed(new ControlRow { PhoneId = null }, "ANY-PHONE-1"));
        Assert.True(ControlRepository.DeviceAllowed(new ControlRow { PhoneId = "E10F 575B DB09 7DEA" }, "e10f575bdb097dea"));
        Assert.False(ControlRepository.DeviceAllowed(new ControlRow { PhoneId = "E10F 575B DB09 7DEA" }, "OTHER"));
    }

    [Fact] public void Api2_refresh_lasts_24h_but_never_past_validity_or_the_30_day_sign_in()
    {
        var signIn = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
        var c = new ClientConfig { CtrlId = 3, Iat = signIn.ToUnixTimeSeconds(), ValidTo = new DateTime(2027, 3, 31) };
        Assert.Null(Api2Tokens.RefreshRefused(c, signIn.AddDays(29), 30));                       // within 30 days: may refresh
        Assert.Equal("signin-required", Api2Tokens.RefreshRefused(c, signIn.AddDays(30), 30));    // day 30: back to API 1
        Assert.Equal(signIn.AddDays(5).AddHours(24), Api2Tokens.NextExpiry(c, signIn.AddDays(5), 24, 30));
        Assert.Equal(signIn.AddDays(30), Api2Tokens.NextExpiry(c, signIn.AddDays(29).AddHours(12), 24, 30));   // capped at the sign-in deadline
        var ending = new ClientConfig { Iat = signIn.ToUnixTimeSeconds(), ValidTo = new DateTime(2026, 12, 1) };
        var end = new DateTimeOffset(new DateTime(2026, 12, 2));
        Assert.Equal(end, Api2Tokens.NextExpiry(ending, end.AddHours(-3), 24, 30));                // capped at the validity end
        Assert.Equal("company-expired", Api2Tokens.RefreshRefused(ending, end.AddMinutes(1), 30));
    }

    [Fact] public void Expired_api2_token_can_be_opened_for_refresh_only_when_asked()
    {
        var s = new ConfigSealer(K1, ConfigSealer.Api2Access);
        var old = s.Seal(Cfg(DateTimeOffset.UtcNow.AddHours(-2)));
        Assert.Equal("expired", s.Open(old).Problem);
        Assert.NotNull(s.Open(old, allowExpired: true).Config);
        Assert.Equal("invalid", s.Open(old[..^3] + "AAA", allowExpired: true).Problem);   // still must be genuine
    }

    static ControlRow Good() => new()
    {
        ClientName = "Acme Tea", UserId = "ACME1", IpAddress = "103.234.116.64", HostedPort = 90, DatabasePort = 1521, DatabaseName = "CLASSICDEV",
        SchemaName = "PAY_ACME2027", TokenMinutes = 0, Active = true, ActiveDate = DateTime.Today, Validity = DateTime.Today.AddDays(30)
    };

    [Fact] public void Valid_company_row_passes()
    {
        var (e, w) = ControlValidator.Validate(Good());
        Assert.Empty(e); Assert.Empty(w);
    }

    [Fact] public void Company_row_errors_and_warnings()
    {
        var c = Good(); c.UserId = "bad login!"; c.SchemaName = "X; DROP"; c.HostedPort = 0; c.Unit = "ANANDA"; c.Loca = null;
        var (e, w) = ControlValidator.Validate(c);
        Assert.Contains(e, x => x.StartsWith("Login")); Assert.Contains(e, x => x.StartsWith("Schema")); Assert.Contains(e, x => x.StartsWith("Hosted port"));
        Assert.Contains(e, x => x.StartsWith("LOCA is required"));
        c = Good(); c.Unit = "ANANDA"; c.Loca = "ATE"; c.Active = false; c.Validity = DateTime.Today.AddDays(-1); c.ActiveDate = DateTime.Today.AddDays(-5);
        (e, w) = ControlValidator.Validate(c);
        Assert.Empty(e); Assert.Equal(3, w.Count);   // 4-char unit limit, validity in the past, inactive
        c = Good(); c.ActiveDate = DateTime.Today; c.Validity = DateTime.Today.AddDays(-1);
        Assert.Contains(ControlValidator.Validate(c).Errors, x => x.StartsWith("Valid-until"));
        c = Good(); c.PhoneId = new string('D', 61);
        Assert.Contains(ControlValidator.Validate(c).Errors, x => x.StartsWith("Device ID"));
        c = Good(); c.PhoneId = "E10F 575B DB09 7DEA"; Assert.Empty(ControlValidator.Validate(c).Errors);
    }

    static ConfigRow GoodCfg() => new()
    {
        AppMode = "VB", SeqNo = 150, ItemKey = "my-master", Description = "My master", OpType = "READ", SchemaSource = "", TableName = "M_MYTABLE",
        ColumnList = "CODE,DESCN,PTYPE", FilterColumn = "PTYPE", FilterValues = "W,S", Active = true
    };

    [Fact] public void Good_master_config_row_passes_and_builds_the_expected_query()
    {
        var (e, w) = ConfigValidator.Validate(GoodCfg());
        Assert.Empty(e); Assert.Empty(w);
        var q = MasterQuery.BuildSelect(ConfigValidator.ToItem(GoodCfg()), Vb());
        Assert.StartsWith("SELECT CODE, DESCN, PTYPE FROM PAY_BATE_NOR2027.M_MYTABLE WHERE UPPER(TRIM(PTYPE)) IN", q.Sql);
    }

    [Fact] public void Bad_master_config_rows_are_rejected()
    {
        var c = GoodCfg(); c.ItemKey = "Bad Key!"; c.TableName = "M_X; DROP TABLE Y"; c.ColumnList = "CODE,USER_PASSWORD";
        var errs = ConfigValidator.Validate(c).Errors;
        Assert.Contains(errs, x => x.StartsWith("Key")); Assert.Contains(errs, x => x.StartsWith("Table")); Assert.Contains(errs, x => x.Contains("credential"));
        c = GoodCfg(); c.ColumnList = ""; Assert.Contains(ConfigValidator.Validate(c).Errors, x => x.Contains("at least one column"));
        c = GoodCfg(); c.FilterValues = ""; Assert.Contains(ConfigValidator.Validate(c).Errors, x => x.Contains("no filter values"));
        c = GoodCfg(); c.UpdateCol = "FACE"; Assert.Contains(ConfigValidator.Validate(c).Errors, x => x.Contains("go together"));
        c = GoodCfg(); c.Options = "oops"; Assert.Contains(ConfigValidator.Validate(c).Errors, x => x.Contains("Name=Value"));
        c = GoodCfg(); c.AppMode = "MVC"; c.DocYearFilter = true; c.UnitFilter = false; Assert.Contains(ConfigValidator.Validate(c).Errors, x => x.Contains("year filter"));
        c = GoodCfg(); c.Aliases = "SECRETCOPY=USER_PASSWORD"; Assert.Contains(ConfigValidator.Validate(c).Errors, x => x.Contains("credential"));
        c = GoodCfg(); c.Aliases = "NAME=USER_NAME"; Assert.Empty(ConfigValidator.Validate(c).Errors);   // an ordinary alias is allowed
        c = GoodCfg(); c.UnitFilter = true; Assert.Contains(ConfigValidator.Validate(c).Warnings, x => x.Contains("VB: the LOCA filter"));
    }

    const string K1 = "config-key-one-0123456789-abcdefghij-XYZ";
    const string K2 = "another-key-0123456789-abcdefghijkl-QRS";

    static ClientConfig Cfg(DateTimeOffset exp) => new()
    {
        CtrlId = 3, Company = "Classic Dev", Mode = "VB", Loca = "BTL", Schema = "PAY_BATE_NOR2027",
        Iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Exp = exp.ToUnixTimeSeconds()
    };

    [Fact] public void Sealed_token_opens_with_the_same_key_and_holds_no_database_login()
    {
        var s = new ConfigSealer(K1);
        var blob = s.Seal(Cfg(DateTimeOffset.UtcNow.AddDays(10)));
        Assert.StartsWith("c3.", blob);
        Assert.DoesNotContain("PAY_BATE", blob); Assert.DoesNotContain("BTL", blob);   // nothing readable on the phone
        var (c, problem) = s.Open(blob);
        Assert.Null(problem); Assert.Equal("PAY_BATE_NOR2027", c!.Schema);
        var row = c.ToControlRow(); Assert.Equal(AppMode.VB, row.Mode); Assert.Equal("PAY_BATE_NOR2027", row.SchemaName);
        Assert.Equal("invalid", s.Open("c2." + blob[3..]).Problem);   // a token from the old design is refused: the app signs in again
    }

    [Fact] public void Sealed_config_rejects_wrong_key_tampering_and_expiry()
    {
        var s = new ConfigSealer(K1);
        var blob = s.Seal(Cfg(DateTimeOffset.UtcNow.AddDays(10)));
        Assert.Equal("invalid", new ConfigSealer(K2).Open(blob).Problem);
        var tampered = blob[..^3] + (blob[^3] == 'A' ? "B" : "A") + blob[^2..];
        Assert.Equal("invalid", s.Open(tampered).Problem);
        Assert.Equal("invalid", s.Open("c2.garbage").Problem); Assert.Equal("invalid", s.Open(null).Problem); Assert.Equal("invalid", s.Open("token-from-old-design").Problem);
        Assert.Equal("expired", s.Open(s.Seal(Cfg(DateTimeOffset.UtcNow.AddMinutes(-1)))).Problem);
        Assert.Throws<InvalidOperationException>(() => new ConfigSealer("too short"));
    }

    [Fact] public void Api1_sign_in_token_and_api2_access_token_cannot_stand_in_for_each_other()
    {
        var signIn = new ConfigSealer(K1, ConfigSealer.SignIn); var access = new ConfigSealer(K1, ConfigSealer.Api2Access);
        var c = Cfg(DateTimeOffset.UtcNow.AddHours(12));
        var a1 = signIn.Seal(c); var a2 = access.Seal(c);
        Assert.StartsWith("c3.", a1); Assert.StartsWith("a2.", a2);
        Assert.Equal("invalid", access.Open(a1).Problem);                  // API 1's token is not accepted where API 2's is needed
        Assert.Equal("invalid", signIn.Open(a2).Problem);
        Assert.Equal("invalid", access.Open("a2." + a1[3..]).Problem);     // relabelling the prefix does not help: different purpose
        Assert.Equal(c.CtrlId, access.Open(a2).Config!.CtrlId);
    }

    [Fact] public void Plan_is_built_in_order_with_the_dedicated_paths()
    {
        var items = new List<MasterItem>
        {
            new() { ItemKey = "division", SeqNo = 70, Op = OpType.Read, Description = "Division" },
            new() { ItemKey = "control", SeqNo = 10, Op = OpType.Control },
            new() { ItemKey = "import-eye", SeqNo = 220, Op = OpType.UploadInsert }, new() { ItemKey = "device-check", SeqNo = 25, Op = OpType.DeviceCheck },
            new() { ItemKey = "tea-estate", SeqNo = 50, Op = OpType.Read }
        };
        var plan = PlanBuilder.Build(items);
        Assert.Equal(new[] { "tea-estate", "division", "import-eye" }, plan.Select(p => p.key));   // device-check (older app) is not served
        Assert.Equal("/mobile/v1/masters/division", plan.First(p => p.key == "division").path);
        Assert.Equal("/mobile/v1/import-eye", plan.First(p => p.key == "import-eye").path); Assert.Equal("POST", plan.First(p => p.key == "import-eye").method);
    }

    [Fact] public void Illegal_identifier_is_rejected()
    {
        var m = Item(); m.Table = "M_DVSN; DROP TABLE X";
        Assert.Throws<InvalidOperationException>(() => MasterQuery.BuildSelect(m, Vb()));
        var c = Item(); c.Columns.Add("USER_PASSWORD");
        Assert.Throws<InvalidOperationException>(() => MasterQuery.BuildSelect(c, Vb()));
    }

    [Fact] public void Alias_reading_a_credential_column_is_rejected()
    {
        var m = Item(); m.Aliases["PASSWORD"] = "PASSWORD";
        Assert.Throws<InvalidOperationException>(() => MasterQuery.Validate(m, Vb()));
    }

    [Fact] public void Password_is_compared_as_typed()
    {
        Assert.True(Hashing.VerifyPassword("JST@123", "JST@123"));
        Assert.False(Hashing.VerifyPassword("jst@123", "JST@123"));   // case matters
        Assert.False(Hashing.VerifyPassword("JST@123 ", "JST@123"));
        Assert.False(Hashing.VerifyPassword("JST@123", null));
        Assert.False(Hashing.VerifyPassword("JST@123", ""));
        Assert.False(Hashing.VerifyPassword("", ""));
    }

    [Fact] public void Older_password_hash_is_still_accepted()
    {
        var h = Hashing.HashPassword("s3cret!");
        Assert.DoesNotContain("s3cret", h);
        Assert.True(Hashing.VerifyPassword("s3cret!", h));
        Assert.False(Hashing.VerifyPassword("wrong", h));
        Assert.False(Hashing.VerifyPassword("x", null));
    }

    [Fact] public void Api_key_hash_roundtrip()
    {
        var k = Hashing.NewApiKey(); var h = Hashing.HashApiKey(k);
        Assert.True(Hashing.VerifyApiKey(k, h)); Assert.False(Hashing.VerifyApiKey("other", h)); Assert.False(Hashing.VerifyApiKey(null, h));
    }

    [Fact] public void Control_row_validity_window()
    {
        var c = Vb(); c.ActiveDate = new DateTime(2026, 5, 1); c.Validity = new DateTime(2026, 12, 31);
        Assert.True(c.IsCurrent(new DateTime(2026, 11, 7)));
        Assert.False(c.IsCurrent(new DateTime(2027, 1, 1)));
        c.Active = false; Assert.False(c.IsCurrent(new DateTime(2026, 11, 7)));
    }

    [Fact] public void Token_carries_the_mobile_login_to_api2()
    {
        var s = new ConfigSealer(K1);
        var cfg = Cfg(DateTimeOffset.UtcNow.AddDays(1)); cfg.User = "JSTADMIN";
        var (c, _) = s.Open(s.Seal(cfg));
        Assert.Equal("JSTADMIN", c!.User); Assert.Equal("JSTADMIN", c.ToControlRow().UserId);
        Assert.Equal("", Cfg(DateTimeOffset.UtcNow.AddDays(1)).ToControlRow().UserId);   // token from an older API 1: no login
    }


    [Fact] public void Master_rows_carry_loca_and_unit_when_the_table_has_them()
    {
        var q = MasterQuery.BuildSelect(Item(), Vb(), null, new[] { "LOCA", "UNIT" });
        Assert.StartsWith("SELECT CODE, DESCN, LOCA, UNIT FROM PAY_BATE_NOR2027.M_DVSN", q.Sql);
        var listed = Item(); listed.Columns.Add("LOCA");                                   // already in COLUMN_LIST: not added twice
        Assert.StartsWith("SELECT CODE, DESCN, LOCA, UNIT FROM", MasterQuery.BuildSelect(listed, Vb(), null, new[] { "LOCA", "UNIT" }).Sql);
        Assert.StartsWith("SELECT CODE, DESCN FROM", MasterQuery.BuildSelect(Item(), Vb(), null, System.Array.Empty<string>()).Sql);   // table without them
        Assert.StartsWith("SELECT CODE, DESCN FROM", MasterQuery.BuildSelect(Item(), Vb(), null, new[] { "PASSWORD" }).Sql);         // only LOCA / UNIT are ever added
    }
}
