using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;

namespace Charkhoone.Api.Identity;

// No HTTP endpoint. Claims are committed before outbound I/O, so a crash or
// indeterminate provider response can never cause an automatic duplicate SMS.
public sealed class CustomerStatusSmsDispatcher(IServiceProvider services, IConfiguration configuration,
    ILogger<CustomerStatusSmsDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var key = configuration["CustomerStatusSms:ApiKey"];
        var realm = configuration["IdentityOtp:Realm"];
        if (!configuration.GetValue<bool>("IdentityOtp:Enabled") ||
            !TryConfiguration(configuration, out var template, out var since) ||
            services.GetService<NpgsqlDataSource>() is not { } db ||
            services.GetService<PostgresVerifiedMobileRegistry>() is not { } registry || realm is null || key is null)
        {
            logger.LogWarning("Customer status SMS disabled: required independent template, valid activation time, realm or verified registry is missing.");
            return;
        }
        using var transport = new CustomerStatusSmsTransport(new HttpClient(new SocketsHttpHandler
        { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 16 * 1024 }, key, template);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var item = await ClaimAsync(db, since, stoppingToken);
                if (item is null)
                {
                    await ExpirePendingAsync(db, since, stoppingToken);
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                    continue;
                }
                long? messageId = null;
                var state = "Skipped";
                try
                {
                    var status = StatusText(item.Kind, item.Status);
                    if (status is not null && await StillRelevantAsync(db, item, stoppingToken) &&
                        await registry.FindRegisteredCustomerMobileAsync(realm, item.Subject, stoppingToken) is { } mobile)
                    {
                        var category = item.Kind == "Contract" ? "قرارداد" : item.Role == "Owner" ? "دریافت" : "پرداخت";
                        state = "Unconfirmed";
                        messageId = await transport.SendAsync(mobile, category, status, stoppingToken);
                        if (messageId.HasValue) state = "Accepted";
                    }
                }
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
                {
                    state = "Unconfirmed";
                    logger.LogWarning("Customer status SMS attempt could not be confirmed; automatic retry suppressed.");
                }
                await FinishAsync(db, item.Id, state, messageId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                // Provider and connection exceptions may contain credentials or phone numbers.
                logger.LogWarning("Customer status SMS dispatch unavailable; checking for new events later.");
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
        }
    }

    internal static bool TryConfiguration(IConfiguration config, out int templateId, out DateTimeOffset since)
    {
        templateId = 0; since = default;
        var key = config["CustomerStatusSms:ApiKey"];
        return !string.IsNullOrWhiteSpace(key) && key.All(c => c > 32 && c < 127) &&
            int.TryParse(config["CustomerStatusSms:TemplateId"], out templateId) && templateId > 0 &&
            int.TryParse(config["IdentityMessaging:SmsIr:TemplateId"], out var otpTemplate) && otpTemplate > 0 && templateId != otpTemplate &&
            DateTimeOffset.TryParseExact(config["CustomerStatusSms:FromUtc"], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out since) && since > DateTimeOffset.UnixEpoch;
    }

    internal sealed record Notice(Guid Id, string Kind, Guid Source, Guid Contract, Guid User, string Subject, string Role, string Status, DateTimeOffset OccurredAt);

    internal static async Task<Notice?> ClaimAsync(NpgsqlDataSource db, DateTimeOffset since, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        // Single statement commits claim in autocommit. Older events are never sent
        // merely because the feature is first enabled or a server is restored.
        await using var command = new NpgsqlCommand("""
            UPDATE public.customer_status_sms AS q SET state='Attempted',processed_at=clock_timestamp()
            WHERE q.id=(SELECT id FROM public.customer_status_sms WHERE state='Pending'
                AND occurred_at >= @since AND occurred_at >= clock_timestamp()-interval '24 hours'
                ORDER BY occurred_at,id FOR UPDATE SKIP LOCKED LIMIT 1)
            RETURNING id,source_kind,source_id,contract_id,recipient_user_id,subject,recipient_role,target_status,occurred_at
            """, connection);
        command.Parameters.AddWithValue("since", since);
        await using var r = await command.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new Notice(r.GetGuid(0),r.GetString(1),r.GetGuid(2),r.GetGuid(3),r.GetGuid(4),r.GetString(5),r.GetString(6),r.GetString(7),r.GetFieldValue<DateTimeOffset>(8));
    }

    internal static async Task<bool> StillRelevantAsync(NpgsqlDataSource db, Notice n, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (
              SELECT 1 FROM public.lease_contracts c JOIN public.users u ON u."Id"=@user
              WHERE c."Id"=@contract AND u."OidcSubject"=@subject AND
                ((@role='Owner' AND c."OwnerUserId"=u."Id") OR (@role='Tenant' AND c."TenantUserId"=u."Id"))
                AND NOT EXISTS (SELECT 1 FROM public.customer_status_sms n WHERE n.source_kind=@kind AND n.source_id=@source
                    AND n.recipient_user_id=@user AND n.occurred_at>@occurred)
                AND ((@kind='Contract' AND c."Id"=@source AND c."Status"=@status) OR
                     (@kind='Payment' AND EXISTS (SELECT 1 FROM public.payment_instructions p
                        JOIN public.monthly_obligation_components m ON m."PaymentInstructionId"=p."Id" AND m."MonthlyObligationId"=p."ObligationId"
                        JOIN public.monthly_obligations o ON o."Id"=m."MonthlyObligationId" AND o."ContractId"=c."Id"
                        WHERE p."Id"=@source AND p."Status"=@status
                          -- Financial activity is unresolved if an external transaction is Unknown,
                          -- even if the payment instruction itself says Succeeded. Suppress stale success.
                          AND (@status<>'Succeeded' OR NOT EXISTS (SELECT 1 FROM public.external_transactions e
                              WHERE e."AggregateType"='PaymentInstruction' AND e."AggregateId"=p."Id" AND e."Status"='Unknown'))
                          AND ((@role='Owner' AND m."Kind"='OwnerPayment') OR (@role='Tenant' AND m."Kind"='BankInterest')))))
            )
            """, connection);
        command.Parameters.AddWithValue("user", n.User); command.Parameters.AddWithValue("contract", n.Contract);
        command.Parameters.AddWithValue("subject", n.Subject); command.Parameters.AddWithValue("role", n.Role);
        command.Parameters.AddWithValue("kind", n.Kind); command.Parameters.AddWithValue("source", n.Source);
        command.Parameters.AddWithValue("occurred", n.OccurredAt); command.Parameters.AddWithValue("status", n.Status);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    // Keep stale queue rows as audit evidence; no customer notices are archived
    // by destructive deletion. Bounded idle cleanup removes them from the pending index.
    internal static async Task<int> ExpirePendingAsync(NpgsqlDataSource db, DateTimeOffset since, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            UPDATE public.customer_status_sms SET state='Skipped',processed_at=clock_timestamp()
            WHERE id IN (SELECT id FROM public.customer_status_sms WHERE state='Pending'
                AND (occurred_at<@since OR occurred_at<clock_timestamp()-interval '24 hours')
                ORDER BY occurred_at,id FOR UPDATE SKIP LOCKED LIMIT 250)
            """, connection);
        command.Parameters.AddWithValue("since", since);
        return await command.ExecuteNonQueryAsync(ct);
    }

    internal static async Task FinishAsync(NpgsqlDataSource db, Guid id, string state, long? messageId, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            UPDATE public.customer_status_sms SET state=@state,provider_message_id=@message,processed_at=clock_timestamp()
            WHERE id=@id AND state='Attempted'
            """, connection);
        command.Parameters.AddWithValue("state", state); command.Parameters.AddWithValue("id", id);
        command.Parameters.Add("message",NpgsqlTypes.NpgsqlDbType.Bigint).Value=(object?)messageId ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(ct);
    }

    internal static string? StatusText(string kind, string status) => (kind,status) switch
    {
        ("Contract","AwaitingFunding") => "در انتظار تأمین مالی",
        ("Contract","AwaitingCompletion") => "در انتظار تکمیل",
        ("Contract","Active") => "فعال",
        ("Contract","SettlementPending") => "در انتظار تسویه",
        ("Contract","Settled") => "تسویه شده",
        ("Contract","CancellationPending") => "در انتظار فسخ",
        ("Contract","Cancelled") => "فسخ شده",
        ("Payment","Pending") => "در انتظار نتیجه",
        ("Payment","Succeeded") => "موفق",
        ("Payment","Failed") => "ناموفق",
        ("Payment","Unknown") => "نتیجه نامشخص",
        ("Payment","ReconciliationRequired") => "نیازمند تطبیق مالی",
        ("Payment","ArrearsBlocked") => "متوقف به علت معوقه",
        ("Payment","Reversed") => "برگشت خورده",
        _ => null,
    };
}

public sealed class CustomerStatusSmsTransport(HttpClient client, string key, int template) : IDisposable
{
    public async Task<long?> SendAsync(string mobile, string category, string status, CancellationToken ct)
    {
        if (mobile.Length!=11 || !mobile.StartsWith("09",StringComparison.Ordinal) || !mobile.All(char.IsAsciiDigit) ||
            category is not ("قرارداد" or "دریافت" or "پرداخت") || status.Length is <1 or >40 || status.Any(char.IsControl)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Post,"https://api.sms.ir/v1/send/verify")
        {
            Content = JsonContent.Create(new { mobile,templateId=template,parameters=new[]{new{name="TYPE",value=category},new{name="STATUS",value=status}} }),
        };
        request.Headers.Add("X-API-KEY",key);
        using var response = await client.SendAsync(request,ct);
        if (!response.IsSuccessStatusCode) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream,cancellationToken:ct);
        var root=document.RootElement;
        return root.ValueKind==JsonValueKind.Object && root.TryGetProperty("status",out var s) && s.ValueKind==JsonValueKind.Number && s.TryGetInt32(out var code) && code==1 &&
            root.TryGetProperty("data",out var data) && data.ValueKind==JsonValueKind.Object && data.TryGetProperty("messageId",out var message) && message.ValueKind==JsonValueKind.Number &&
            message.TryGetInt64(out var id)&&id>0 ? id : null;
    }
    public void Dispose()=>client.Dispose();
}
