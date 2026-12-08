using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Board;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.Entries;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Domain.Catalog;
using DiagnosticLabs.Domain.Lab;
using DiagnosticLabs.Domain.Lab.Reports;
using DiagnosticLabs.Domain.Patients;
using DiagnosticLabs.Domain.Registrations;
using DiagnosticLabs.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace DiagnosticLabs.Application.Tests.LabResults;

public class ChestXrayServiceTests
{
    private readonly TestEnvironment _env = new();

    public ChestXrayServiceTests() => _env.Clock.UtcNow = new DateTime(2026, 11, 28, 4, 0, 0, DateTimeKind.Utc);

    private DateOnly Today => LocalTime.ToLocalDate(_env.Clock.UtcNow);

    private ChestXrayService CreateService(Infrastructure.Persistence.AppDbContext db) => new(db, _env.Session, _env.Clock);

    private void SignInAsAdmin() => _env.Session.SignIn(new AuthenticatedUser(1, "admin", "Admin", true, false, []));

    private LabResultHeader Header() =>
        new(null, null, null, "Rosa Dimaano", "41", "Female", "ACME", Today, null, null, "FELICITO C. SARMIENTO, M.D., FPCR", PathologistLicense: "0012345");

    private async Task<long> SeedRegistrationAsync(Infrastructure.Persistence.AppDbContext db)
    {
        var registration = new PatientRegistration
        {
            RegistrationCode = "BADC-28NO26-00001", InputDate = _env.Clock.UtcNow, AmountDue = 250,
            Patient = new Patient { PatientCode = "2026-00000009", PatientName = "Rosa Dimaano", Sex = "Female" },
        };
        registration.Services.Add(new PatientRegistrationService { Service = new Service { ServiceName = "Chest X-ray", ServiceDescription = "d", Price = 250 }, Price = 250 });
        db.PatientRegistrations.Add(registration);
        await db.SaveChangesAsync();
        return registration.Id;
    }

    private static IEnumerable<string> AllColumns() => ChestXrayFields.All.Select(f => f.Name);

    // Every column gets its own value, so a value that lands in the wrong column shows.
    private static ChestXrayData FullData() => new(AllColumns().ToDictionary(c => c, c => (string?)("v-" + c)));

    private ChestXrayInput Input(ChestXrayData? data = null) => new(0, Header(), data ?? FullData(), null);

    [Fact]
    public void Every_field_of_the_form_is_a_column_of_the_report()
    {
        var columns = typeof(ChestXrayReport).GetProperties().Select(p => p.Name).ToHashSet();

        Assert.All(AllColumns(), name => Assert.Contains(name, columns));
        Assert.Equal(AllColumns().Count(), columns.Count - 2 /* LabReportId, LabReport */);
        Assert.Equal(["FileNo", "Examination", "Findings", "Impression"], AllColumns());
    }

    [Fact]
    public void The_module_is_wired_in_like_the_other_result_forms_and_the_radiologist_is_a_signatory_list()
    {
        Assert.Equal(LabReportType.ChestXray, LabResultModules.ReportTypeOf(ModuleIds.ChestXray));
        Assert.Contains(EntryFields.Radiologist, EntryFields.Signatories);
        Assert.Equal(EntryDetail.Signatory, EntryFields.Radiologist.Detail);
        Assert.All([EntryFields.ChestXrayExamination, EntryFields.ChestXrayFindings, EntryFields.ChestXrayImpression], f => Assert.Equal(ModuleIds.ChestXray, f.ModuleId));
    }

    [Fact]
    public async Task Every_value_is_saved_and_read_back_in_its_own_place()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var service = CreateService(db);

        var saved = (await service.SaveAsync(Input())).Value;
        var reopened = (await service.GetAsync(saved.Id)).Value;

