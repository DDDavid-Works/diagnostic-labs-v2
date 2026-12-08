using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Domain.Catalog;
using DiagnosticLabs.Domain.Patients;
using Microsoft.EntityFrameworkCore;

namespace DiagnosticLabs.Application.LabResults;

/// <summary>A registration as the top of a result form shows it, with the patient details that fill the form in.</summary>
public sealed record ResultRegistration(
    long RegistrationId,
    string RegistrationCode,
    DateOnly Date,
    long PatientId,
    string PatientCode,
    string PatientName,
    string? Age,
    string? Sex,
    string? CompanyName,
    string BatchName,
    IReadOnlyList<string> Services,
    DateOnly? DateOfBirth = null,
    string? CivilStatus = null,
    string? ContactNumbers = null,
    IReadOnlyList<FormSection>? Sections = null)
{
    /// <summary>
    /// The sections of this form (the Physical Examination sheet) that the registration's services put on it: Complete Blood Count when it is
    /// on the registration (it has no other form). Urinalysis and Fecalysis are not listed: they join the sheet only when the user picks the sheet
    /// for them from the home screen (or types them in). Empty for every other form.
    /// </summary>
    public IReadOnlyList<FormSection> SheetSections => Sections ?? [];
}

/// <summary>A patient as the top of a result form shows them once picked from the patient list.</summary>
public sealed record ResultPatient(
    long PatientId, string PatientCode, string PatientName, string? Age, string? Sex,
    DateOnly? DateOfBirth = null, string? CivilStatus = null, string? ContactNumbers = null);

/// <summary>A registration offered while typing in the registration box.</summary>
public sealed record ResultRegistrationMatch(long Id, string RegistrationCode, string PatientName, DateOnly Date);

/// <summary>
/// Finds the registration a lab result is made for. Every result screen uses it; <c>moduleId</c> is the result screen's
/// own module, so the same permission that opens the screen allows the lookup.
/// </summary>
public interface ILabRegistrationLookup
{
    Task<Result<ResultRegistration>> FindAsync(int moduleId, string code, CancellationToken cancellationToken = default);

    Task<Result<ResultRegistration>> GetAsync(int moduleId, long registrationId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ResultRegistrationMatch>>> SuggestAsync(int moduleId, string text, CancellationToken cancellationToken = default);

    /// <summary>Patients whose name or code matches the typed text, for a result made without a registration.</summary>
    Task<Result<IReadOnlyList<Registrations.PatientSuggestion>>> SuggestPatientsAsync(int moduleId, string text, CancellationToken cancellationToken = default);

    Task<Result<ResultPatient>> GetPatientAsync(int moduleId, long patientId, CancellationToken cancellationToken = default);
}

public sealed class LabRegistrationLookup(IAppDbContext db, ICurrentUser currentUser, IClock clock) : ILabRegistrationLookup
{
    public const int MaxSuggestions = 8;
    public const int MinSuggestionLength = 2;

    private DateOnly Today => LocalTime.ToLocalDate(clock.UtcNow);

    public async Task<Result<ResultRegistration>> FindAsync(int moduleId, string code, CancellationToken cancellationToken = default)
    {
        if (!currentUser.Can(moduleId, ModuleAction.View))
            return Result<ResultRegistration>.Failure(Errors.Forbidden);

        var text = (code ?? string.Empty).Trim();
        var id = text.Length == 0
            ? null
            : await db.PatientRegistrations.AsNoTracking().Where(r => r.RegistrationCode == text).Select(r => (long?)r.Id).FirstOrDefaultAsync(cancellationToken);

        return id is null
            ? Result<ResultRegistration>.Failure(new Error("Registration.NotFound", "No registration has that code."))
            : await GetAsync(moduleId, id.Value, cancellationToken);
    }

    public async Task<Result<ResultRegistration>> GetAsync(int moduleId, long registrationId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.Can(moduleId, ModuleAction.View))
            return Result<ResultRegistration>.Failure(Errors.Forbidden);

        var r = await db.PatientRegistrations.AsNoTracking()
            .Include(x => x.Patient).Include(x => x.Company).Include(x => x.Services).ThenInclude(s => s.Service)
            .Include(x => x.Services).ThenInclude(s => s.RefundLines)
            .FirstOrDefaultAsync(x => x.Id == registrationId, cancellationToken);
        if (r is null)
            return Result<ResultRegistration>.Failure(new Error("Registration.NotFound", "The registration no longer exists."));

