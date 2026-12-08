namespace DiagnosticLabs.Domain.Lab.Reports;

/// <summary>
/// The Chest X-ray Radiologic Report, as on the client's printed sheet: a file number of its own, the examination done ("Chest X-ray PA"), the
/// findings and the impression. The radiologist who signs it is the report's <see cref="LabReport.Pathologist"/> (picked from the Radiologist list);
/// the patient header lives on <see cref="LabReport"/>.
/// </summary>
public class ChestXrayReport : LabReportDetail
{
    /// <summary>The X-ray file number, typed per result (not the patient code nor the registration number).</summary>
    public string? FileNo { get; set; }

    public string? Examination { get; set; }

    public string? Findings { get; set; }

    public string? Impression { get; set; }
}
