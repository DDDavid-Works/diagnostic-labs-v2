using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Billing;
using DiagnosticLabs.Application.Board;
using DiagnosticLabs.Application.Codes;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Application.Payments;
using DiagnosticLabs.Application.Refunds;
using DiagnosticLabs.Application.Registrations;
using DiagnosticLabs.Application.Reports;
using DiagnosticLabs.Domain.Billing;
using DiagnosticLabs.Domain.Catalog;
using DiagnosticLabs.Domain.Patients;
using DiagnosticLabs.Domain.Registrations;
using DiagnosticLabs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DiagnosticLabs.Application.Tests.Refunds;

public class RefundServiceTests
{
    private readonly TestEnvironment _env = new();

    public RefundServiceTests() => _env.Clock.UtcNow = new DateTime(2026, 12, 8, 4, 0, 0, DateTimeKind.Utc);

    private DateOnly Today => DateOnly.FromDateTime(_env.Clock.UtcNow.ToLocalTime());

    private RefundService CreateService(AppDbContext db) => new(db, _env.Session, _env.Clock);

    private void SignInAsAdmin() => _env.Session.SignIn(new AuthenticatedUser(1, "admin", "Admin", true, false, []));

    /// <summary>CBC 600 and Urinalysis 400 with 10% off (amount due 900, so CBC is worth 540 and Urinalysis 360), paid <paramref name="paid"/>.</summary>
    private async Task<PatientRegistration> SeedAsync(AppDbContext db, decimal paid = 900m, bool charged = false, string code = "BADC-08DE26-00001", Company? company = null)
    {
        var cbc = await db.Services.FirstOrDefaultAsync(s => s.ServiceName == "CBC") ?? new Service { ServiceName = "CBC", ServiceDescription = "d", Price = 600 };
        var urine = await db.Services.FirstOrDefaultAsync(s => s.ServiceName == "Urinalysis") ?? new Service { ServiceName = "Urinalysis", ServiceDescription = "d", Price = 400 };
        var registration = new PatientRegistration
        {
            RegistrationCode = code,
            Patient = new Patient { PatientCode = "P-" + code, PatientName = "Jane Roe" },
            InputDate = _env.Clock.UtcNow,
            AmountDue = 1000m,
            DiscountPercentage = 10m,
            DiscountTotal = 100m,
            Company = company,
        };
        registration.Services.Add(new PatientRegistrationService { Service = cbc, Price = 600m });
        registration.Services.Add(new PatientRegistrationService { Service = urine, Price = 400m });
        if (paid > 0)
            registration.Payments.Add(new Payment { PaymentDate = _env.Clock.UtcNow, PaymentAmount = paid, Type = PaymentType.Payment });
        if (charged)
            registration.Payments.Add(new Payment { PaymentDate = _env.Clock.UtcNow, PaymentAmount = 0m, Type = PaymentType.Charge });
        db.PatientRegistrations.Add(registration);
        await db.SaveChangesAsync();
        return registration;
    }

    private static long LineOf(PatientRegistration r, string service) => r.Services.Single(s => s.Service.ServiceName == service).Id;

    private RefundInput Refund(PatientRegistration r, params (string Service, decimal Amount)[] lines) =>
        new(0, r.Id, Today, "Patient left before the sample was taken", [.. lines.Select(l => new RefundLineInput(LineOf(r, l.Service), l.Amount))], null);

    // ---------------------------------------------------------------- what a test is worth

    [Fact]
    public void Shares_follow_the_prices_and_always_add_up_to_the_total()
    {
        Assert.Equal([540m, 360m], BillingMath.Shares(900m, [600m, 400m]));
        Assert.Equal([33.33m, 33.33m, 33.34m], BillingMath.Shares(100m, [1m, 1m, 1m]));
        Assert.Equal([50m, 50m], BillingMath.Shares(100m, [0m, 0m]));
        Assert.Empty(BillingMath.Shares(100m, []));
    }

    [Fact]
    public async Task The_screen_shows_each_test_at_its_share_of_the_amount_due()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var r = await SeedAsync(db);

        var shown = (await CreateService(db).GetRegistrationAsync(r.Id)).Value;

