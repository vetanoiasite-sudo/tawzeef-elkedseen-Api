using Tawzeef.Application.Common;

namespace Tawzeef.Tests.Common;

/// <summary>Confirmed 2026-12-15 (UX review, product owner): a person's own mobile is Egyptian
/// only and always stored as "01XXXXXXXXX", whatever spelling was typed.</summary>
public class EgyptianMobileTests
{
    [Theory]
    [InlineData("01012345678", "01012345678")]
    [InlineData("+201012345678", "01012345678")]
    [InlineData("201112345678", "01112345678")]
    [InlineData("00201212345678", "01212345678")]
    [InlineData("010 1234 5678", "01012345678")]
    [InlineData("015-1234-5678", "01512345678")]
    [InlineData("٠١٠١٢٣٤٥٦٧٨", "01012345678")]
    public void ValidSpellings_BecomeTheOneStoredForm(string typed, string stored)
        => Assert.Equal(stored, EgyptianMobile.Normalize(typed));

    [Theory]
    [InlineData("0125655656656")]   // 13 digits — the real bad row found in the review
    [InlineData("0101234567")]      // 10 digits
    [InlineData("01312345678")]     // 013 is not an Egyptian mobile prefix
    [InlineData("0221234567")]      // Cairo landline
    [InlineData("+966501234567")]   // foreign
    [InlineData("01012a45678")]
    [InlineData("")]
    [InlineData(null)]
    public void AnythingElse_IsRejected(string? typed) => Assert.Null(EgyptianMobile.Normalize(typed));

    // 2026-12-16: the office payment-contact number — a mobile or a landline, never "012".
    [Theory]
    [InlineData("+20 10 1234 5678", "01012345678")]
    [InlineData("02-2123-4567", "0221234567")]   // Cairo
    [InlineData("03 5551234", "035551234")]      // Alexandria
    public void PaymentContact_TakesAMobileOrALandline(string typed, string stored)
        => Assert.Equal(stored, EgyptianMobile.NormalizeMobileOrLandline(typed));

    [Theory]
    [InlineData("012")]
    [InlineData("12345678")]
    [InlineData("01312345678")]
    [InlineData("021234567890")]
    [InlineData("فودافون كاش")]
    public void PaymentContact_RejectsAnythingElse(string typed) => Assert.Null(EgyptianMobile.NormalizeMobileOrLandline(typed));
}
