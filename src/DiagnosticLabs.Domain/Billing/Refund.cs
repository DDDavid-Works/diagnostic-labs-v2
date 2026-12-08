using DiagnosticLabs.Domain.Common;
using DiagnosticLabs.Domain.Registrations;

namespace DiagnosticLabs.Domain.Billing;

/// <summary>
/// Money given back to a patient for tests of a registration that will not be done. The refunded tests (<see cref="Lines"/>) leave the
/// registration's lists (Home, the result forms) but stay on it, so the registration still shows what was sold that day; the refund is
/// reported on the day it was given.
/// </summary>
public class Refund : SoftDeletableEntity
{
    public DateTime RefundDate { get; set; }

    public long PatientRegistrationId { get; set; }

    public PatientRegistration PatientRegistration { get; set; } = null!;

    public string Reason { get; set; } = string.Empty;

    /// <summary>The sum of the lines' amounts, kept on the refund for lists and reports.</summary>
    public decimal RefundAmount { get; set; }

    public ICollection<RefundLine> Lines { get; set; } = [];
}

/// <summary>One refunded test: the registration's service line and the money given back for it.</summary>
public class RefundLine : SoftDeletableEntity
{
    public long RefundId { get; set; }

    public Refund Refund { get; set; } = null!;

    public long PatientRegistrationServiceId { get; set; }

    public PatientRegistrationService PatientRegistrationService { get; set; } = null!;

    public decimal Amount { get; set; }
}
