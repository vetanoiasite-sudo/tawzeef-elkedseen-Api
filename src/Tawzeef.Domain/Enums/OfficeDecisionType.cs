namespace Tawzeef.Domain.Enums;

public enum OfficeDecisionType : byte
{
    Suspend = 0,
    Reinstate = 1,
    StopCooperation = 2,
    ResumeCooperation = 3,

    /// <summary>2026-12-10: someone downloaded an Excel file (TargetType ExcelFile) — the files
    /// carry personal data, so every download is on record. Reason = which list / report.</summary>
    Downloaded = 4,
}