        // A section belongs on this form when its service is on the registration and has no other form.
        // A refunded test is not done, so it has no result to enter.
        var lines = r.Services.Where(s => !s.IsDeleted && !s.RefundLines.Any(l => !l.IsDeleted)).ToList();
        var serviceIds = lines.Select(s => s.ServiceId).ToList();
        var sectionLinks = await db.ServiceFormSections.AsNoTracking().Where(s => s.ModuleId == moduleId && serviceIds.Contains(s.ServiceId)).ToListAsync(cancellationToken);
        var withOwnForm = await db.Modules.AsNoTracking().Where(m => m.ServiceId != null && serviceIds.Contains(m.ServiceId.Value))
            .Select(m => m.ServiceId!.Value).ToListAsync(cancellationToken);
        // A registration with the form's own service (an older one with "Physical Examination") has the whole sheet.
        var hasWholeForm = await db.Modules.AsNoTracking().AnyAsync(m => m.Id == moduleId && m.ServiceId != null && serviceIds.Contains(m.ServiceId.Value), cancellationToken);
        IReadOnlyList<FormSection> sections = hasWholeForm
            ? await db.ServiceFormSections.AsNoTracking().Where(s => s.ModuleId == moduleId).Select(s => s.Section).Distinct().OrderBy(s => s).ToListAsync(cancellationToken)
            :
            [
                .. sectionLinks.Where(l => lines.Any(s => s.ServiceId == l.ServiceId) && !withOwnForm.Contains(l.ServiceId))
                    .Select(l => l.Section).Distinct().Order(),
            ];

        return Result<ResultRegistration>.Success(new ResultRegistration(
            r.Id,
            r.RegistrationCode,
            LocalTime.ToLocalDate(r.InputDate),
            r.PatientId,
            r.Patient.PatientCode,
            r.Patient.PatientName,
            AgeCalculator.Describe(r.Patient.DateOfBirth, Today) ?? r.Patient.Age,
            r.Patient.Sex,
            r.Company?.CompanyName,
            r.BatchName,
            [.. lines.OrderBy(s => s.Id).Select(s => s.Service.ServiceName)],
            r.Patient.DateOfBirth,
            r.Patient.CivilStatus,
            r.Patient.ContactNumbers,
            sections));
    }

    public async Task<Result<IReadOnlyList<ResultRegistrationMatch>>> SuggestAsync(int moduleId, string text, CancellationToken cancellationToken = default)
    {
        if (!currentUser.Can(moduleId, ModuleAction.View))
            return Result<IReadOnlyList<ResultRegistrationMatch>>.Failure(Errors.Forbidden);

        var words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0 || string.Concat(words).Length < MinSuggestionLength)
            return Result<IReadOnlyList<ResultRegistrationMatch>>.Success([]);

        var query = db.PatientRegistrations.AsNoTracking();
        foreach (var word in words)
        {
            var term = word;
            query = query.Where(r => r.RegistrationCode.Contains(term) || r.Patient.PatientName.Contains(term) || r.Patient.PatientCode.Contains(term));
        }

        var rows = await query.OrderByDescending(r => r.InputDate).ThenByDescending(r => r.Id).Take(MaxSuggestions)
            .Select(r => new { r.Id, r.RegistrationCode, r.Patient.PatientName, r.InputDate })
            .ToListAsync(cancellationToken);

        IReadOnlyList<ResultRegistrationMatch> matches =
            [.. rows.Select(r => new ResultRegistrationMatch(r.Id, r.RegistrationCode, r.PatientName, LocalTime.ToLocalDate(r.InputDate)))];
        return Result<IReadOnlyList<ResultRegistrationMatch>>.Success(matches);
    }

    public async Task<Result<IReadOnlyList<Registrations.PatientSuggestion>>> SuggestPatientsAsync(int moduleId, string text, CancellationToken cancellationToken = default)
    {
        if (!currentUser.Can(moduleId, ModuleAction.View))
            return Result<IReadOnlyList<Registrations.PatientSuggestion>>.Failure(Errors.Forbidden);

        var words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0 || string.Concat(words).Length < MinSuggestionLength)
            return Result<IReadOnlyList<Registrations.PatientSuggestion>>.Success([]);

        var query = db.Patients.AsNoTracking();
        foreach (var word in words)
        {
            var term = word;
            query = query.Where(p => p.PatientName.Contains(term) || p.PatientCode.Contains(term));
        }

        var rows = await query.OrderBy(p => p.PatientName).ThenBy(p => p.Id).Take(MaxSuggestions)
            .Select(p => new { p.Id, p.PatientCode, p.PatientName, p.DateOfBirth, p.Age, p.Sex })
            .ToListAsync(cancellationToken);

        IReadOnlyList<Registrations.PatientSuggestion> matches =
            [.. rows.Select(r => new Registrations.PatientSuggestion(r.Id, r.PatientCode, r.PatientName, AgeCalculator.Describe(r.DateOfBirth, Today) ?? r.Age, r.Sex))];
        return Result<IReadOnlyList<Registrations.PatientSuggestion>>.Success(matches);
    }

    public async Task<Result<ResultPatient>> GetPatientAsync(int moduleId, long patientId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.Can(moduleId, ModuleAction.View))
            return Result<ResultPatient>.Failure(Errors.Forbidden);

        var p = await db.Patients.AsNoTracking().FirstOrDefaultAsync(x => x.Id == patientId, cancellationToken);
        return p is null
            ? Result<ResultPatient>.Failure(Errors.NotFound("Patient"))
            : Result<ResultPatient>.Success(new ResultPatient(p.Id, p.PatientCode, p.PatientName, AgeCalculator.Describe(p.DateOfBirth, Today) ?? p.Age, p.Sex, p.DateOfBirth, p.CivilStatus, p.ContactNumbers));
    }
}