using DiagnosticLabs.Domain.Common;
using DiagnosticLabs.Domain.Patients;
using DiagnosticLabs.Domain.Registrations;

namespace DiagnosticLabs.Domain.Lab;

public enum LabReportType
{
    StoolFecalysis = 1,
    Urinalysis = 2,
    Hematology = 3,
    Immunology = 4,
    Serology = 5,
    PregnancyTest = 6,
    ClinicalChemistry = 7,
    ClinicalChemistry1 = 8,
    ClinicalChemistry2 = 9,
    MedicalExamination = 10,
    AnnualPhysicalExam = 12,
    PhysicalExamination = 13,
    ClinicalMicroscopy = 14,

    /// <summary>A form made in the Custom Lab Form designer; which form is found through its <c>CustomFormReport</c>.</summary>
    CustomForm = 15,

    /// <summary>The two-page Medical Examination Report (applicant history, physical examination, laboratory results, classification).</summary>
    MedicalExamReport = 16,

    /// <summary>The Chest X-ray Radiologic Report (exam, findings, impression), signed by the radiologist.</summary>
    ChestXray = 17,
}

/// <summary>
/// The header shared by every lab report. The type-specific result fields live in a 1:1 detail
/// table (see <see cref="LabReportDetail"/> and the classes in <c>Lab.Reports</c>).
/// Patient fields are a snapshot taken when the report was issued.
/// </summary>
public class LabReport : SoftDeletableEntity
{
    public LabReportType ReportType { get; set; }

    /// <summary>Null for a stray result printed for someone who is not a registered patient.</summary>
    public long? PatientId { get; set; }

    public Patient? Patient { get; set; }

    /// <summary>Null when the result was not made from a registration (legacy data, or a stray result printed on request).</summary>
    public long? PatientRegistrationId { get; set; }

    public PatientRegistration? PatientRegistration { get; set; }

    public string PatientCode { get; set; } = string.Empty;

    public string PatientName { get; set; } = string.Empty;

    public string? Age { get; set; }

    public string? Sex { get; set; }

    public string? CompanyOrPhysician { get; set; }

    public DateTime DateRequested { get; set; }

    public string? Remarks { get; set; }

    public string? MedicalTechnologist { get; set; }

    public string? Pathologist { get; set; }

    /// <summary>The licence numbers of the two signatories, copied when they were picked so a printout never changes later.</summary>
    public string? MedicalTechnologistLicense { get; set; }

    public string? PathologistLicense { get; set; }

    /// <summary>The second medical technologist, for the forms signed by two (the licence is copied the same way as the others).</summary>
    public string? MedicalTechnologist2 { get; set; }

    public string? MedicalTechnologist2License { get; set; }

    public LabReportPhoto? Photo { get; set; }
}

public class LabReportPhoto
{
    public long LabReportId { get; set; }

    public byte[] Content { get; set; } = [];

    public string? ContentType { get; set; }
}

/// <summary>Base of the per-type result classes; shares its key with <see cref="LabReport"/>.</summary>
public abstract class LabReportDetail
{
    public long LabReportId { get; set; }

    public LabReport LabReport { get; set; } = null!;
}
