using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

// GET /mobile/v1/masters/{key}?offset=&limit= : big masters (employee 100 000+ rows) read in pages
public class PagingTests
{
    static ControlRow Mvc() => new() { CtrlId = 5, Loca = "BSP", Unit = "DEWN", SchemaName = "PAY_BOUGHTLEAF2027", Active = true };
    static MasterItem Employee() => new()
    {
        ItemKey = "employee", Op = OpType.Read, Table = "M_EMPL", Columns = { "EMPCD", "NAME" }, UnitFilter = true,
        FilterColumn = "ACTIVE_TAG", FilterValues = { "Y" }
    };

    [Fact] public void Page_wraps_the_master_query_in_a_stable_rownum_window()
    {
        var q = MasterQuery.BuildPage(MasterQuery.BuildSelect(Employee(), Mvc()), 5000, 5000);
        Assert.StartsWith("SELECT * FROM (SELECT q__.*, ROWNUM RN__ FROM (SELECT EMPCD, NAME FROM PAY_BOUGHTLEAF2027.M_EMPL WHERE ", q.Sql);
        Assert.Contains("ORDER BY ROWID) q__ WHERE ROWNUM <= :pg_hi) WHERE RN__ > :pg_lo", q.Sql);
        Assert.Equal(5000, q.Binds["pg_lo"]); Assert.Equal(10000L, q.Binds["pg_hi"]);
        Assert.Equal("BSP", q.Binds["loca"]); Assert.Equal("DEWN", q.Binds["unit"]);     // company scope kept
        Assert.DoesNotContain("BSP", q.Sql);                                               // values stay in binds
    }

    [Fact] public void Count_uses_the_same_filters()
    {
        var q = MasterQuery.BuildCount(MasterQuery.BuildSelect(Employee(), Mvc()));
        Assert.StartsWith("SELECT COUNT(*) FROM (SELECT EMPCD, NAME FROM PAY_BOUGHTLEAF2027.M_EMPL WHERE ", q.Sql);
        Assert.Equal("Y", q.Binds["f0"]); Assert.Equal("DEWN", q.Binds["unit"]);
    }

    [Theory]
    [InlineData(-1, 100)]
    [InlineData(0, 0)]
    [InlineData(0, MasterQuery.MaxPageSize + 1)]
    public void Bad_page_values_are_refused(int offset, int limit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MasterQuery.BuildPage(MasterQuery.BuildSelect(Employee(), Mvc()), offset, limit));
}
