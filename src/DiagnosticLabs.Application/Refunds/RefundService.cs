using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Billing;
using DiagnosticLabs.Application.Common;
using DiagnosticLabs.Application.LabResults;
using DiagnosticLabs.Application.Payments;
using DiagnosticLabs.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace DiagnosticLabs.Application.Refunds;

public sealed record RefundListItem(
    long Id, DateOnly RefundDate, string Number, string RegistrationCode, string PatientName, string? CompanyName, decimal Amount) : IHasId;

/// <summary>Search text (registration code, patient name or patient code) plus optional company and day filters.</summary>
public sealed record RefundSearch(
    string? Text,
    long? CompanyId = null,
    DateOnly? Date = null,
    int Page = 1,
    int PageSize = Paging.DefaultPageSize,
    bool IncludeInactive = false) : CrudSearch(Text, Page, PageSize, IncludeInactive);

/// <summary>One refunded test: the registration's service line and what is given back for it.</summary>
public sealed record RefundLineInput(long RegistrationServiceId, decimal Amount);

public sealed record RefundDetails(
    long Id, string Number, long RegistrationId, DateOnly RefundDate, string Reason, IReadOnlyList<RefundLineInput> Lines, decimal Amount, byte[] RowVersion) : IHasId;

public sealed record RefundInput(
    long Id,
    long RegistrationId,
    DateOnly Date,
    string? Reason,
    IReadOnlyList<RefundLineInput> Lines,
    byte[]? RowVersion) : ICrudInput;

/// <summary>
/// A test of the registration as the refund screen offers it: its price, what it is worth after the registration's discount (the most a refund of it gives
/// back), and the number of another refund it is already on (then it can not be ticked here).
/// </summary>
public sealed record RefundableTest(long RegistrationServiceId, string ServiceName, decimal Price, decimal Value, string? RefundedOn);

/// <summary>What the refund screen shows about a registration. <see cref="RefundedBefore"/> leaves out the refund being edited.</summary>
public sealed record RefundRegistration(
    long RegistrationId,
    string RegistrationCode,
    DateOnly Date,
    string PatientCode,
    string PatientName,
    string? CompanyName,
    IReadOnlyList<RefundableTest> Tests,
    decimal Price,
    decimal DiscountTotal,
    decimal AmountDue,
    decimal Paid,
    decimal RefundedBefore,
    decimal Balance,
    bool IsCharged)
{
    /// <summary>Why nothing can be refunded on this registration, or null when a refund can be made.</summary>
    public string? Blocked => IsCharged
        ? "This registration is charged to its company, so there is no money to give back. Correct the company's Statement of Account instead."
        : Balance > 0m
            ? $"This registration still has a balance of {Balance:N2}. Remove the test on the registration instead, or settle the balance first."
            : Paid <= 0m
                ? "Nothing was paid on this registration, so there is nothing to give back."
                : null;
}

/// <summary>One line of a printed refund slip.</summary>
public sealed record RefundSlipLine(string ServiceName, decimal Price, decimal Amount);

/// <summary>Everything on a printed refund slip.</summary>
public sealed record RefundSlipData(
    ReportLetterhead Letterhead,
    string Number,
    DateOnly RefundDate,
    string RegistrationCode,
    DateOnly RegistrationDate,
    string PatientCode,
    string PatientName,
    string? CompanyName,
    IReadOnlyList<RefundSlipLine> Lines,
    decimal Total,
    string Reason,
    string? RefundedBy);

public interface IRefundService : ICrudService<RefundListItem, RefundDetails, RefundInput>
{
    /// <summary>The registration with this exact code, or the not-found error.</summary>
    Task<Result<RefundRegistration>> FindRegistrationAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>A registration's tests and amounts, leaving out <paramref name="exceptRefundId"/> (the refund being edited).</summary>
    Task<Result<RefundRegistration>> GetRegistrationAsync(long registrationId, long exceptRefundId = 0, CancellationToken cancellationToken = default);

