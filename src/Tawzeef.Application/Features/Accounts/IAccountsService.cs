using Tawzeef.Application.Common;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Accounts;

/// <summary>The office's own "الحسابات المالية" ledger — job-ad and commercial-ad payments in,
/// refunds out — office-scoped only (2026-11-25 product decision: no cross-office rollup).</summary>
public interface IAccountsService
{
    Task<ServiceResult<PagedResult<AccountsPaymentListItemDto>>> SearchAsync(
        Guid officeId, AccountsQueryDto query, CancellationToken ct = default);

    Task<ServiceResult<AccountsMonthSummaryDto>> GetMonthSummaryAsync(
        Guid officeId, int? year, int? month, int? day, CancellationToken ct = default);

    Task<ServiceResult<AccountsReceiptFileDto>> GetReceiptAsync(
        Guid officeId, Guid paymentId, AdvertisementKind kind, CancellationToken ct = default);

    /// <summary>Every money movement of the office between two UTC instants (end exclusive) —
    /// the ledger behind SearchAsync, also used by the Excel report (2026-12-10).</summary>
    Task<List<AccountsPaymentListItemDto>> LoadLedgerAsync(Guid officeId, DateTime start, DateTime end, CancellationToken ct);
}