        Assert.All(AllColumns(), c => Assert.Equal("v-" + c, reopened.Data.Value(c)));
        Assert.Equal(LabReportType.ChestXray, (await db.LabReports.AsNoTracking().SingleAsync()).ReportType);
        Assert.Equal("FELICITO C. SARMIENTO, M.D., FPCR", reopened.Header.Pathologist);
    }

    [Fact]
    public async Task Findings_keep_their_line_breaks()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var service = CreateService(db);
        const string findings = "Lung fields are clear.\r\nHeart and great vessels are within normal size and configuration.\r\nOther chest structures are unremarkable.";

        var saved = (await service.SaveAsync(Input(new ChestXrayData(new Dictionary<string, string?> { ["Findings"] = findings })))).Value;

        Assert.Equal(findings, (await service.GetAsync(saved.Id)).Value.Data.Value("Findings"));
    }

    [Fact]
    public async Task A_form_with_nothing_typed_is_empty_and_blank_values_are_kept_empty()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var service = CreateService(db);

        var empty = (await service.SaveAsync(Input(ChestXrayData.Empty))).Value;
        var blank = (await service.SaveAsync(Input(new ChestXrayData(new Dictionary<string, string?> { ["FileNo"] = "  ", ["Impression"] = " NEGATIVE CHEST FINDINGS " })) with { Header = Header() with { PatientName = "Second" } })).Value;

        Assert.All(AllColumns(), c => Assert.Null(empty.Data.Value(c)));
        Assert.Null(blank.Data.Value("FileNo"));
        Assert.Equal("NEGATIVE CHEST FINDINGS", blank.Data.Value("Impression"));
    }

    [Theory]
    [InlineData("FileNo", 50)]
    [InlineData("Examination", 100)]
    [InlineData("Findings", 2000)]
    [InlineData("Impression", 300)]
    public async Task A_value_that_is_too_long_is_refused(string column, int max)
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var service = CreateService(db);

        Assert.True((await service.SaveAsync(Input(new ChestXrayData(new Dictionary<string, string?> { [column] = new string('x', max) })))).IsSuccess);
        var result = await service.SaveAsync(Input(new ChestXrayData(new Dictionary<string, string?> { [column] = new string('x', max + 1) })) with { Header = Header() with { PatientName = "Second" } });

        Assert.True(result.IsFailure);
        Assert.Single(await db.LabReports.ToListAsync());
    }

    [Fact]
    public async Task The_printout_is_the_radiologic_report_signed_by_the_radiologist_alone_without_licence_remarks_or_note()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var service = CreateService(db);
        var saved = (await service.SaveAsync(Input())).Value;

        var print = (await service.GetPrintableAsync(saved.Id)).Value;

        Assert.Equal(ReportLayout.ChestXray, print.Layout);
        Assert.Equal("Radiologic Report", print.Title);
        Assert.Equal(AllColumns().ToDictionary(c => c, c => (string?)("v-" + c)), print.Fields);
        var radiologist = Assert.Single(print.Signatories);
        Assert.Equal(("Radiologist / Sonologist", "FELICITO C. SARMIENTO, M.D., FPCR", null), (radiologist.Role, radiologist.Name, radiologist.LicenseNo));
        Assert.Equal(EntryFields.Radiologist, radiologist.List);
        Assert.Equal(string.Empty, print.FooterNote);
        Assert.Null(print.ResultTexts.Single(t => t.Label == "Remarks").Text);
    }

    [Fact]
    public async Task Printing_needs_the_print_permission_and_an_existing_result()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var service = CreateService(db);
        var saved = (await service.SaveAsync(Input())).Value;

        Assert.Equal("Chest X-ray.NotFound", (await service.GetPrintableAsync(999)).Error.Code);

        _env.Session.SignIn(new AuthenticatedUser(7, "viewer", "Viewer", false, false, [new ModulePermission(ModuleIds.ChestXray, false, false, false, false)]));
        Assert.Equal("Auth.Forbidden", (await service.GetPrintableAsync(saved.Id)).Error.Code);
    }

    [Fact]
    public async Task A_second_chest_xray_for_the_same_registration_asks_first()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var registrationId = await SeedRegistrationAsync(db);
        var service = CreateService(db);
        var header = Header() with { RegistrationId = registrationId };

        Assert.True((await service.SaveAsync(new ChestXrayInput(0, header, FullData(), null))).IsSuccess);
        var second = await service.SaveAsync(new ChestXrayInput(0, header, FullData(), null));

        Assert.Equal(LabResultService<ChestXrayInput, ChestXrayDetails, ChestXrayReport>.DuplicateCode, second.Error.Code);
        Assert.Contains("Chest X-ray", second.Error.Message);
    }

    [Fact]
    public async Task The_signatures_screen_lists_the_radiologists_and_their_signature_prints_on_the_report()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var radiologist = new LookupValue { Kind = LookupKind.SingleLine, FieldName = EntryFields.Radiologist.Name, Value = "FELICITO C. SARMIENTO, M.D., FPCR" };
        db.LookupValues.Add(radiologist);
        await db.SaveChangesAsync();
        db.SignatoryImages.Add(new SignatoryImage { LookupValueId = radiologist.Id, Image = [1, 2, 3] });
        await db.SaveChangesAsync();
        var service = CreateService(db);
        var saved = (await service.SaveAsync(Input())).Value;

        var row = Assert.Single((await new SignatureService(db, _env.Session).GetSignatoriesAsync()).Value);
        var print = (await service.GetPrintableAsync(saved.Id)).Value;

        Assert.Equal(("Radiologist", "FELICITO C. SARMIENTO, M.D., FPCR"), (row.ListName, row.Name));
        Assert.Equal([1, 2, 3], print.Signatories.Single().Signature);
    }
}
