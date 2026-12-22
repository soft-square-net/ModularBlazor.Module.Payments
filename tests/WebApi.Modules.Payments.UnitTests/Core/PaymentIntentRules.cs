using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Core;

/// <summary>The payment's rules: totals and rounding, forward-only states, late money, refund limits. No database.</summary>
public class PaymentIntentRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static PaymentIntent Make(long unit = 10_000, int qty = 1, int tax = 0, DateTimeOffset? expires = null) =>
        PaymentIntent.Create("user-1", "realestate", "deposit", "42", "EGP", [("L1", "Deposit", qty, unit, tax)], "key-1", "عربون", "Deposit", null, expires, Now);

    private static PaymentIntent WithAttempt(out PaymentAttempt attempt, string reference = "ref-1")
    {
        var intent = Make();
        attempt = intent.BeginAttempt("fake", PaymentMethods.Card, Now);
        intent.RecordProviderResult(attempt, reference, "/pay", null, null, Now);
        return intent;
    }

    [Fact]
    public void TotalsAreIntegersInMinorUnitsWithTaxPerLineRoundedHalfUp()
    {
        // 3 x 19.99 EGP = 59.97; 14 % = 8.3958 -> 8.40 EGP (840 piasters)
        var intent = PaymentIntent.Create("u", "m", "k", "1", "EGP", [("A", "Item", 3, 1999, 1400)], "k1", null, null, null, null, Now);

        intent.SubtotalMinor.ShouldBe(5997);
        intent.TaxMinor.ShouldBe(840);
        intent.TotalMinor.ShouldBe(6837);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ARequestWithoutAPositiveTotalIsRefused(long unit) =>
        Should.Throw<DomainException>(() => Make(unit));

    [Fact]
    public void AnUnknownCurrencyIsRefused() =>
        Should.Throw<DomainException>(() => PaymentIntent.Create("u", "m", "k", "1", "XYZ", [("A", "Item", 1, 100, 0)], "k1", null, null, null, null, Now));

    [Fact]
    public void ASucceededReportMarksPaidWithAReceiptAndIsIdempotent()
    {
        var intent = WithAttempt(out _);

        intent.ApplySucceeded("ref-1", 10_000, "EGP", "approved", Now).ShouldBe(ApplyOutcome.Applied);
        intent.State.ShouldBe(IntentState.Succeeded);
        intent.PaidAt.ShouldBe(Now);
        intent.ReceiptNumber.ShouldStartWith("R-2026-");
        intent.ApplySucceeded("ref-1", 10_000, "EGP", "approved", Now).ShouldBe(ApplyOutcome.Duplicate);
    }

    [Fact]
    public void AWrongAmountOrCurrencyIsAMismatchAndChangesNothing()
    {
        var intent = WithAttempt(out _);

        intent.ApplySucceeded("ref-1", 9_999, "EGP", null, Now).ShouldBe(ApplyOutcome.Mismatch);
        intent.ApplySucceeded("ref-1", 10_000, "USD", null, Now).ShouldBe(ApplyOutcome.Mismatch);
        intent.State.ShouldBe(IntentState.AwaitingPayer);
    }

    [Fact]
    public void ALateFailedReportNeverUndoesASuccess()
    {
        var intent = WithAttempt(out _);
        intent.ApplySucceeded("ref-1", 10_000, "EGP", null, Now);

        intent.ApplyFailed("ref-1", "declined", Now).ShouldBe(ApplyOutcome.Ignored);
        intent.State.ShouldBe(IntentState.Succeeded);
    }

    [Fact]
    public void AnUnknownProviderReferenceIsReported()
    {
        var intent = WithAttempt(out _);
        intent.ApplySucceeded("other", 10_000, "EGP", null, Now).ShouldBe(ApplyOutcome.UnknownAttempt);
    }

    [Fact]
    public void MoneyThatArrivesAfterExpiryIsAcceptedAndFlagged()
    {
        var intent = WithAttempt(out _);
        var later = Now.AddHours(2);
        intent.Expire(later).ShouldBeTrue();
        intent.State.ShouldBe(IntentState.Expired);

        intent.ApplySucceeded("ref-1", 10_000, "EGP", null, later).ShouldBe(ApplyOutcome.Applied);

        intent.State.ShouldBe(IntentState.Succeeded);
        intent.LatePayment.ShouldBeTrue();
    }

    [Fact]
    public void AFailedAttemptLeavesThePayerAnotherTryUntilExpiry()
    {
        var intent = WithAttempt(out _);
        intent.ApplyFailed("ref-1", "declined", Now).ShouldBe(ApplyOutcome.Applied);
        intent.State.ShouldBe(IntentState.Failed);

        var second = intent.BeginAttempt("fake", PaymentMethods.Meeza, Now.AddMinutes(1));
        second.State.ShouldBe(AttemptState.Started);
        intent.State.ShouldBe(IntentState.AwaitingPayer);
    }

    [Fact]
    public void StartingANewAttemptAbandonsTheOpenOne()
    {
        var intent = WithAttempt(out var first);
        intent.BeginAttempt("fake", PaymentMethods.Fawry, Now.AddMinutes(1));
        first.State.ShouldBe(AttemptState.Abandoned);
    }

    [Fact]
    public void ACancelledOrPaidPaymentTakesNoNewAttempt()
    {
        var cancelled = Make();
        cancelled.Cancel(Now);
        Should.Throw<DomainException>(() => cancelled.BeginAttempt("fake", PaymentMethods.Card, Now));

        var paid = WithAttempt(out _);
        paid.ApplySucceeded("ref-1", 10_000, "EGP", null, Now);
        Should.Throw<DomainException>(() => paid.BeginAttempt("fake", PaymentMethods.Card, Now));
        Should.Throw<DomainException>(() => paid.Cancel(Now));
    }

    [Fact]
    public void RefundsNeverExceedWhatWasPaid()
    {
        var intent = WithAttempt(out _);
        intent.ApplySucceeded("ref-1", 10_000, "EGP", null, Now);

        var first = intent.RequestRefund(4_000, "damaged", "admin", Now);
        intent.CompleteRefund(first, "rf-1", Now);
        intent.RefundedMinor.ShouldBe(4_000);
        intent.RefundableMinor.ShouldBe(6_000);

        Should.Throw<DomainException>(() => intent.RequestRefund(6_001, "too much", "admin", Now));
        var second = intent.RequestRefund(6_000, "rest", "admin", Now);
        intent.FailRefund(second, Now); // a failed refund frees the amount again
        intent.RefundableMinor.ShouldBe(6_000);
    }

    [Fact]
    public void ARefundNeedsADifferentApproverAndTheTransactionIdIsKept()
    {
        var intent = WithAttempt(out _);
        intent.ApplySucceeded("ref-1", 10_000, "EGP", null, Now, "txn-77");
        intent.Attempts.Single().ProviderTxnRef.ShouldBe("txn-77");

        var refund = intent.RequestRefund(1_000, "damaged", "admin", Now);
        Should.Throw<DomainException>(() => intent.ApproveRefund(refund, "admin"));
        intent.ApproveRefund(refund, "boss");
        intent.ApproveRefund(refund, "boss2"); // a retry keeps the first approver
        refund.DecidedBy.ShouldBe("boss");

        intent.RejectRefund(intent.RequestRefund(500, "x", "admin", Now), "boss", Now);
        Should.Throw<DomainException>(() => intent.ApproveRefund(refund, ""));
        intent.CompleteRefund(refund, "rf", Now);
        Should.Throw<DomainException>(() => intent.RejectRefund(refund, "boss", Now));
        Should.Throw<DomainException>(() => intent.ApproveRefund(refund, "boss"));
    }

    [Fact]
    public void OnlyAPaidPaymentCanBeRefunded() =>
        Should.Throw<DomainException>(() => Make().RequestRefund(100, "x", "admin", Now));

    [Fact]
    public void TheSameRequestIsRecognisedForIdempotency()
    {
        var intent = Make();
        intent.SameRequest("realestate", "deposit", "42", "EGP", 10_000).ShouldBeTrue();
        intent.SameRequest("realestate", "deposit", "43", "EGP", 10_000).ShouldBeFalse();
        intent.SameRequest("realestate", "deposit", "42", "EGP", 10_001).ShouldBeFalse();
    }
}