    /// <summary>Registrations whose code or patient matches the typed text, newest first (their balance as on the Payments screen).</summary>
    Task<Result<IReadOnlyList<RegistrationMatch>>> SuggestRegistrationsAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>A saved refund as its slip prints it.</summary>
    Task<Result<RefundSlipData>> GetSlipAsync(long refundId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Refunds: money given back for tests of a registration that will not be done. A refund is per test: each ticked test gives back up to what it is worth
/// after the registration's discount (its price's share of the amount due). Only a fully paid registration that is not charged to a company can be refunded;
/// one with a balance has its test removed on the registration instead. A refund takes the same amount off what was due and off what was paid, so the
/// registration's balance does not change. The refunded tests leave Home and the result forms; deleting the refund brings them back.
/// </summary>
public sealed class RefundService(IAppDbContext db, ICurrentUser currentUser, IClock clock)
    : CrudService<Refund, RefundListItem, RefundDetails, RefundInput>(db, currentUser, ModuleIds.Refunds, "Refund"),
      IRefundService
{
    public const int MaxReasonLength = 300;

    /// <summary>The number a refund is known by on screen and on its slip.</summary>
    public static string NumberOf(long id) => $"RF-{id:D6}";

    protected override DbSet<Refund> Set => Db.Refunds;

    protected override IQueryable<Refund> ForListing(IQueryable<Refund> q) =>
        q.Include(r => r.PatientRegistration).ThenInclude(r => r.Patient)
            .Include(r => r.PatientRegistration).ThenInclude(r => r.Company);

    protected override IQueryable<Refund> ForEditing(IQueryable<Refund> q) => q.Include(r => r.Lines);

    protected override IQueryable<Refund> Matches(IQueryable<Refund> q, string word) =>
        q.Where(r => r.PatientRegistration.RegistrationCode.Contains(word)
                     || r.PatientRegistration.Patient.PatientName.Contains(word)
                     || r.PatientRegistration.Patient.PatientCode.Contains(word));

    protected override IOrderedQueryable<Refund> Order(IQueryable<Refund> q) =>
        q.OrderByDescending(r => r.RefundDate).ThenByDescending(r => r.Id);

    // Soft-deleted refunds are already hidden by the global query filter.
    protected override IQueryable<Refund> ApplyActiveFilter(IQueryable<Refund> q, bool includeInactive) => q;

    protected override IQueryable<Refund> Filter(IQueryable<Refund> q, CrudSearch search)
    {
        if (search is not RefundSearch filters)
            return q;

        if (filters.CompanyId is { } companyId)
            q = q.Where(r => r.PatientRegistration.CompanyId == companyId);

        if (filters.Date is { } date)
        {
            var (from, to) = LocalTime.DayBoundsUtc(date);
            q = q.Where(r => r.RefundDate >= from && r.RefundDate < to);
        }

        return q;
    }

    protected override RefundListItem ToListItem(Refund r) => new(
        r.Id, LocalTime.ToLocalDate(r.RefundDate), NumberOf(r.Id), r.PatientRegistration.RegistrationCode, r.PatientRegistration.Patient.PatientName,
        r.PatientRegistration.Company?.CompanyName, r.RefundAmount);

    protected override RefundDetails ToDetails(Refund r) => new(
        r.Id, NumberOf(r.Id), r.PatientRegistrationId, LocalTime.ToLocalDate(r.RefundDate), r.Reason,
        [.. r.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.PatientRegistrationServiceId).Select(l => new RefundLineInput(l.PatientRegistrationServiceId, l.Amount))],
        r.RefundAmount, r.RowVersion);

    // ---------------------------------------------------------------- validation

    protected override IReadOnlyList<string> Validate(RefundInput input)
    {
        var errors = new List<string>();

        if (input.RegistrationId == 0)
            errors.Add("Find the registration to refund first.");
        if (input.Lines.Count == 0)
            errors.Add("Tick the tests to refund.");
        if (input.Lines.GroupBy(l => l.RegistrationServiceId).Any(g => g.Count() > 1))
            errors.Add("A test can only be refunded once.");
        if (input.Lines.Any(l => l.Amount < 0))
            errors.Add("A refund amount must not be negative.");
        if (input.Lines.Count > 0 && input.Lines.Sum(l => l.Amount) <= 0)
            errors.Add("The refund must give back more than zero.");
        // The reason is optional.
        if (input.Reason is { } reason && reason.Trim().Length > MaxReasonLength)
            errors.Add($"The reason can not be longer than {MaxReasonLength} characters.");

        return errors;
    }

    protected override async Task<IReadOnlyList<string>> ValidateAsync(RefundInput input, CancellationToken cancellationToken)
    {
        if (input.Id != 0)
        {
            var registrationId = await Db.Refunds.Where(r => r.Id == input.Id).Select(r => (long?)r.PatientRegistrationId).FirstOrDefaultAsync(cancellationToken);
            if (registrationId is { } existing && existing != input.RegistrationId)
                return ["A refund can not be moved to a different registration."];
        }

        var loaded = await LoadAsync(input.RegistrationId, input.Id, cancellationToken);
        if (loaded is null)
            return ["The registration no longer exists."];

        var registration = loaded;
        if (registration.Blocked is { } blocked)
            return [blocked];

        var errors = new List<string>();
        if (input.Date < registration.Date)
            errors.Add("The refund date can not be before the registration date.");

        foreach (var line in input.Lines)
        {
            var test = registration.Tests.FirstOrDefault(t => t.RegistrationServiceId == line.RegistrationServiceId);
            if (test is null)
                errors.Add("One of the tests is no longer on the registration.");
            else if (test.RefundedOn is { } other)
                errors.Add($"{test.ServiceName} was already refunded on {other}.");
            else if (BillingMath.Round(line.Amount) > test.Value)
                errors.Add($"The refund for {test.ServiceName} can not be more than {test.Value:N2} (what it came to after the discount).");
        }

        var total = BillingMath.Round(input.Lines.Sum(l => l.Amount));
        if (errors.Count == 0 && registration.RefundedBefore + total > registration.Paid)
            errors.Add($"Only {registration.Paid - registration.RefundedBefore:N2} of what was paid is left to give back.");

        return errors;
    }

    // ---------------------------------------------------------------- deleting

    protected override async Task<Error?> CheckCanDeleteAsync(Refund entity, CancellationToken cancellationToken)
    {
        // The lines go with the refund (loaded here so Remove sees them), and the tests come back on Home and the result forms.
        await Db.RefundLines.Where(l => l.RefundId == entity.Id).ToListAsync(cancellationToken);
        return null;
    }

    protected override void Remove(Refund entity)
    {
        foreach (var line in entity.Lines.ToList())
            Db.RefundLines.Remove(line);

        Set.Remove(entity);
    }

    // ---------------------------------------------------------------- saving

    protected override Task<Refund> CreateAsync(RefundInput input, CancellationToken cancellationToken) =>
        Task.FromResult(new Refund { PatientRegistrationId = input.RegistrationId });

    protected override void Apply(Refund refund, RefundInput input)
    {
        // Keep the time of a refund whose day was not changed; a new or moved one gets "now" on that day.
        if (refund.RefundDate == default || LocalTime.ToLocalDate(refund.RefundDate) != input.Date)
            refund.RefundDate = LocalTime.ToUtc(input.Date, clock.UtcNow.ToLocalTime().TimeOfDay);

        refund.Reason = input.Reason?.Trim() ?? string.Empty;

        SyncChildren(
            refund.Lines,
            input.Lines,
            _ => 0L,
            child => child.Id,
            (child, line) => child.PatientRegistrationServiceId == line.RegistrationServiceId && !child.IsDeleted,
            (child, line) =>
            {
                child.PatientRegistrationServiceId = line.RegistrationServiceId;
                child.Amount = BillingMath.Round(line.Amount);
            },
            child => Db.RefundLines.Remove(child));

        refund.RefundAmount = input.Lines.Sum(l => BillingMath.Round(l.Amount));
    }

    // ---------------------------------------------------------------- helpers for the form

    public async Task<Result<RefundRegistration>> FindRegistrationAsync(string code, CancellationToken cancellationToken = default)
    {
        if (!CurrentUser.Can(ModuleIds.Refunds, ModuleAction.View))
            return Result<RefundRegistration>.Failure(Errors.Forbidden);

        var text = (code ?? string.Empty).Trim();
        var id = text.Length == 0
            ? null
            : await Db.PatientRegistrations.AsNoTracking().Where(r => r.RegistrationCode == text).Select(r => (long?)r.Id).FirstOrDefaultAsync(cancellationToken);

        return id is null
            ? Result<RefundRegistration>.Failure(new Error("Registration.NotFound", "No registration has that code."))
            : await GetRegistrationAsync(id.Value, 0, cancellationToken);
    }

    public async Task<Result<RefundRegistration>> GetRegistrationAsync(long registrationId, long exceptRefundId = 0, CancellationToken cancellationToken = default)
    {
        if (!CurrentUser.Can(ModuleIds.Refunds, ModuleAction.View))
            return Result<RefundRegistration>.Failure(Errors.Forbidden);

        var loaded = await LoadAsync(registrationId, exceptRefundId, cancellationToken);
        return loaded is null
            ? Result<RefundRegistration>.Failure(new Error("Registration.NotFound", "The registration no longer exists."))
            : Result<RefundRegistration>.Success(loaded);
    }

    /// <summary>A registration with its tests and what each is worth, its payments and the refunds already given on it (but <paramref name="exceptRefundId"/>).</summary>
    private async Task<RefundRegistration?> LoadAsync(long registrationId, long exceptRefundId, CancellationToken cancellationToken)
    {
        var r = await Db.PatientRegistrations.AsNoTracking()
            .Include(x => x.Patient).Include(x => x.Company).Include(x => x.Services).ThenInclude(s => s.Service)
            .Include(x => x.DiscountSteps)
            .FirstOrDefaultAsync(x => x.Id == registrationId, cancellationToken);
        if (r is null)
            return null;

        var payments = await Db.Payments.AsNoTracking().Where(p => p.PatientRegistrationId == registrationId)
            .Select(p => new { p.Type, p.PaymentAmount }).ToListAsync(cancellationToken);
        var otherLines = await Db.RefundLines.AsNoTracking()
            .Where(l => l.Refund.PatientRegistrationId == registrationId && l.RefundId != exceptRefundId)
            .Select(l => new { l.PatientRegistrationServiceId, l.RefundId, l.Amount })
            .ToListAsync(cancellationToken);

        var steps = r.DiscountSteps.Where(s => !s.IsDeleted).OrderBy(s => s.Sequence).Select(s => new DiscountStep(s.Amount, s.Percentage)).ToList();
        var discount = BillingMath.DiscountOf(r.AmountDue, steps, r.DiscountAmount, r.DiscountPercentage);
        var amountDue = r.AmountDue - discount;
        var paid = payments.Where(p => p.Type == PaymentType.Payment).Sum(p => p.PaymentAmount);
        var charged = payments.Any(p => p.Type == PaymentType.Charge);

        var lines = r.Services.Where(s => !s.IsDeleted).OrderBy(s => s.Id).ToList();
        var values = BillingMath.Shares(amountDue, [.. lines.Select(s => s.Price)]);
        var tests = lines.Select((s, i) => new RefundableTest(
            s.Id,
            s.Service.ServiceName,
            s.Price,
            values[i],
            otherLines.FirstOrDefault(l => l.PatientRegistrationServiceId == s.Id) is { } other ? NumberOf(other.RefundId) : null)).ToList();

        return new RefundRegistration(
            r.Id, r.RegistrationCode, LocalTime.ToLocalDate(r.InputDate), r.Patient.PatientCode, r.Patient.PatientName, r.Company?.CompanyName,
            tests, r.AmountDue, discount, amountDue, paid, otherLines.Sum(l => l.Amount), charged ? 0m : BillingMath.Round(amountDue - paid), charged);
    }

    public async Task<Result<IReadOnlyList<RegistrationMatch>>> SuggestRegistrationsAsync(string text, CancellationToken cancellationToken = default)
    {
        if (!CurrentUser.Can(ModuleIds.Refunds, ModuleAction.View))
            return Result<IReadOnlyList<RegistrationMatch>>.Failure(Errors.Forbidden);

        var words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0 || string.Concat(words).Length < PaymentService.MinSuggestionLength)
            return Result<IReadOnlyList<RegistrationMatch>>.Success([]);

        // Only registrations a refund can be made on: something was paid and nothing is charged to a company.
        var query = Db.PatientRegistrations.AsNoTracking()
            .Where(r => r.Payments.Any(p => p.Type == PaymentType.Payment) && !r.Payments.Any(p => p.Type == PaymentType.Charge));
        foreach (var word in words)
        {
            var term = word;
            query = query.Where(r => r.RegistrationCode.Contains(term) || r.Patient.PatientName.Contains(term) || r.Patient.PatientCode.Contains(term));
        }

        var rows = await query.OrderByDescending(r => r.InputDate).ThenByDescending(r => r.Id).Take(PaymentService.MaxSuggestions)
            .Select(r => new
            {
                r.Id, r.RegistrationCode, r.Patient.PatientName, r.InputDate,
                Refunded = r.Refunds.Sum(f => (decimal?)f.RefundAmount) ?? 0m,
            })
            .ToListAsync(cancellationToken);

        // The suggestion shows what was already refunded, which is what matters here (a registration that can be refunded has no balance).
        IReadOnlyList<RegistrationMatch> matches = [.. rows.Select(r => new RegistrationMatch(r.Id, r.RegistrationCode, r.PatientName, LocalTime.ToLocalDate(r.InputDate), r.Refunded))];
        return Result<IReadOnlyList<RegistrationMatch>>.Success(matches);
    }

