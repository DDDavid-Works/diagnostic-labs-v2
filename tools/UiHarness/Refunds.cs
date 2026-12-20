using System.IO;
using System.Windows;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Board;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Domain.Billing;
using DiagnosticLabs.Domain.Catalog;
using DiagnosticLabs.Domain.Patients;
using DiagnosticLabs.Domain.Registrations;
using DiagnosticLabs.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace UiHarness;

internal static partial class Program
{
    // The Refunds screen (laid out like Payments), the refund slip, the Sales Report's refunds lines and the Refunds Report.
    // One registration with two tests and a 10% discount, fully paid; one with eight tests and a long patient name and company (the slip's limits);
    // one with a balance (refused).
    private static void RefundChecks(IServiceProvider provider)
    {
        CapturePreview.OutputFolder = _out;
        _main.WindowState = WindowState.Normal;
        _main.Width = 1366;
        _main.Height = 728;
        _main.Left = 0;
        _main.Top = 0;

        var today = DateOnly.FromDateTime(DateTime.Today);
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            foreach (var setup in db.CompanySetups)
                setup.Logo = new FakeFiles().PickImage()!.Content;
            var cbc = new Service { ServiceName = "Refund CBC", ServiceDescription = "d", Price = 600 };
            var urine = new Service { ServiceName = "Refund Urinalysis", ServiceDescription = "d", Price = 400 };
            var many = Enumerable.Range(1, 8).Select(n => new Service { ServiceName = $"Refund Chemistry Panel Number {n} With A Long Name", ServiceDescription = "d", Price = 100m * n }).ToList();
            var company = new Company { CompanyName = "Harness Refund Company With A Rather Long Registered Business Name Inc." };
            db.Services.AddRange([cbc, urine, .. many]);
            db.Companies.Add(company);
            db.SaveChangesAsync().GetAwaiter().GetResult();

            PatientRegistration Make(string code, string name, IReadOnlyList<Service> services, decimal paid, Company? at = null, decimal percentage = 0m)
            {
                var amount = services.Sum(s => s.Price);
                var r = new PatientRegistration
                {
                    RegistrationCode = code,
                    Patient = new Patient { PatientCode = "P-" + code, PatientName = name },
                    InputDate = LocalTime.ToUtc(today.AddDays(-1), new TimeSpan(9, 0, 0)),
                    AmountDue = amount,
                    DiscountPercentage = percentage == 0m ? null : percentage,
                    DiscountAmount = percentage == 0m ? 0m : null,
                    DiscountTotal = Math.Round(amount * percentage / 100m, 2),
                    Company = at,
                };
                foreach (var s in services)
                    r.Services.Add(new PatientRegistrationService { Service = s, Price = s.Price });
                r.Payments.Add(new Payment { PaymentDate = r.InputDate, PaymentAmount = paid, Type = PaymentType.Payment });
                db.PatientRegistrations.Add(r);
                return r;
            }

            Make("RF-HARNESS-1", "Jane Refund Roe", [cbc, urine], 900m, percentage: 10m);
            Make("RF-HARNESS-2", "Maria Concepcion Dela Cruz-Villanueva Santiago Bautista", many, many.Sum(s => s.Price), company);
            Make("RF-HARNESS-3", "Owing Patient", [cbc, urine], 500m);
            db.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var vm = Open<RefundsViewModel>(ModuleIds.Refunds);
        Pump(1000);
        Check("nothing is loaded at first", !vm.HasRegistration && vm.Tests.Count == 0, "");
        Snapshot("refund-1-empty.png");

        // A registration with a balance is shown but can not be refunded.
        vm.FindText = "RF-HARNESS-3";
        Act(() => vm.FindCommand.Execute(null), 3000);
        Check("a registration with a balance says why it can not be refunded", vm.HasRegistration && !vm.CanRefund && vm.RegistrationNote.Contains("balance of 500.00"), vm.RegistrationNote);
        Snapshot("refund-2-balance.png");

        // Typing a name offers it.
        Act(() => vm.NewRecordCommand.Execute(null));
        Act(() => vm.FindText = "Jane Ref", 1500);
        Check("typing offers the registration", vm.Suggestions.Count == 1, $"{vm.Suggestions.Count}");
        var pick = vm.Suggestions[0];
        Act(() => vm.PickSuggestionCommand.Execute(pick), 1500);
        Check("its tests are listed at their value after the discount", vm.Tests.Count == 2 && vm.Tests[0].Value == 540m && vm.Tests[1].Value == 360m && vm.CanRefund,
            string.Join(", ", vm.Tests.Select(t => $"{t.ServiceName} {t.Value}")));

        Act(() => vm.Tests[1].IsSelected = true, 400);
        Check("ticking a test fills in its value", vm.Tests[1].Amount == 360m && vm.Total == 360m, $"{vm.Total}");
        // The reason comes from the entry builder's list, and may be left empty (this one is).
        Check("the reason list can be edited from the screen", vm.EditReasonListCommand.CanExecute(null), "");
        Snapshot("refund-3-filled.png");
        Act(() => vm.SaveCommand.Execute(null), 3000);
        Check("the refund is saved", vm.Id != 0 && !vm.IsError && vm.Message.Contains("RF-"), vm.Message);
        Check("the slip can be printed once saved", vm.CanPrintSlip, "");
        Snapshot("refund-4-saved.png");

        CapturePreview.Clear();
        Act(() => vm.PrintSlipCommand.Execute(null), 3000);
        Check("the slip is half a Letter sheet", CapturePreview.LastDocument is { Pages.Count: 1 } d && d.DocumentPaginator.PageSize.Height == 528, "");
        File.Copy(Directory.GetFiles(_out, "Refund RF-*Jane*-page1.png").Single(), Path.Combine(_out, "print-slip.png"), true);

        // Home no longer shows the refunded test.
        using (var scope = provider.CreateScope())
        {
            var board = scope.ServiceProvider.GetRequiredService<IRegistrationBoardService>();
            var item = board.SearchAsync(new BoardSearch("RF-HARNESS-1")).GetAwaiter().GetResult().Value.Items.Single();
            Check("Home lists only the test that is still to be done", item.Services.Select(s => s.Name).SequenceEqual(["Refund CBC"]), string.Join(", ", item.Services.Select(s => s.Name)));
        }

        // The long one: all eight tests, the slip sums up what does not fit.
        Act(() => vm.NewRecordCommand.Execute(null));
        vm.FindText = "RF-HARNESS-2";
        Act(() => vm.FindCommand.Execute(null));
        Act(() => { foreach (var t in vm.Tests) t.IsSelected = true; }, 500);
        Act(() => vm.Reason = "The company cancelled the annual check-up of this employee after registration; every test of the package is given back in full to the patient", 300);
        Snapshot("refund-5-many.png");
        Act(() => vm.SaveCommand.Execute(null), 3000);
        Check("refunding every test is saved", vm.Id != 0 && !vm.IsError && vm.Total == 3600m, vm.Message);
        CapturePreview.Clear();
        Act(() => vm.PrintSlipCommand.Execute(null), 3000);
        File.Copy(Directory.GetFiles(_out, "Refund RF-*Maria*-page1.png").Single(), Path.Combine(_out, "print-slip-long.png"), true);

        // The list of refunds.
        Act(() => vm.NewRecordCommand.Execute(null), 2500);
        Act(() => vm.ToggleSearchCommand.Execute(null));
        Act(() => vm.SearchText = string.Empty);
        Act(() => vm.SearchCommand.Execute(null), 3000);
        Check("refunds are listed", vm.Items.Count == 2, $"{vm.Items.Count}");
        Snapshot("refund-6-list.png");

        // The Sales Report of today: no sales, but the refunds.
        var sales = Open<SalesReportViewModel>(ModuleIds.SalesReport);
        Pump(800);
        sales.DateFrom = DateTime.Today.AddDays(-1);
        sales.DateTo = DateTime.Today;
        CapturePreview.Clear();
        Act(() => sales.PrintCommand.Execute(null), 3000);
        Check("the Sales Report prints with the refunds line (ten tests on one page, the names standing up)", CapturePreview.LastDocument is { Pages.Count: 1 }, sales.Message);

        var report = Open<RefundsReportViewModel>(ModuleIds.RefundsReport);
        Pump(800);
        Snapshot("refund-7-report-screen.png");
        report.DateFrom = DateTime.Today;
        report.DateTo = DateTime.Today;
        CapturePreview.Clear();
        Act(() => report.PrintCommand.Execute(null), 3000);
        Check("the Refunds Report prints", CapturePreview.LastDocument is { Pages.Count: 1 }, report.Message);
        report.DateFrom = DateTime.Today.AddDays(-10);
        report.DateTo = DateTime.Today.AddDays(-5);
        CapturePreview.Clear();
        Act(() => report.PrintCommand.Execute(null), 2000);
        Check("a period without refunds says so", CapturePreview.LastDocument is null && vm is not null && report.Message.Contains("No refunds"), report.Message);

        Console.WriteLine("files: " + string.Join(", ", Directory.GetFiles(_out).Select(Path.GetFileName)));
    }
}
