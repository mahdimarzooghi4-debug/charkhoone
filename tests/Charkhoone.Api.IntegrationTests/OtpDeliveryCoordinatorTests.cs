using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OtpDeliveryCoordinatorTests
{
    [Fact]
    public async Task RealPostgres_DeliveryOnlyAfterAdmission_AndVerificationOnlyAfterAcknowledgement()
    {
        var baseConnection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(baseConnection);
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var cmd = new NpgsqlCommand(sql, setup)) await cmd.ExecuteNonQueryAsync();

        using var kernelA = new OtpChallengeKernel("test-key", new byte[32]);
        using var kernelB = new OtpChallengeKernel("test-key", new byte[32]);
        var transport = new CheckingTransport(source);
        var a = new OtpDeliveryCoordinator(new PostgresOtpChallengeStore(source, kernelA), transport);
        var b = new OtpDeliveryCoordinator(new PostgresOtpChallengeStore(source, kernelB), transport);
        var binding = new OtpBinding("test-realm", "web", "session-a", OtpPurpose.Login,
            "subject-a", "09120000000");

        Assert.Equal(OtpDeliveryStatus.NotAdmitted, (await a.IssueAsync(binding)).Status);
        Assert.Equal(0, transport.Calls);
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await cmd.ExecuteNonQueryAsync();

        var results = await Task.WhenAll(a.IssueAsync(binding), b.IssueAsync(binding));
        var accepted = Assert.Single(results.Where(r => r.Status == OtpDeliveryStatus.AwaitingCode));
        Assert.Single(results.Where(r => r.Status == OtpDeliveryStatus.NotAdmitted));
        Assert.Equal(1, transport.Calls);
        Assert.Equal(1L, accepted.Revision);
        Assert.NotNull(accepted.ChallengeId);
        Assert.Equal(binding.Mobile, transport.Mobile);
        Assert.Equal(6, transport.Code!.Length);
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(accepted.ChallengeId!.Value,
            1, binding with { AuthenticationSessionId = "foreign" }, transport.Code));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted, await b.VerifyAsync(accepted.ChallengeId.Value,
            1, binding, transport.Code));
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(accepted.ChallengeId.Value,
            2, binding, transport.Code));

        // A positive-looking provider status without a positive message ID is not accepted.
        transport.Result = new(OtpSmsStatus.Accepted);
        var second = binding with { AuthenticationSessionId = "session-b", Mobile = "09120000001" };
        var uncertain = await a.IssueAsync(second);
        Assert.Equal(OtpDeliveryStatus.SendUnconfirmed, uncertain.Status);
        Assert.Equal(OtpStoreResult.Rejected, await b.VerifyAsync(uncertain.ChallengeId!.Value,
            1, second, transport.Code));
        Assert.Equal(OtpDeliveryStatus.NotAdmitted,
            (await b.ResendAsync(uncertain.ChallengeId.Value, 1, second)).Status);
        Assert.Equal(2, transport.Calls);

        // A lost transport response leaves the committed challenge pending, never verifiable.
        transport.ThrowAfterCapture = true;
        var third = binding with { AuthenticationSessionId = "session-c", Mobile = "09120000002" };
        await Assert.ThrowsAsync<HttpRequestException>(() => a.IssueAsync(third));
        Assert.Equal(OtpDeliveryStatus.NotAdmitted, (await b.IssueAsync(third)).Status);
        Assert.Equal(3, transport.Calls);
        await using var read = new NpgsqlCommand(
            "SELECT id, state, revision FROM identity_otp.challenges WHERE auth_session_id = 'session-c'", setup);
        Guid pendingId;
        await using (var reader = await read.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            pendingId = reader.GetGuid(0);
            Assert.Equal("PendingSend", reader.GetString(1));
            Assert.Equal(0L, reader.GetInt64(2));
        }
        Assert.Equal(OtpStoreResult.Rejected, await b.VerifyAsync(pendingId, 0, third, transport.Code));
        Assert.Equal(OtpDeliveryStatus.NotAdmitted, (await b.ResendAsync(pendingId, 0, third)).Status);
        Assert.Equal(3, transport.Calls);
    }

    private sealed class CheckingTransport(NpgsqlDataSource source) : IOtpSmsTransport
    {
        private int calls;
        public int Calls => calls;
        public string? Mobile { get; private set; }
        public string? Code { get; private set; }
        public OtpSmsResult Result { get; set; } = new(OtpSmsStatus.Accepted, 123);
        public bool ThrowAfterCapture { get; set; }

        public async Task<OtpSmsResult> SendAsync(string mobile, string code, CancellationToken ct = default)
        {
            Interlocked.Increment(ref calls);
            Mobile = mobile;
            Code = code;
            // A separate physical transaction must already see the admitted challenge.
            await using var connection = await source.OpenConnectionAsync(ct);
            await using var check = new NpgsqlCommand("""
                SELECT count(*) FROM identity_otp.challenges
                WHERE mobile = @mobile AND state = 'PendingSend' AND revision = 0
                """, connection);
            check.Parameters.AddWithValue("mobile", mobile);
            Assert.Equal(1L, await check.ExecuteScalarAsync(ct));
            if (ThrowAfterCapture) throw new HttpRequestException("Synthetic lost provider response");
            return Result;
        }
    }
}
