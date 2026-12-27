using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Staff;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Staff.Business;
using MatBiz.Staff.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Staff;

/// <summary>
/// The extension "Personal" (id <c>staff</c>, E-13): employees with weekly hours and vacation, clocking in and out or entering the working time
/// afterwards, absences over whole days (vacation and other with approval, sick leave at once), the company's holidays and the figures of a year
/// (vacation left, sick days, balance of hours). No payroll. Sick leave is a health datum: events, notifications, tasks and the tile say only
/// "absent".
/// </summary>
public sealed class StaffModule : BizModule
{
    /// <summary>Clock in and out, see and enter one's own times, ask for one's own absences (every working role).</summary>
    public const string Self = "staff.self";

    /// <summary>See every employee, their times, absences (with the kind) and years.</summary>
    public const string Read = "staff.read";

    /// <summary>Create and change employees, correct anybody's times, enter absences for others, keep the holidays.</summary>
    public const string Manage = "staff.manage";

    /// <summary>Approve or reject requests (never one's own).</summary>
    public const string Approve = "staff.approve";

    /// <summary>The feature the client sees while the module is on (a feature carries the prefix of its module, so not the bare id).</summary>
    public const string PersonnelFeature = "staff.personnel";

    /// <summary>The feature of clocking in and out.</summary>
    public const string ClockFeature = "staff.clock";

    /// <summary>The kind of record of an employee: it carries custom fields, the search finds it.</summary>
    public const string EmployeeType = "staff.employee";

    /// <summary>The kind of record of an absence (its page needs <see cref="Read"/>: so only readers can subscribe to its events).</summary>
    public const string AbsenceType = "staff.absence";

    /// <summary>The number range of the personnel numbers.</summary>
    public const string EmployeeRange = "staff.employee";

    /// <summary>The weekly hours of a new employee.</summary>
    public const string DefaultWeeklyHours = "staff.defaultWeeklyHours";

    /// <summary>The vacation days of a new employee.</summary>
    public const string DefaultVacationDays = "staff.defaultVacationDays";

    /// <summary>Whether clocking out without a break takes the default break.</summary>
    public const string AutoBreak = "staff.autoBreak";

    /// <summary>An absence was asked for (vacation or other).</summary>
    public const string AbsenceRequestedEvent = "staff.absence.requested";

    /// <summary>An absence was approved, rejected or withdrawn, or sick leave was reported (approved at once).</summary>
    public const string AbsenceDecidedEvent = "staff.absence.decided";

    /// <summary>An employee was created.</summary>
    public const string EmployeeCreatedEvent = "staff.employee.created";

    /// <summary>An employee got an exit date.</summary>
    public const string EmployeeLeftEvent = "staff.employee.left";

    public override string Id => ModuleIds.Staff;

    public override string Icon => "user-circle";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 700;

    public override IReadOnlyList<string> Uses => [ModuleIds.Projects];

    public override void Describe(ModuleBuilder module) => module
        .Database<StaffDbContext>()
        .Right(Self, "staff.Right.Self", RightLevel.Staff)
        .Right(Read, "staff.Right.Read", RightLevel.Manager)
        .Right(Manage, "staff.Right.Manage", RightLevel.Manager)
        .Right(Approve, "staff.Right.Approve", RightLevel.Manager)
        .Menu(
            new MenuEntry("staff.Menu.MyTime", "/staff", "clock", Self, Order: 10),
            new MenuEntry("staff.Menu.Employees", "/staff/Employees", "user-circle", Read, Order: 20),
            new MenuEntry("staff.Menu.Absences", "/staff/Absences", "calendar", Read, Order: 30),
            new MenuEntry("staff.Menu.Holidays", "/staff/Holidays", "sun", Read, Order: 40))
        .Create("staff.New.Employee", "/staff/Employees/Edit", "user", Manage, order: 700)
        .Create("staff.New.Absence", "/staff/Absences/Edit", "calendar", Self, order: 710)
        .Feature(PersonnelFeature)
        .Feature(ClockFeature)
        .NumberRange(EmployeeRange, "staff.Range.Employee", "M-{NNNN}")
        .Setting(new SettingDefinition(DefaultWeeklyHours, "staff.Setting.DefaultWeeklyHours", SettingType.Number) { Default = "40", Min = 0, Max = 60 })
        .Setting(new SettingDefinition(DefaultVacationDays, "staff.Setting.DefaultVacationDays", SettingType.Number) { Default = "30", Min = 0, Max = 60 })
        .Setting(new SettingDefinition(AutoBreak, "staff.Setting.AutoBreak", SettingType.Bool) { Default = "true", HintKey = "staff.Setting.AutoBreak.Hint" })
        .Event<AbsenceEvent>(AbsenceRequestedEvent, 1, "staff.Event.AbsenceRequested")
        .Event<AbsenceEvent>(AbsenceDecidedEvent, 1, "staff.Event.AbsenceDecided")
        .Event<EmployeeEvent>(EmployeeCreatedEvent, 1, "staff.Event.EmployeeCreated")
        .Event<EmployeeEvent>(EmployeeLeftEvent, 1, "staff.Event.EmployeeLeft")
        .On<StaffAbsenceHandler>(AbsenceRequestedEvent)
        .On<StaffAbsenceHandler>(AbsenceDecidedEvent)
        .CustomFields(EmployeeType, "staff.Fields.Employee")
        .RecordType(EmployeeType, "staff.Record.Employee", "user", "/staff/Employees/Details?id={id}", Read, personal: true)
        .RecordSource<EmployeeSource>()
        .RecordType(AbsenceType, "staff.Record.Absence", "calendar", "/staff/Absences/Edit?id={id}", Read, decideRight: Approve, personal: true)
        .RecordSource<AbsenceSource>()
        .Tile<StaffTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new StaffScope(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<StaffDbContext>(),
            sp.GetRequiredService<ICompanyReader>()));
        services.AddScoped(sp => new EmployeeService(
            sp.GetRequiredService<StaffScope>(),
            sp.GetRequiredService<INumbers>(),
            sp.GetRequiredService<ICustomFields>(),
            sp.GetRequiredService<IPeopleReader>(),
            sp.GetRequiredService<IModuleSettings<StaffModule>>()));
        services.AddScoped(sp => new WorkTimeService(sp.GetRequiredService<StaffScope>(), sp.GetRequiredService<IModuleSettings<StaffModule>>()));
        services.AddScoped(sp => new AbsenceService(sp.GetRequiredService<StaffScope>(), sp.GetRequiredService<IPeopleReader>()));
        services.AddScoped(sp => new HolidayService(sp.GetRequiredService<StaffScope>()));
        services.AddScoped(sp => new StaffTile(sp.GetRequiredService<StaffDbContext>()));
        services.AddScoped(sp => new EmployeeSource(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<StaffDbContext>()));
        services.AddScoped(sp => new AbsenceSource(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<AbsenceService>()));
        services.AddList(EmployeeService.ListId, "/staff/Employees", (sp, ct) => sp.GetRequiredService<EmployeeService>().ListDefinitionAsync(ct));
        services.AddList(AbsenceService.ListId, "/staff/Absences", (sp, ct) => sp.GetRequiredService<AbsenceService>().ListDefinitionAsync(ct));
        services.AddMenuBadge<StaffApprovalBadge>();
        services.AddDemoData<StaffDemo>();
    }
}
