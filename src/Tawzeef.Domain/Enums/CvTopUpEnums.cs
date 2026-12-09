namespace Tawzeef.Domain.Enums;

/// <summary>JobAdvertisementCvTopUp.Kind (2026-12-09).</summary>
public enum CvTopUpKind : byte
{
    PackageUpgrade = 0,
    ExtraCvs = 1,
}

/// <summary>JobAdvertisementCvTopUp.Status (2026-12-09).</summary>
public enum CvTopUpStatus : byte
{
    Pending = 0,
    Paid = 1,
    Cancelled = 2,
    Rejected = 3,
}
