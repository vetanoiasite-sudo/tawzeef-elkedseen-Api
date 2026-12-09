using Tawzeef.Application.Common;
using Tawzeef.Application.Features.Accounts;

namespace Tawzeef.Application.Features.CvTopUps;

/// <summary>2026-12-09: a company sees more CVs on a paid ad by upgrading its package or buying
/// extra CVs; the office confirms the payment (JobAdvertisementCvTopUp).</summary>
public interface ICvTopUpService
{
    Task<ServiceResult<CvTopUpOptionsDto>> GetForEmployerAsync(Guid userId, Guid adId, CancellationToken ct = default);
    Task<ServiceResult<CvTopUpDto>> RequestAsync(Guid userId, Guid adId, RequestCvTopUpDto dto, CancellationToken ct = default);
    Task<ServiceResult> CancelAsync(Guid userId, Guid topUpId, CancellationToken ct = default);

    Task<ServiceResult<IReadOnlyList<CvTopUpDto>>> ListForOfficeAsync(Guid officeId, Guid adId, CancellationToken ct = default);
    Task<ServiceResult<CvTopUpDto>> ConfirmAsync(
        Guid officeId, Guid reviewerId, Guid topUpId,
        Stream receiptContent, string receiptFileName, string receiptContentType, long receiptFileSizeBytes,
        CancellationToken ct = default);
    Task<ServiceResult<CvTopUpDto>> RejectAsync(Guid officeId, Guid reviewerId, Guid topUpId, string reason, CancellationToken ct = default);
    Task<ServiceResult<AccountsReceiptFileDto>> GetReceiptAsync(Guid officeId, Guid topUpId, CancellationToken ct = default);

    Task<ServiceResult<ExtraCvPriceDto>> GetExtraCvPriceAsync(Guid officeId, CancellationToken ct = default);
    Task<ServiceResult<ExtraCvPriceDto>> SetExtraCvPriceAsync(Guid officeId, ExtraCvPriceDto dto, CancellationToken ct = default);
}
