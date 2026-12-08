using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Application.Refunds;
using Microsoft.EntityFrameworkCore;

namespace DiagnosticLabs.Application.Reports;

/// <summary>What to report on: the days the refunds were given (both included), optionally one company and one batch of it.</summary>
public sealed record RefundsReportRequest(DateOnly From, DateOnly To, long? CompanyId = null, string? Batch = null);

/// <summary>One refund: when, which registration and patient, the tests given back, why, and how much.</summary>
public sealed record RefundsReportRow(
    long RefundId, string Number, DateOnly RefundDate, string RegistrationCode, string PatientName, IReadOnlyList<string> Tests, string Reason, decimal Amount);

/// <summary>The Refunds Report as it is printed: a row per refund in the order they were given, and the total.</summary>
public sealed record RefundsReportData(
    ReportLetterhead Letterhead,
    DateOnly From,
    DateOnly To,
    string? CompanyName,
    string? Batch,
    IReadOnlyList<RefundsReportRow> Rows)
{
    public decimal Total => Rows.Sum(r => r.Amount);
}

public interface IRefundsReportService
{
    Task<Result<RefundsReportData>> GetAsync(RefundsReportRequest request, CancellationToken cancellationToken = default);
}

/// <summary>The refunds given in a period, by the day they were given (not the day the registration was made), as the Sales Report counts them.</summary>
public sealed class RefundsReportService(IAppDbContext db, ICurrentUser currentUser) : IRefundsReportService
{
    public async Task<Result<RefundsReportData>> GetAsync(RefundsReportRequest request, CancellationToken cancellationToken = default)
    {
        if (!currentUser.Can(ModuleIds.RefundsReport, ModuleAction.Print))
            return Result<RefundsReportData>.Failure(Errors.Forbidden);

        if (request.To < request.From)
            return Result<RefundsReportData>.Failure(Errors.Invalid(["The \"to\" date is before the \"from\" date."]));

        var batch = request.Batch?.Trim();
        var query = db.Refunds.AsNoTracking()
            .Where(f => f.RefundDate >= LocalTime.DayBoundsUtc(request.From).From && f.RefundDate < LocalTime.DayBoundsUtc(request.To).To);
        if (request.CompanyId is { } companyId)
            query = query.Where(f => f.PatientRegistration.CompanyId == companyId);
        if (!string.IsNullOrEmpty(batch))
            query = query.Where(f => f.PatientRegistration.BatchName == batch);

        var refunds = await query.OrderBy(f => f.RefundDate).ThenBy(f => f.Id)
            .Select(f => new
            {
                f.Id,
                f.RefundDate,
                f.PatientRegistration.RegistrationCode,
                f.PatientRegistration.Patient.PatientName,
                f.Reason,
                f.RefundAmount,
                Tests = f.Lines.OrderBy(l => l.PatientRegistrationServiceId).Select(l => l.PatientRegistrationService.Service.ServiceName).ToList(),
            })
            .ToListAsync(cancellationToken);

        var rows = refunds.Select(f => new RefundsReportRow(
            f.Id, RefundService.NumberOf(f.Id), LocalTime.ToLocalDate(f.RefundDate), f.RegistrationCode, f.PatientName, f.Tests, f.Reason, f.RefundAmount)).ToList();

        var companyName = request.CompanyId is { } id
            ? await db.Companies.AsNoTracking().Where(c => c.Id == id).Select(c => c.CompanyName).FirstOrDefaultAsync(cancellationToken)
            : null;

        return Result<RefundsReportData>.Success(new RefundsReportData(
            await RefundService.LetterheadAsync(db, cancellationToken), request.From, request.To, companyName, string.IsNullOrEmpty(batch) ? null : batch, rows));
    }
}
