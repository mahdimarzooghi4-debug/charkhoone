using System.Security.Cryptography;
using System.Text;
using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.Payments;

/// <summary>
/// A trusted implementation must independently read the existing authenticated,
/// scope-exact account-enrollment authorization and provider-issued opaque query
/// reference in the supplied transaction. Revocation likewise requires an exact
/// authoritative decision, not a caller-supplied party id. It cannot grant an
/// account by a name, raw IBAN/card, ordinary document/evidence grant, or
/// unverified account input. No production implementation is supplied here.
/// </summary>
public interface IEfProviderPaymentAccountAuthority
{
    Task<ProviderAccountEnrollment?> ReadAuthorizedEnrollmentAsync(CharkhooneDbContext db, Guid bindingId, CancellationToken ct);
    Task<ProviderAccountRevocation?> ReadAuthorizedRevocationAsync(CharkhooneDbContext db, Guid bindingId, CancellationToken ct);
}

/// <summary>
/// The registry is default-off and unregistered. It verifies account evidence,
/// not money availability, contract allocation, payment consent, or authority
/// for an actual transfer. Real provider/account ownership and authorization
/// adapters remain mandatory. No plaintext provider alias, proof/query
/// reference, national id, card/account number or provider secret is persisted.
/// </summary>
public sealed class EfVerifiedPaymentAccountBindings(
    IDbContextFactory<CharkhooneDbContext> factory,
    IEfProviderPaymentAccountAuthority authority,
    IProviderAccountVerificationAdapter adapter,
    IConfiguration config,
    TimeProvider clock)
{
    public const string EnabledSetting = "ApprovedPayments:VerifiedAccountBindingsEnabled";
    public const string KeySetting = "ApprovedPayments:ProviderAccountBindingHmacKey";

    public async Task<ProviderAccountBindingOutcome> VerifyAsync(Guid bindingId, CancellationToken ct=default)
    {
        if (bindingId==Guid.Empty || !config.GetValue<bool>(EnabledSetting) ||
            !ProviderAccountBindingPolicy.ValidProvider(adapter.Provider) || !adapter.GuaranteesAuthenticatedReadOnlyQuery)
            return ProviderAccountBindingOutcome.Blocked;
        var key=ReadKey(config);
        if (key is null) return ProviderAccountBindingOutcome.Blocked;
        var fingerprint=Fingerprint(key);
        byte[]? accountDigest=null, queryDigest=null, proofDigest=null;
        try
        {
            ProviderAccountEnrollment? enrollment;
            // Do not hold a database lock during a provider query. The adapter may
            // only read authenticated, previously issued evidence; retries never
            // create a fresh verification or external payment.
            await using(var db=await factory.CreateDbContextAsync(ct))
            await using(var transaction=await db.Database.BeginTransactionAsync(ct))
            {
                await LockAsync(db,bindingId,ct);
                enrollment=await authority.ReadAuthorizedEnrollmentAsync(db,bindingId,ct);
                var now=clock.GetUtcNow();
                if (enrollment is null || enrollment.BindingId!=bindingId || enrollment.Provider!=adapter.Provider ||
                    !ProviderAccountBindingPolicy.ValidEnrollment(enrollment,now) || db.ChangeTracker.HasChanges() ||
                    !await KeyMatchesAsync(db,fingerprint,true,ct))
                    return ProviderAccountBindingOutcome.Blocked;
                accountDigest=Digest(key,"account",enrollment.Provider,enrollment.AccountAlias);
                queryDigest=Digest(key,"query",enrollment.Provider,enrollment.VerificationQueryReference);
                var existing=await ReadBindingRowAsync(db,bindingId,ct);
                if (existing is not null)
                    return await KeyMatchesAsync(db,fingerprint,false,ct) && ExactExisting(existing,enrollment,accountDigest,queryDigest,now)
                        ?ProviderAccountBindingOutcome.Existing:ProviderAccountBindingOutcome.Blocked;
            }

            ProviderAccountVerificationProof? proof;
            try { proof=await adapter.QueryVerifiedAsync(enrollment,ct); }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){return ProviderAccountBindingOutcome.Indeterminate;}
            if (ProviderAccountBindingPolicy.ExactProofExpiry(enrollment,proof,clock.GetUtcNow()) is null)
                return ProviderAccountBindingOutcome.Indeterminate;
            proofDigest=Digest(key,"proof",enrollment.Provider,proof!.EvidenceReference);

            await using var savedDb=await factory.CreateDbContextAsync(ct);
            await using var savedTransaction=await savedDb.Database.BeginTransactionAsync(ct);
            await LockAsync(savedDb,bindingId,ct);
            var current=await authority.ReadAuthorizedEnrollmentAsync(savedDb,bindingId,ct);
            var checkedAt=clock.GetUtcNow();
            var expires=ProviderAccountBindingPolicy.ExactProofExpiry(enrollment,proof,checkedAt);
            if (current!=enrollment || expires is null || savedDb.ChangeTracker.HasChanges() ||
                !await KeyMatchesAsync(savedDb,fingerprint,true,ct))
                return ProviderAccountBindingOutcome.Blocked;
            var old=await ReadBindingRowAsync(savedDb,bindingId,ct);
            if (old is not null)
                return await KeyMatchesAsync(savedDb,fingerprint,false,ct) && ExactExisting(old,enrollment,accountDigest!,queryDigest!,checkedAt) &&
                    CryptographicOperations.FixedTimeEquals(old.ProofDigest,proofDigest!)
                    ?ProviderAccountBindingOutcome.Existing:ProviderAccountBindingOutcome.Blocked;

            // Initialize the purpose-specific key identity only after an exact,
            // independently verified provider response. Changing the key never
            // makes an old account appear unbound; rotation needs a separate
            // reviewed operational migration.
            await savedDb.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.provider_payment_account_registry_key ("Singleton","Fingerprint")
                  VALUES(true,{fingerprint}) ON CONFLICT("Singleton") DO NOTHING
                """,ct);
            if(!await KeyMatchesAsync(savedDb,fingerprint,false,ct)) return ProviderAccountBindingOutcome.Blocked;

            var accountId=Guid.NewGuid();
            var kind=enrollment.PartyKind.ToString();
            await savedDb.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.provider_payment_accounts ("Id","Provider","AccountDigest","PartyKind","PartyId","CreatedAtUtc")
                  VALUES({accountId},{enrollment.Provider},{accountDigest},{kind},{enrollment.PartyId},{checkedAt.ToUniversalTime()})
                  ON CONFLICT("Provider","AccountDigest") DO NOTHING
                """,ct);
            var owner=await savedDb.Database.SqlQuery<OwnershipRow>($"""
                SELECT "Id","PartyKind","PartyId" FROM public.provider_payment_accounts
                  WHERE "Provider"={enrollment.Provider} AND "AccountDigest"={accountDigest} FOR SHARE
                """).SingleOrDefaultAsync(ct);
            // Never merge or overwrite account ownership. The same legal
            // account cannot be both platform revenue and settlement, or
            // claimed by a different customer/partner.
            if(owner is null || owner.PartyKind!=kind || owner.PartyId!=enrollment.PartyId)
                return ProviderAccountBindingOutcome.Blocked;
            var inserted=await savedDb.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.provider_payment_account_bindings
                  ("Id","AccountId","AuthorizationId","Use","ProviderQueryDigest","ProviderProofDigest","VerifiedAtUtc","ExpiresAtUtc","RecordedAtUtc")
                  VALUES({bindingId},{owner.Id},{enrollment.AuthorizationId},{enrollment.Use.ToString()},{queryDigest},{proofDigest},
                         {proof!.VerifiedAtUtc.ToUniversalTime()},{expires.Value.ToUniversalTime()},{checkedAt.ToUniversalTime()})
                  ON CONFLICT DO NOTHING
                """,ct);
            // A provider proof, correlation or exact enrollment approval
            // cannot be reused for a second binding. No partial owner record
            // is committed after a conflict.
            if(inserted!=1) return ProviderAccountBindingOutcome.Blocked;
            await savedTransaction.CommitAsync(ct);
            return ProviderAccountBindingOutcome.Verified;
        }
        finally
        {
            foreach(var bytes in new[]{key,fingerprint,accountDigest,queryDigest,proofDigest})
                if(bytes is not null)CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// Trusted revocation is exact and one-way. No arbitrary admin/body account
    /// identity substitutes for the persisted revocation authorization.
    /// </summary>
    public async Task<bool> RevokeAsync(Guid bindingId,CancellationToken ct=default)
    {
        if(bindingId==Guid.Empty || !config.GetValue<bool>(EnabledSetting))return false;
        var key=ReadKey(config);if(key is null)return false;
        var tag=Fingerprint(key);
        try{
            await using var db=await factory.CreateDbContextAsync(ct);
            await using var transaction=await db.Database.BeginTransactionAsync(ct);
            await LockAsync(db,bindingId,ct);
            var decision=await authority.ReadAuthorizedRevocationAsync(db,bindingId,ct);
            if(decision is null || decision.BindingId!=bindingId || decision.DecisionId==Guid.Empty ||
                decision.PartyId==Guid.Empty || !ProviderAccountBindingPolicy.ValidProvider(decision.Provider) ||
                db.ChangeTracker.HasChanges() || !await KeyMatchesAsync(db,tag,false,ct))return false;
            var row=await ReadBindingRowAsync(db,bindingId,ct);
            if(row is null || row.PartyKind!=decision.PartyKind.ToString() || row.PartyId!=decision.PartyId ||
                row.Provider!=decision.Provider)return false;
            if(row.RevokedAtUtc is not null)return row.RevocationDecisionId==decision.DecisionId;
            var now=clock.GetUtcNow();
            if(now<row.RecordedAtUtc)return false;
            var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.provider_payment_account_bindings SET "RevocationDecisionId"={decision.DecisionId},"RevokedAtUtc"={now.ToUniversalTime()}
                  WHERE "Id"={bindingId} AND "RevokedAtUtc" IS NULL
                """,ct);
            if(changed!=1)return false;
            await transaction.CommitAsync(ct);return true;
        }finally{CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(tag);}
    }

    /// <summary>
    /// A future route-specific authority can call this inside its current
    /// canonical DB transaction. It locks and verifies both exact account uses,
    /// party/kind, provider, key, expiry and revocation. This is necessary but
    /// not sufficient to authorize a payment: verify the canonical leg, exact
    /// approval, available funds and provider-side mandate/revocation too.
    /// No account lookup or raw proof is returned to applications/panels.
    /// </summary>
    public static async Task<bool> HasCurrentBindingsForIntentAsync(
        CharkhooneDbContext db,IConfiguration config,ApprovedPaymentIntent intent,DateTimeOffset now,CancellationToken ct)
    {
        var uses=ProviderAccountBindingPolicy.UsesFor(intent);
        if(uses is null || db.Database.CurrentTransaction is null || !config.GetValue<bool>(EnabledSetting))return false;
        var key=ReadKey(config);if(key is null)return false;
        var tag=Fingerprint(key);
        try{
            if(!await KeyMatchesAsync(db,tag,false,ct))return false;
            var source=await ReadBindingRowAsync(db,intent.Source.VerifiedAccountBindingId,ct);
            var destination=await ReadBindingRowAsync(db,intent.Destination.VerifiedAccountBindingId,ct);
            return source is not null && destination is not null && source.AccountId!=destination.AccountId &&
                CurrentFor(source,intent.Source,intent.Provider,uses.Value.Source,now) &&
                CurrentFor(destination,intent.Destination,intent.Provider,uses.Value.Destination,now);
        }finally{CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(tag);}
    }

    private static bool CurrentFor(BindingRow row,PaymentPartyBinding party,string provider,ProviderPaymentAccountUse use,DateTimeOffset now)=>
        row.BindingId==party.VerifiedAccountBindingId && row.PartyId==party.PartyId &&
        row.PartyKind==party.Kind.ToString() && row.Provider==provider && row.Use==use.ToString() &&
        ProviderAccountBindingPolicy.IsAllowedUse(party.Kind,use) && row.RevokedAtUtc is null &&
        row.VerifiedAtUtc<=now && row.RecordedAtUtc<=now && now<row.ExpiresAtUtc;

    private static bool ExactExisting(BindingRow row,ProviderAccountEnrollment enrollment,byte[] accountDigest,byte[] queryDigest,DateTimeOffset now)=>
        CurrentFor(row,new PaymentPartyBinding(enrollment.PartyKind,enrollment.PartyId,enrollment.BindingId),enrollment.Provider,enrollment.Use,now) &&
        row.AuthorizationId==enrollment.AuthorizationId && row.VerifiedAtUtc>=enrollment.AuthorizedAtUtc &&
        row.ExpiresAtUtc<=enrollment.AuthorizationExpiresAtUtc &&
        CryptographicOperations.FixedTimeEquals(row.AccountDigest,accountDigest) &&
        CryptographicOperations.FixedTimeEquals(row.QueryDigest,queryDigest);

    private static Task LockAsync(CharkhooneDbContext db,Guid bindingId,CancellationToken ct)
    {
        var lockKey="ck-payment-account-binding-v1:"+bindingId.ToString("D");
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey},0::bigint))",ct);
    }

    private static byte[]? ReadKey(IConfiguration config)
    {
        try{
            var key=Convert.FromBase64String(config[KeySetting]??"");
            if(key.Length==32 && key.Any(b=>b!=0))return key;
            CryptographicOperations.ZeroMemory(key);
        }catch(FormatException){}
        return null;
    }
    private static byte[] Fingerprint(byte[] key)=>
        HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("charkhoone:provider-payment-account-registry:key:v1"));
    private static byte[] Digest(byte[] key,string domain,string provider,string value)
    {
        var input=Encoding.UTF8.GetBytes("charkhoone:provider-payment-account-registry:v1:"+domain+":"+provider+":"+value);
        try{return HMACSHA256.HashData(key,input);}
        finally{CryptographicOperations.ZeroMemory(input);}
    }

    private static async Task<bool> KeyMatchesAsync(CharkhooneDbContext db,byte[] fingerprint,bool allowMissing,CancellationToken ct)
    {
        var stored=await db.Database.SqlQuery<KeyRow>($"""SELECT "Fingerprint" FROM public.provider_payment_account_registry_key WHERE "Singleton"=true""").SingleOrDefaultAsync(ct);
        return stored is null?allowMissing:CryptographicOperations.FixedTimeEquals(stored.Fingerprint,fingerprint);
    }
    private static Task<BindingRow?> ReadBindingRowAsync(CharkhooneDbContext db,Guid id,CancellationToken ct)=>
        db.Database.SqlQuery<BindingRow>($"""
            SELECT b."Id" AS "BindingId",b."AccountId",b."AuthorizationId",a."Provider",a."PartyKind",a."PartyId",b."Use",
                   a."AccountDigest",b."ProviderQueryDigest" AS "QueryDigest",b."ProviderProofDigest" AS "ProofDigest",
                   b."VerifiedAtUtc",b."ExpiresAtUtc",b."RecordedAtUtc",b."RevocationDecisionId",b."RevokedAtUtc"
              FROM public.provider_payment_account_bindings b JOIN public.provider_payment_accounts a ON a."Id"=b."AccountId"
              WHERE b."Id"={id} FOR SHARE OF b,a
            """).SingleOrDefaultAsync(ct);

    public sealed class KeyRow { public byte[] Fingerprint { get; set; }=[]; }
    public sealed class OwnershipRow
    {
        public Guid Id { get; set; }
        public string PartyKind { get; set; }="";
        public Guid PartyId { get; set; }
    }
    public sealed class BindingRow
    {
        public Guid BindingId { get; set; }
        public Guid AccountId { get; set; }
        public Guid AuthorizationId { get; set; }
        public string Provider { get; set; }="";
        public string PartyKind { get; set; }="";
        public Guid PartyId { get; set; }
        public string Use { get; set; }="";
        public byte[] AccountDigest { get; set; }=[];
        public byte[] QueryDigest { get; set; }=[];
        public byte[] ProofDigest { get; set; }=[];
        public DateTimeOffset VerifiedAtUtc { get; set; }
        public DateTimeOffset ExpiresAtUtc { get; set; }
        public DateTimeOffset RecordedAtUtc { get; set; }
        public Guid? RevocationDecisionId { get; set; }
        public DateTimeOffset? RevokedAtUtc { get; set; }
    }
}
