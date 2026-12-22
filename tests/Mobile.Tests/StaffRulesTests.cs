using ClassicStaffMasterVbMvc;
using Mobile.Common;
using Xunit;

namespace Mobile.Tests;

// Classic Staff Master (VB / MVC): technology, what the client's API 2 checks, automatic machine
public class StaffRulesTests
{
    static MasterItem Login(string options = "PhoneColumn=PHONE_ID;PhoneFormat=Hmac") =>
        new() { ItemKey = "user-login", Op = OpType.Read, Table = "USER_JAG", Columns = { "USER_ORA", "USER_NAME" }, Options = MasterItem.ParseOptions(options) };
    static MasterItem Machine(OpType op = OpType.Control, string table = "M_MACHINE") => new() { ItemKey = "machine", Op = op, Table = table, Columns = { "PHONE_ID", "CODE", "MAC_DESC" } };
    const string ByMachine = "PhoneColumn=PHONE_ID;PhoneCheck=Machine";

    [Fact] public void Vb_blanks_the_unit_so_the_apis_see_vb()
    {
        var r = new ControlRow { Loca = "BTE", Unit = "BORD" };
        Assert.Null(Technology.Apply(r, AppMode.VB)); Assert.Null(r.Unit); Assert.Equal(AppMode.VB, r.Mode);
    }

    [Fact] public void Mvc_needs_a_unit_and_a_choice_is_required()
    {
        var r = new ControlRow { Loca = "BTE", Unit = "BORD" };
        Assert.Null(Technology.Apply(r, AppMode.MVC)); Assert.Equal(AppMode.MVC, r.Mode); Assert.Equal("BORD", r.Unit);
        Assert.NotNull(Technology.Apply(new ControlRow { Loca = "BTE", Unit = " " }, AppMode.MVC));
        Assert.NotNull(Technology.Apply(r, null));
    }

    [Fact] public void Needs_follow_the_clients_setup()
    {
        (bool, bool, bool) N(params MasterItem[] i) { var n = LoginNeeds.From(i); return (n.Problem == null, n.User, n.OnMachine); }
        Assert.Equal((true, true, false), N(Login()));                                  // user only
        Assert.Equal((true, true, true), N(Login(), Machine()));                        // both
        Assert.Equal((true, false, true), N(Login(ByMachine), Machine()));              // machine only: no ERP user
        Assert.Equal((true, true, false), N(Login(), Machine(OpType.Read)));            // a READ 'machine' item is no check
    }

    [Fact] public void Setups_that_api2_refuses_or_this_program_does_not_know_are_stopped()
    {
        Assert.NotNull(LoginNeeds.From(Array.Empty<MasterItem>()).Problem);
        Assert.NotNull(LoginNeeds.From(new[] { Login(ByMachine) }).Problem);
        Assert.NotNull(LoginNeeds.From(new[] { Login(), Machine(table: "MOBILE_MACHINE") }).Problem);
    }

    static (string? Code, bool Error) Pick(params (string Code, string? Phone)[] rows)
    {
        var (m, e) = MachineChoice.Pick(rows.Select(r => new MachineRow(r.Code, "", r.Phone)).ToList(), p => p == "MINE", "BTE");
        return (m?.Code, e != null);
    }

    [Fact] public void Machine_is_the_phones_own_then_an_emptied_one_this_program_added()
    {
        Assert.Equal(("M3", false), Pick(("M1", null), ("M2", "OTHER"), ("M3", "MINE")));
        Assert.Equal(("MOB002", false), Pick(("M1", null), ("MOB001", "OTHER"), ("MOB002", " ")));
    }

    [Fact] public void A_phone_on_no_machine_gets_a_new_one()
    {
        Assert.Equal((null, false), Pick(("M1", "OTHER"), ("M2", null)));
        Assert.Equal((null, false), Pick());
    }

    [Fact] public void Saved_databases_start_with_classicdev_and_vsplclient()
    {
        Assert.Equal(new[] { "CLASSICDEV", "VSPLCLIENT" }, SavedDatabases.Normalize(null).Select(d => d.Name));
        Assert.All(SavedDatabases.Defaults(), d => Assert.Null(d.Problem()));
    }

    [Fact] public void Saved_databases_keep_good_rows_drop_bad_and_repeated_ones()
    {
        SavedDatabase D(string name, string host = "10.0.0.1", string service = "SVC", string user = "CLASSICNEW") => new() { Name = name, Host = host, Service = service, User = user };
        var list = SavedDatabases.Normalize(new[] { D("A"), D("a"), D("B", host: "bad host"), D("C", user: "x; drop") });
        Assert.Equal(new[] { "A" }, list.Select(d => d.Name));
        // the single database of the first settings file is kept, once
        Assert.Equal(new[] { "OLD", "A" }, SavedDatabases.Normalize(new[] { D("A") }, D("OLD")).Select(d => d.Name));
        Assert.Equal(new[] { "A" }, SavedDatabases.Normalize(new[] { D("A") }, D("a")).Select(d => d.Name));
    }

    [Fact] public void A_machine_code_that_is_there_twice_is_skipped()
    {
        Assert.Equal(("MOB2", false), Pick(("MOB1", null), ("MOB1", null), ("MOB2", null)));
        Assert.Equal((null, true), Pick(("M1", "MINE"), ("M1", null)));
    }

    [Fact] public void New_machine_code_is_the_first_unused_one()
    {
        Assert.Equal("MOB001", NewMachine.NextCode(new[] { "MC01", null }));
        Assert.Equal("MOB003", NewMachine.NextCode(new[] { "mob001 ", "MOB002", "MOB004" }));
    }

    [Fact] public void New_machine_takes_ERP_fields_from_the_pattern_and_the_rest_from_the_phone()
    {
        var columns = new[] { "ID", "LOCA", "UNIT", "GLOCA", "CODE", "MAC_DESC", "PHONE_ID", "EXTRA", "NOTE" }
            .Select(n => new NewMachine.Column(n, n == "EXTRA")).ToList();
        var phone = new ControlRow { PhoneId = "E10F 575B DB09 7DEA", Loca = "BTL" };
        var q = NewMachine.Insert("PAY_X2027", columns, phone, "MOB001", "STORED", "MOBILE", "AAAA");
        // VB phone: no UNIT of its own, and UNIT may be empty, so it stays empty
        Assert.Equal("INSERT INTO PAY_X2027.M_MACHINE (ID, LOCA, CODE, MAC_DESC, PHONE_ID, GLOCA, EXTRA) " +
                     "SELECT 0, :loca, :code, :descr, :ph, GLOCA, EXTRA FROM PAY_X2027.M_MACHINE WHERE ROWID = CHARTOROWID(:src)", q.Sql);
        Assert.Equal("BTL", q.Binds["loca"]);
        Assert.Equal("STORED", q.Binds["ph"]);
        Assert.Equal("MOBILE E10F-7DEA", q.Binds["descr"]);
    }

    [Fact] public void Only_a_machine_added_by_this_program_is_deleted()
    {
        var q = NewMachine.Delete("PAY_X2027", new MachinePhone.Scope("BTL", null), "MOB001");
        Assert.Equal("DELETE FROM PAY_X2027.M_MACHINE WHERE TRIM(CODE) = :code AND TRIM(LOCA) = :loca AND CODE LIKE 'MOB%' AND TRIM(O_USER) = 'MOBILE' AND PHONE_ID IS NULL", q.Sql);
        Assert.Equal("MOB001", q.Binds["code"]);
    }
}