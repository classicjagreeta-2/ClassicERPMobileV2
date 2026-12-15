using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

// VB: MOBILE_CONTROL -> control table -> common schema + list of shared tables
public class CompanySchemaTests
{
    const string Opts = "CompanyColumn=USR_ID;CommonColumn=SCHEMA_COMMON;MainUnitColumn=MAIN_UNIT;ListTable=MASTER_TABLE_LOCATION;ListUnitColumn=MAIN_UNIT;ListTableColumn=TBNAME";
    static ControlRow Phone(string? mainUnit = "BBTE", string? unit = null) => new() { CtrlId = 1, Loca = "BTE", Unit = unit, MainUnit = mainUnit, SchemaName = "PAY_BBTE_NOR2027", Active = true };
    static MasterItem Control(string options = Opts, string table = "WAGES_CONTROL") =>
        new() { ItemKey = "control", Op = OpType.Control, SchemaSource = "CLASSICNEW", Table = table, Options = MasterItem.ParseOptions(options) };
    static MasterItem Read(string key, string table, bool listing = true, string source = "") =>
        new() { ItemKey = key, Op = OpType.Read, Table = table, Columns = { "CODE" }, RequireListing = listing, SchemaSource = source };
    static (string?, string?)[] Rows(params (string?, string?)[] r) => r;

    [Fact] public void Queries_use_only_configured_names()
    {
        var s = CompanySchemaSetup.From(Control(), Phone())!;
        Assert.Equal("SELECT DISTINCT TRIM(SCHEMA_COMMON), TRIM(MAIN_UNIT) FROM CLASSICNEW.WAGES_CONTROL WHERE UPPER(TRIM(USR_ID)) = UPPER(:company)", s.ControlQuery("PAY_BBTE_NOR2027").Sql);
        Assert.Equal("SELECT DISTINCT UPPER(TRIM(TBNAME)) FROM CLASSICNEW.MASTER_TABLE_LOCATION WHERE UPPER(TRIM(MAIN_UNIT)) = UPPER(:unit)", s.ListQuery("BBTE").Sql);
        var o = CompanySchemaSetup.From(Control("CompanyColumn=A;CommonColumn=B;ListSchema=S2;ListTable=T;ListUnitColumn=U;ListTableColumn=N", "OTHER"), Phone())!;
        Assert.Equal("SELECT DISTINCT TRIM(B), NULL FROM CLASSICNEW.OTHER WHERE UPPER(TRIM(A)) = UPPER(:company)", o.ControlQuery("X").Sql);
        Assert.Contains("FROM S2.T ", o.ListQuery("X").Sql);
    }

    [Fact] public void Off_without_options_or_for_mvc()
    {
        Assert.Null(CompanySchemaSetup.From(Control(""), Phone()));
        Assert.Null(CompanySchemaSetup.From(null, Phone()));
        Assert.Null(CompanySchemaSetup.From(Control(), Phone(unit: "DEWN")));
    }

    [Theory] [InlineData("CompanyColumn=USR_ID")] [InlineData(Opts + ";ListSchema=A B")] [InlineData("CompanyColumn=X' OR 1=1;CommonColumn=B;ListTable=T;ListUnitColumn=U;ListTableColumn=N")]
    public void Half_filled_or_unsafe_options_are_refused(string options)
    {
        Assert.Throws<InvalidOperationException>(() => CompanySchemaSetup.From(Control(options), Phone()));
        Assert.NotEmpty(ConfigValidator.Validate(new ConfigRow { AppMode = "VB", ItemKey = "control", OpType = "CONTROL", SchemaSource = "CLASSICNEW", TableName = "WAGES_CONTROL", Options = options }).Errors);
    }

    [Fact] public void Validator_accepts_the_full_setup() =>
        Assert.Empty(ConfigValidator.Validate(new ConfigRow { AppMode = "VB", ItemKey = "control", OpType = "CONTROL", SchemaSource = "CLASSICNEW", TableName = "WAGES_CONTROL", Options = Opts }).Errors);

    [Fact] public void Listed_masters_move_to_the_common_schema_the_rest_stay()
    {
        var (common, unit, why) = CompanySchemas.Choose(Rows(("pay_bate_nor2027 ", "BBTE")), Phone());
        Assert.Equal(("PAY_BATE_NOR2027", "BBTE", null), (common, unit, why));
        var items = new List<MasterItem> { Read("kamjari", "M_KAMJARI"), Read("employee", "M_EMPL"), Read("leaf-type", "M_ELPTYP", listing: false), Read("user-login", "USER_JAG", source: "CLASSICNEW"),
            new() { ItemKey = "import-eye", Op = OpType.UploadInsert, Table = "IMPORT_EYE", RequireListing = true } };
        var moved = CompanySchemas.Apply(items, common!, new HashSet<string> { "M_KAMJARI", "M_ELPTYP", "USER_JAG", "IMPORT_EYE" });
        Assert.Equal(new[] { "kamjari" }, moved);
        Assert.Contains("FROM PAY_BATE_NOR2027.M_KAMJARI", MasterQuery.BuildSelect(items[0], Phone()).Sql);
        Assert.Contains("FROM PAY_BBTE_NOR2027.M_EMPL", MasterQuery.BuildSelect(items[1], Phone()).Sql);
        Assert.Equal("", items[4].SchemaSource);   // attendance is never moved
    }

    [Fact] public void Falls_back_to_the_own_schema()
    {
        (string? Common, string? Unit, string? Why) C(string? mu, params (string?, string?)[] r) => CompanySchemas.Choose(r, Phone(mu));
        Assert.Null(C("BBTE").Common); Assert.NotNull(C("BBTE").Why);                                                       // no control row
        Assert.Null(C("BBTE", (null, "BBTE")).Common); Assert.Null(C("BBTE", (" ", "BBTE")).Why);                            // no common schema: normal
        Assert.Null(C("BBTE", ("PAY_BBTE_NOR2027", "BBTE")).Common);                                                          // itself
        Assert.NotNull(C("BBTE", ("PAY_A", "X"), ("PAY_B", "Y")).Why);                                                        // two commons
        Assert.NotNull(C(null, ("PAY_A", null)).Why);                                                                         // no main unit anywhere
        Assert.NotNull(C(null, ("PAY_A", "X"), ("PAY_A", "Y")).Why);                                                          // two main units
        Assert.NotNull(C("BBTE", ("BAD NAME", "BBTE")).Why);
    }

    [Fact] public void Main_unit_comes_from_the_phone_row_first_then_the_control_table()
    {
        Assert.Equal("PAY_B", CompanySchemas.Choose(Rows(("PAY_A", "X"), ("PAY_B", "BBTE")), Phone()).Common);
        Assert.Equal(("PAY_A", "X"), (CompanySchemas.Choose(Rows(("PAY_A", "X")), Phone(null)).Common, CompanySchemas.Choose(Rows(("PAY_A", "X")), Phone(" ")).MainUnit));
    }
}
