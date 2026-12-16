using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Enums;

namespace Tawzeef.Application.Features.Refunds;

/// <summary>The refund as the payer (company / advertiser) sees it on their own ad (2026-12-16):
/// amount, percent and date only — the transfer image and the staff member's name stay with the
/// office (their download route is office-only).</summary>
public static class PayerRefunds
{
    public static async Task<RefundDto?> LoadAsync(IUnitOfWork uow, AdvertisementKind kind, Guid paymentId, CancellationToken ct)
    {
        var refund = await uow.Repository<AdvertisementRefund>().FindAsync(r => r.Kind == kind && r.PaymentId == paymentId, ct: ct);
        return refund is null ? null : new RefundDto
        {
            Id = refund.Id,
            Amount = refund.Amount,
            Currency = refund.Currency,
            Percent = refund.Percent,
            RefundedAt = refund.RefundedAt,
        };
    }
}
