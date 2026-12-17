using Charkhoone.Application.IdentityMessaging;
using Xunit;

namespace Charkhoone.Infrastructure.Tests;

public sealed class OtpChallengeKernelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);
    private static readonly OtpBinding Binding = new("test-realm", "test-web", "auth-session-a",
        OtpPurpose.Login, "subject-a", "09120000000");
    private static readonly OtpChallengePolicy Policy = new(6, TimeSpan.FromMinutes(2), 3);
    private static OtpChallengeKernel Kernel() => new("test-key-v1", new byte[32]);
    private static OtpChallenge Acknowledge(OtpChallengeKernel kernel, IssuedOtpChallenge issued) =>
        kernel.RecordSend(issued.Challenge, 0, new(OtpSmsStatus.Accepted, 123), Now).Challenge;

    [Fact]
    public void PositiveAcknowledgement_Required_AndConsumeOnlyOnce()
    {
        using var kernel = Kernel();
        var issued = kernel.Issue(Binding, Policy, Now);
        Assert.Equal(6, issued.Code.Length);
        Assert.All(issued.Code, c => Assert.True(char.IsAsciiDigit(c)));
        Assert.Equal(OtpTransitionResult.Rejected, kernel.Verify(issued.Challenge, 0, Binding, issued.Code, Now).Result);
        var ready = Acknowledge(kernel, issued);
        var consumed = kernel.Verify(ready, 1, Binding, issued.Code, Now);
        Assert.Equal(OtpTransitionResult.ConsumeCandidate, consumed.Result);
        Assert.Equal(OtpChallengeState.Consumed, consumed.Challenge.State);
        Assert.Equal(2, consumed.Challenge.Revision);
        Assert.Equal(OtpTransitionResult.Stale, kernel.Verify(consumed.Challenge, 1, Binding, issued.Code, Now).Result);
        Assert.Equal(OtpTransitionResult.Rejected, kernel.Verify(consumed.Challenge, 2, Binding, issued.Code, Now).Result);
    }

    [Theory]
    [InlineData(OtpSmsStatus.Unconfirmed, null)]
    [InlineData(OtpSmsStatus.Unavailable, null)]
    [InlineData(OtpSmsStatus.Accepted, null)]
    [InlineData(OtpSmsStatus.Accepted, 0L)]
    public void MissingProviderEvidence_IsTerminal(OtpSmsStatus status, long? id)
    {
        using var kernel = Kernel();
        var issued = kernel.Issue(Binding, Policy, Now);
        var result = kernel.RecordSend(issued.Challenge, 0, new(status, id), Now);
        Assert.Equal(OtpChallengeState.SendUnconfirmed, result.Challenge.State);
        Assert.Equal(OtpTransitionResult.Rejected, kernel.Verify(result.Challenge, 1, Binding, issued.Code, Now).Result);
        Assert.Equal(OtpTransitionResult.Rejected, kernel.RecordSend(result.Challenge, 1, new(OtpSmsStatus.Accepted, 123), Now).Result);
    }

    [Fact]
    public void DifferentPurposeSubjectSessionClientRealmOrMobile_Rejected()
    {
        using var kernel = Kernel();
        var issued = kernel.Issue(Binding, Policy, Now);
        var ready = Acknowledge(kernel, issued);
        foreach (var other in new[]
        {
            Binding with { Purpose = OtpPurpose.PasswordRecovery },
            Binding with { Subject = "subject-b" },
            Binding with { AuthenticationSessionId = "auth-session-b" },
            Binding with { ClientId = "test-mobile" },
            Binding with { Realm = "different-realm" },
            Binding with { Mobile = "09120000001" },
        })
        {
            Assert.Equal(OtpTransitionResult.Rejected, kernel.Verify(ready, 1, other, issued.Code, Now).Result);
        }
    }

    [Fact]
    public void InvalidFormatCountsAndExhaustionIsTerminal()
    {
        using var kernel = Kernel();
        var issued = kernel.Issue(Binding, Policy, Now);
        var ready = Acknowledge(kernel, issued);
        for (var i = 0; i < Policy.MaxAttempts; i++)
        {
            var r = kernel.Verify(ready, ready.Revision, Binding, "bad", Now);
            ready = r.Challenge;
            Assert.Equal(i + 1, ready.Attempts);
            Assert.Equal(i + 1 == Policy.MaxAttempts ? OtpTransitionResult.Exhausted : OtpTransitionResult.Incorrect, r.Result);
        }
        Assert.Equal(OtpTransitionResult.Rejected, kernel.Verify(ready, ready.Revision, Binding, issued.Code, Now).Result);
    }

    [Fact]
    public void ExpiryBoundaryAndStaleRevisionFailClosed()
    {
        using var kernel = Kernel();
        var issued = kernel.Issue(Binding, Policy, Now);
        var ready = Acknowledge(kernel, issued);
        Assert.Equal(OtpTransitionResult.Stale, kernel.Verify(ready, 0, Binding, issued.Code, Now).Result);
        Assert.Equal(OtpTransitionResult.Expired, kernel.Verify(ready, 1, Binding, issued.Code, ready.ExpiresAt).Result);
        Assert.Equal(OtpTransitionResult.Expired, kernel.RecordSend(issued.Challenge, 0,
            new(OtpSmsStatus.Accepted, 123), issued.Challenge.ExpiresAt).Result);
    }

    [Fact]
    public void KeyIdAndKeyBytesMustMatch()
    {
        using var original = Kernel();
        var issued = original.Issue(Binding, Policy, Now);
        var ready = Acknowledge(original, issued);
        using var otherId = new OtpChallengeKernel("different-key", new byte[32]);
        using var otherKey = new OtpChallengeKernel("test-key-v1", Enumerable.Repeat((byte)1, 32).ToArray());
        Assert.Equal(OtpTransitionResult.Rejected, otherId.Verify(ready, 1, Binding, issued.Code, Now).Result);
        Assert.Equal(OtpTransitionResult.Incorrect, otherKey.Verify(ready, 1, Binding, issued.Code, Now).Result);
    }

    [Fact]
    public void RegistrationHasNoExistingSubject_OtherPurposesRequireSubject()
    {
        using var kernel = Kernel();
        Assert.Throws<ArgumentException>(() => kernel.Issue(Binding with { Subject = null }, Policy, Now));
        Assert.Throws<ArgumentException>(() => kernel.Issue(Binding with { Purpose = OtpPurpose.Registration }, Policy, Now));
        Assert.Null(kernel.Issue(Binding with { Purpose = OtpPurpose.Registration, Subject = null }, Policy, Now).Challenge.Binding.Subject);
    }

    [Fact]
    public void PolicyAndMacKeyMustBeExplicitAndValid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OtpChallengePolicy(5, TimeSpan.FromMinutes(2), 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OtpChallengePolicy(6, TimeSpan.Zero, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 0));
        Assert.Throws<ArgumentException>(() => new OtpChallengeKernel("short-key", new byte[31]));
    }
}
