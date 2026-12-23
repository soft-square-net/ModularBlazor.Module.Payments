using soft.square.net.WebApi.Modules.Payments.Core.Contracts;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

public sealed record LineDto(string Ref, string Name, int Quantity, long UnitPriceMinor, int TaxRateBasisPoints, long NetMinor, long TaxMinor);

/// <summary>An attempt as the payer sees it. The provider's own reference is not included.</summary>
public sealed record AttemptDto(int Id, string Provider, string Method, string State, string? RedirectUrl, string? VoucherRef, DateTimeOffset? VoucherExpiresAt, DateTimeOffset CreatedAt);

public sealed record RefundDto(int Id, long AmountMinor, string Reason, string State, DateTimeOffset CreatedAt, string RequestedBy, string? DecidedBy, bool InWorkflow = false);

public sealed record IntentDto(string Id, string State, string Currency, long SubtotalMinor, long TaxMinor, long TotalMinor, long RefundedMinor,
    DateTimeOffset ExpiresAt, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, string? ReceiptNumber, bool LatePayment,
    string? DescriptionAr, string? DescriptionEn, PaymentSource Source, IReadOnlyList<LineDto> Lines,
    IReadOnlyList<AttemptDto> Attempts, IReadOnlyList<RefundDto> Refunds, string? UnitPath = null)
{
    public static IntentDto From(PaymentIntent i) => new(i.PublicId, i.State.ToString(), i.Currency, i.SubtotalMinor, i.TaxMinor, i.TotalMinor,
        i.RefundedMinor, i.ExpiresAt, i.CreatedAt, i.PaidAt, i.ReceiptNumber, i.LatePayment, i.DescriptionAr, i.DescriptionEn,
        new PaymentSource(i.SourceModule, i.SourceKind, i.SourceId),
        [.. i.Lines.Select(l => new LineDto(l.Ref, l.Name, l.Quantity, l.UnitPriceMinor, l.TaxRateBasisPoints, l.NetMinor, l.TaxMinor))],
        [.. i.Attempts.Select(a => new AttemptDto(a.Id, a.Provider, a.Method, a.State.ToString(), a.RedirectUrl, a.VoucherRef, a.VoucherExpiresAt, a.CreatedAt))],
        [.. i.Refunds.Select(r => new RefundDto(r.Id, r.AmountMinor, r.Reason, r.State.ToString(), r.CreatedAt, r.RequestedBy, r.DecidedBy, r.WorkflowRunId is not null))],
        i.UnitPath);
}

public sealed record IntentSummaryDto(string Id, string State, string Currency, long TotalMinor, long RefundedMinor, string SourceModule, string SourceKind,
    string SourceId, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, string? ReceiptNumber, bool LatePayment)
{
    public static IntentSummaryDto From(PaymentIntent i) => new(i.PublicId, i.State.ToString(), i.Currency, i.TotalMinor, i.RefundedMinor,
        i.SourceModule, i.SourceKind, i.SourceId, i.CreatedAt, i.PaidAt, i.ReceiptNumber, i.LatePayment);
}

public sealed record IntentPage(IReadOnlyList<IntentSummaryDto> Items, int Page, int PageSize, int Total);

/// <summary>A provider account as an admin sees it: whether a secret is set and its last characters, never the secret.</summary>
public sealed record ProviderAccountDto(string Provider, bool Live, bool Enabled, IReadOnlyList<string> Methods, bool HasSecret, string? SecretHint, DateTimeOffset UpdatedAt);

/// <summary>A provider this host can talk to, and the methods it can take (what the add-provider form offers).</summary>
public sealed record ProviderInfoDto(string Key, IReadOnlyList<string> Methods);

/// <summary>What the checkout page needs to offer: the methods of every enabled provider account.</summary>
public sealed record MethodOption(string Method, string Provider);
