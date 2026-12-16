namespace Tawzeef.Api.Common;

/// <summary>Named rate-limit policies registered in Program.cs (AddRateLimiter). All per client IP.</summary>
public static class RateLimitPolicies
{
    /// <summary>POST /api/auth/check-availability — 30 requests / 10 minutes.</summary>
    public const string RegistrationAvailability = "registration-availability";

    /// <summary>POST /api/auth/login, otp verify, password/reset — 20 / 10 minutes (confirmed
    /// 2026-12-03: password and OTP guessing was unlimited). Per-account lockout backs this up.</summary>
    public const string AuthAttempts = "auth-attempts";

    /// <summary>POST otp/request + otp/email/request — 10 / 10 minutes, so nobody can flood an
    /// inbox/phone with codes. AuthService also enforces a per-address cooldown.</summary>
    public const string OtpSend = "otp-send";

    /// <summary>POST api/cv-reading/* — 10 / 10 minutes. Each call spends the office's OCR.space
    /// quota (free plan), so one person can't burn it.</summary>
    public const string CvReading = "cv-reading";
}
