namespace Tawzeef.Domain.Enums;

public enum OfficeDecisionTargetType : byte
{
    JobSeeker = 0,
    Employer = 1,

    /// <summary>2026-12-10: an Excel download (OfficeDecisionType.Downloaded); TargetId is empty.</summary>
    ExcelFile = 2,
}
