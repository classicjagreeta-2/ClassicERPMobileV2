using Mobile.Common;
using Mobile.DataApi;
using Oracle.ManagedDataAccess.Client;
using Xunit;

namespace Mobile.Tests;

// One phone for DEWAN + LABAC + BURTOLL (OPTIONS Locas)
public class EstatesTests
{
    const string Three = "DEWAN,LABAC,BURTOLL";
    static ControlRow Phone(string loca = "DEWAN", string? unit = null) => new() { CtrlId = 122, Loca = loca, Unit = unit, SchemaName = "PAY_DEWAN_NOR2027", Active = true };
    static MasterItem Item(string? locas = Three, bool filter = true, string table = "M_DVSN")
    {
        var m = new MasterItem { ItemKey = "division", Op = OpType.Read, Table = table, Columns = { "CODE", "PTYPE" }, UnitFilter = filter, RequireListing = true };
        if (locas != null) m.Options[Estates.Option] = locas;
        return m;
    }
    static readonly HashSet<string> Loca = new() { "LOCA" };

    [Fact] public void Reads_all_estates_own_first()
    {
        var q = MasterQuery.BuildSelect(Item(), Phone("LABAC"), Loca);
        Assert.EndsWith("WHERE LOCA IN (:loca, :loca1, :loca2)", q.Sql);
        Assert.Equal(new object?[] { "LABAC", "DEWAN", "BURTOLL" }, new[] { q.Binds["loca"], q.Binds["loca1"], q.Binds["loca2"] });
    }

    [Fact] public void Works_together_with_the_common_schema()
    {
        var m = Item();
        CompanySchemas.Apply(new[] { m }, "PAY_COMMON", new HashSet<string> { "M_DVSN" });
        Assert.EndsWith("FROM PAY_COMMON.M_DVSN WHERE LOCA IN (:loca, :loca1, :loca2)", MasterQuery.BuildSelect(m, Phone(), Loca).Sql);
    }

    [Theory]
    [InlineData(null, "DEWAN", null)]        // no option: as before
    [InlineData(Three, "BTE", null)]         // another company on the same default row
    [InlineData(Three, "DEWAN", "U1")]       // MVC
    public void Otherwise_only_the_own_loca(string? locas, string loca, string? unit)
    {
        var q = MasterQuery.BuildSelect(Item(locas), Phone(loca, unit), unit == null ? Loca : null);
        Assert.Contains("LOCA = :loca", q.Sql); Assert.DoesNotContain(" IN (", q.Sql); Assert.Equal(loca, q.Binds["loca"]);
    }

    [Fact] public void Wrong_loca_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => MasterQuery.BuildSelect(Item("DEWAN,X' OR 1=1"), Phone(), Loca));

    [Fact] public void Validator_accepts_vb_only()
    {
        ConfigRow R(string mode, bool filter) => new() { AppMode = mode, ItemKey = "division", TableName = "M_DVSN", ColumnList = "CODE", UnitFilter = filter, Options = "Locas=" + Three };
        Assert.Empty(ConfigValidator.Validate(R("VB", true)).Errors);
        Assert.NotEmpty(ConfigValidator.Validate(R("MVC", true)).Errors);
        Assert.NotEmpty(ConfigValidator.Validate(R("VB", false)).Errors);
    }

    // B501 is DEWAN for workers and LABAC for staff; D101 is DEWAN for both
    static DivisionLocas Dewan() => new(new (string?, string?, string?)[]
        { ("D101", "W", "DEWAN"), ("D101", "S", "DEWAN"), ("L301", "W", "LABAC"), ("B201", "S", "BURTOLL"), ("B501", "W", "DEWAN"), ("B501", "S", "LABAC") });

    [Theory]
    [InlineData("D101", "W", "DEWAN")] [InlineData("D101", null, "DEWAN")] [InlineData("l301 ", "w", "LABAC")]
    [InlineData("B201", "S", "BURTOLL")] [InlineData("B501", "W", "DEWAN")] [InlineData("B501", "S", "LABAC")]
    public void Attendance_goes_to_the_estate_of_its_division(string code, string? type, string loca) => Assert.Equal(loca, Dewan().Find(code, type).Loca);

    [Theory] [InlineData("B501", null)] [InlineData("X999", "W")] [InlineData(null, "W")] [InlineData("B201", "W")]
    public void Undecided_estate_is_refused(string? code, string? type)
    {
        var (loca, error) = Dewan().Find(code, type);
        Assert.Null(loca); Assert.NotNull(error);
    }

    [Theory] [InlineData(true)] [InlineData(false)]
    public void Insert_writes_one_loca(bool filter)
    {
        var m = Item(filter: filter, table: "IMPORT_EYE"); var ctx = new Ctx(Phone(), new() { m }, _ => Loca);
        string Saved(string? loca)
        {
            using var c = new OracleCommand(); var cols = new List<string>(); var vals = new List<string>();
            ctx.AddScopeColumns(c, m, cols, vals, loca);
            Assert.Equal(new[] { "LOCA" }, cols); Assert.Single(c.Parameters);
            return (string)c.Parameters[0].Value;
        }
        Assert.Equal("LABAC", Saved("LABAC")); Assert.Equal("DEWAN", Saved(null));
    }

    [Fact] public void Scope_sql_and_binds_match()
    {
        var m = Item(); var ctx = new Ctx(Phone(), new() { m }, _ => Loca);
        using var c = new OracleCommand(); ctx.BindScope(c, m);
        Assert.Equal(" AND LOCA IN (:loca, :loca1, :loca2)", ctx.ScopeSql(m)); Assert.Equal(3, c.Parameters.Count);
        Assert.True(ctx.MultiEstate(m));
        Assert.False(new Ctx(Phone(), new() { m }, _ => new HashSet<string>()).MultiEstate(m));
    }
}