        Assert.Equal([540m, 360m], shown.Tests.Select(t => t.Value));
        Assert.Equal(900m, shown.AmountDue);
        Assert.Equal(900m, shown.Paid);
        Assert.Equal(0m, shown.Balance);
        Assert.Null(shown.Blocked);
    }

    // ---------------------------------------------------------------- refunding

    [Fact]
    public async Task A_refunded_test_leaves_Home_and_the_result_forms_but_the_balance_stays()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var r = await SeedAsync(db);

        var saved = await CreateService(db).SaveAsync(Refund(r, ("Urinalysis", 360m)));

        Assert.True(saved.IsSuccess, string.Join(" ", saved.IsFailure ? saved.Error.Message : string.Empty));
        Assert.Equal(360m, saved.Value.Amount);
        Assert.Equal(RefundService.NumberOf(saved.Value.Id), saved.Value.Number);

        var board = (await new RegistrationBoardService(db, _env.Session).SearchAsync(new BoardSearch(null))).Value.Items.Single();
        Assert.Equal(["CBC"], board.Services.Select(s => s.Name));
        Assert.Equal(PaymentState.Paid, board.Payment.State);

        var form = (await new LabRegistrationLookup(db, _env.Session, _env.Clock).GetAsync(ModuleIds.Hematology, r.Id)).Value;
        Assert.Equal(["CBC"], form.Services);

        Assert.Equal(0m, (await new PaymentService(db, _env.Session, _env.Clock).GetRegistrationAsync(r.Id)).Value.Balance);
    }

    [Fact]
    public async Task A_refund_may_give_back_less_than_the_test_is_worth_but_not_more()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var r = await SeedAsync(db);
        var service = CreateService(db);

        var tooMuch = await service.SaveAsync(Refund(r, ("CBC", 540.01m)));
        var partial = await service.SaveAsync(Refund(r, ("CBC", 300m)));

        Assert.True(tooMuch.IsFailure);
        Assert.Contains("540.00", tooMuch.Error.Message);
        Assert.True(partial.IsSuccess);
        Assert.Equal(300m, partial.Value.Amount);
    }

    [Fact]
    public async Task A_test_is_refunded_once_and_comes_back_when_its_refund_is_deleted()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var r = await SeedAsync(db);
        var service = CreateService(db);

        var first = (await service.SaveAsync(Refund(r, ("CBC", 540m)))).Value;
        var again = await service.SaveAsync(Refund(r, ("CBC", 1m)));
        Assert.True(again.IsFailure);
        Assert.Contains(first.Number, again.Error.Message);
        Assert.Equal(first.Number, (await service.GetRegistrationAsync(r.Id)).Value.Tests.Single(t => t.ServiceName == "CBC").RefundedOn);

        Assert.True((await service.DeleteAsync(first.Id)).IsSuccess);

        Assert.Empty(db.RefundLines);
        var board = (await new RegistrationBoardService(db, _env.Session).SearchAsync(new BoardSearch(null))).Value.Items.Single();
        Assert.Equal(["CBC", "Urinalysis"], board.Services.Select(s => s.Name));
        Assert.True((await service.SaveAsync(Refund(r, ("CBC", 540m)))).IsSuccess);
    }

    [Fact]
    public async Task Both_tests_can_be_refunded_on_one_refund_up_to_what_was_paid()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var r = await SeedAsync(db);

        var saved = await CreateService(db).SaveAsync(Refund(r, ("CBC", 540m), ("Urinalysis", 360m)));

        Assert.True(saved.IsSuccess);
        Assert.Equal(900m, saved.Value.Amount);
        Assert.Equal(2, saved.Value.Lines.Count);
    }

    [Fact]
    public async Task A_registration_with_a_balance_or_charged_to_a_company_is_not_refunded()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var unpaid = await SeedAsync(db, paid: 500m);
        var charged = await SeedAsync(db, paid: 0m, charged: true, code: "BADC-08DE26-00002");
        var service = CreateService(db);

        var withBalance = await service.SaveAsync(Refund(unpaid, ("CBC", 100m)));
        var withCharge = await service.SaveAsync(Refund(charged, ("CBC", 100m)));

        Assert.Contains("balance of 400.00", withBalance.Error.Message);
        Assert.Contains("charged to its company", withCharge.Error.Message);
    }

    [Fact]
    public async Task A_refund_needs_a_reason_a_test_and_a_date_on_or_after_the_registration()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var r = await SeedAsync(db);
        var service = CreateService(db);

        var noTest = await service.SaveAsync(Refund(r) with { });
        var early = await service.SaveAsync(Refund(r, ("CBC", 100m)) with { Date = Today.AddDays(-1) });
        var longReason = await service.SaveAsync(Refund(r, ("CBC", 100m)) with { Reason = new string('x', RefundService.MaxReasonLength + 1) });

        Assert.Contains("Tick the tests", noTest.Error.Message);
        Assert.Contains("before the registration date", early.Error.Message);
        Assert.Contains("reason can not be longer", longReason.Error.Message);

        // The reason is optional: a blank one is saved as empty.
        var noReason = await service.SaveAsync(Refund(r, ("CBC", 100m)) with { Reason = "  " });
        Assert.True(noReason.IsSuccess, noReason.IsFailure ? noReason.Error.Message : null);
        Assert.Equal(string.Empty, noReason.Value.Reason);
    }

    [Fact]
    public async Task While_a_refund_exists_the_payments_and_the_tests_of_the_registration_stay_as_they_are()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        db.CompanySetups.Add(new Domain.Settings.CompanySetup { CompanyName = "Bayside", Code = "BADC" });
        var r = await SeedAsync(db);
        Assert.True((await CreateService(db).SaveAsync(Refund(r, ("Urinalysis", 360m)))).IsSuccess);

        var payments = new PaymentService(db, _env.Session, _env.Clock);
        var paymentId = db.Payments.Single().Id;
        Assert.Contains("has a refund", (await payments.DeleteAsync(paymentId)).Error.Message);

        var registrations = new RegistrationService(db, _env.Session, new CodeGenerator(db, _env.Clock), _env.Clock);
        var d = (await registrations.GetAsync(r.Id)).Value;
        Assert.Contains(d.Services, s => s.ServiceName == "Urinalysis (refunded)");

        var dropped = await registrations.SaveAsync(new RegistrationInput(
            d.Id, d.Date, d.CompanyId, d.BatchName, d.PackageId, d.PatientId, d.PatientName, d.DateOfBirth, d.Age, d.Sex, d.CivilStatus, d.Address,
            d.ContactNumbers, d.PatientRowVersion, 600m, [.. d.Services.Take(1)], d.RowVersion));
        Assert.Contains("has a refund", dropped.Error.Message);

        var unchanged = await registrations.SaveAsync(new RegistrationInput(
            d.Id, d.Date, d.CompanyId, d.BatchName, d.PackageId, d.PatientId, d.PatientName, d.DateOfBirth, d.Age, d.Sex, d.CivilStatus, "New address",
            d.ContactNumbers, d.PatientRowVersion, d.AmountDue, d.Services, d.RowVersion));
        Assert.True(unchanged.IsSuccess, unchanged.IsFailure ? unchanged.Error.Message : null);
    }

    [Fact]
    public async Task The_slip_lists_the_refunded_tests_with_who_gave_the_refund()
    {
        await using var db = _env.CreateDb();
        db.Users.Add(TestEnvironment.NewUser("cashier", "x"));
        await db.SaveChangesAsync();
        var cashier = db.Users.Single();
        _env.Session.SignIn(new AuthenticatedUser(cashier.Id, "cashier", "Test User", true, false, []));
        var r = await SeedAsync(db);
        var refund = (await CreateService(db).SaveAsync(Refund(r, ("Urinalysis", 360m)))).Value;

        var slip = (await CreateService(db).GetSlipAsync(refund.Id)).Value;

        Assert.Equal(refund.Number, slip.Number);
        Assert.Equal([new RefundSlipLine("Urinalysis", 400m, 360m)], slip.Lines);
        Assert.Equal(360m, slip.Total);
        Assert.Equal("Test User", slip.RefundedBy);
        Assert.Equal("Jane Roe", slip.PatientName);
    }

    // ---------------------------------------------------------------- reports

    [Fact]
    public async Task Refunds_are_reported_on_the_day_they_were_given()
    {
        await using var db = _env.CreateDb();
        SignInAsAdmin();
        var sold = await SeedAsync(db);

        // The test is refunded two days after it was sold.
        _env.Clock.UtcNow = _env.Clock.UtcNow.AddDays(2);
        Assert.True((await CreateService(db).SaveAsync(Refund(sold, ("Urinalysis", 360m)))).IsSuccess);
        var soldDay = Today.AddDays(-2);

        var sales = new SalesReportService(db, _env.Session);
        var onSoldDay = (await sales.GetAsync(new SalesReportRequest(soldDay, soldDay))).Value;
        var onRefundDay = (await sales.GetAsync(new SalesReportRequest(Today, Today))).Value;
        var both = (await sales.GetAsync(new SalesReportRequest(soldDay, Today))).Value;

        Assert.Equal((900m, 0m, 900m), (onSoldDay.NetTotal, onSoldDay.RefundsTotal, onSoldDay.NetAfterRefunds));
        Assert.Equal((0m, 360m, -360m), (onRefundDay.NetTotal, onRefundDay.RefundsTotal, onRefundDay.NetAfterRefunds));
        Assert.Equal((900m, 360m, 540m), (both.NetTotal, both.RefundsTotal, both.NetAfterRefunds));
        Assert.Equal(0m, (await sales.GetAsync(new SalesReportRequest(soldDay, Today, Payment: SalesPaymentFilter.ChargedToCompany))).Value.RefundsTotal);

        var report = new RefundsReportService(db, _env.Session);
        var row = (await report.GetAsync(new RefundsReportRequest(Today, Today))).Value.Rows.Single();
        Assert.Equal(["Urinalysis"], row.Tests);
        Assert.Equal(360m, row.Amount);
        Assert.Equal(Today, row.RefundDate);
        Assert.Empty((await report.GetAsync(new RefundsReportRequest(soldDay, soldDay))).Value.Rows);
    }
}