    public async Task<Result<RefundSlipData>> GetSlipAsync(long refundId, CancellationToken cancellationToken = default)
    {
        if (!CurrentUser.Can(ModuleIds.Refunds, ModuleAction.Print))
            return Result<RefundSlipData>.Failure(Errors.Forbidden);

        var refund = await Db.Refunds.AsNoTracking()
            .Include(r => r.Lines).ThenInclude(l => l.PatientRegistrationService).ThenInclude(s => s.Service)
            .Include(r => r.PatientRegistration).ThenInclude(r => r.Patient)
            .Include(r => r.PatientRegistration).ThenInclude(r => r.Company)
            .FirstOrDefaultAsync(r => r.Id == refundId, cancellationToken);
        if (refund is null)
            return Result<RefundSlipData>.Failure(Errors.NotFound("Refund"));

        var by = refund.CreatedByUserId is { } userId
            ? await Db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).FirstOrDefaultAsync(cancellationToken)
            : null;
        var letterhead = await LetterheadAsync(Db, cancellationToken);
        var registration = refund.PatientRegistration;

        return Result<RefundSlipData>.Success(new RefundSlipData(
            letterhead,
            NumberOf(refund.Id),
            LocalTime.ToLocalDate(refund.RefundDate),
            registration.RegistrationCode,
            LocalTime.ToLocalDate(registration.InputDate),
            registration.Patient.PatientCode,
            registration.Patient.PatientName,
            registration.Company?.CompanyName,
            [.. refund.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.PatientRegistrationServiceId)
                .Select(l => new RefundSlipLine(l.PatientRegistrationService.Service.ServiceName, l.PatientRegistrationService.Price, l.Amount))],
            refund.RefundAmount,
            refund.Reason,
            by));
    }

    /// <summary>The company's letterhead as set up under Company Setup (the latest one).</summary>
    internal static async Task<ReportLetterhead> LetterheadAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        var setup = await db.CompanySetups.AsNoTracking().OrderByDescending(c => c.UpdatedAtUtc).ThenByDescending(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        return new ReportLetterhead(setup?.CompanyName ?? string.Empty, setup?.SubCompanyName, setup?.Address, setup?.ContactNumbers, setup?.Email, setup?.Logo);
    }
}
