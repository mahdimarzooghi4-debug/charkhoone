using System.Data;
using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.BankFunding;
using Charkhoone.Application.Contracts;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Application.CreditEligibility;
using Charkhoone.Infrastructure.IdentityVerification;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

public static class CreditApplicationEndpoints
{
    public static RouteGroupBuilder MapCreditApplicationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customer/contract-registration", ReadCustomerRegistrationAsync)
            .RequireAuthorization().WithName("ReadCustomerContractRegistration");
        api.MapPost("/customer/contract-registration/draft", EnsureCustomerDraftAsync)
            .AddEndpointFilter(RuntimeIntakeGate.NewCaseFilter)
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("EnsureCustomerRegistrationDraft");

        api.MapPost("/credit-applications", CreateCreditApplicationAsync)
            .AddEndpointFilter(RuntimeIntakeGate.NewCaseFilter)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("CreateCreditApplication")
            .Produces<CreditApplicationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapPost("/credit-applications/{id:guid}/submit", SubmitCreditApplicationAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("SubmitCreditApplication")
            .Produces<CreditApplicationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapGet("/customer/public-plan-offers",BrowsePublicPlanOffersAsync).RequireAuthorization();
        api.MapGet("/customer/loan-plans", BrowsePublicLoanPlansAsync)
            .RequireAuthorization()
            .WithName("BrowseCustomerPublicLoanPlans")
            .Produces<BankLoanPlanListItemResponse[]>(StatusCodes.Status200OK);

        api.MapGet("/credit-applications/{id:guid}/loan-plans", ListBankLoanPlansAsync)
            .RequireAuthorization()
            .WithName("ListBankLoanPlans")
            .Produces<BankLoanPlanListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/credit-applications/{id:guid}/loan-plan", SelectBankLoanPlanAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("SelectBankLoanPlan")
            .Produces<BankLoanPlanSelectionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapPost("/credit-applications/{id:guid}/khodnevis/reconcile", ReconcileVerifiedKhodnevisAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("ReconcileVerifiedKhodnevis")
            .Produces<PropertyContractRegistrationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/credit-applications/{id:guid}/property-contract/reconcile", ReconcilePropertyContractAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("ReconcilePropertyContract")
            .Produces<PropertyContractRegistrationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapGet("/credit-applications/{id:guid}/credit-verification/status", ReadCreditVerificationStatusAsync)
            .RequireAuthorization()
            .WithName("ReadCreditVerificationStatus");

        api.MapPost("/credit-applications/{id:guid}/paid-credit-inquiry/consent", RecordPaidInquiryConsentAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("RecordPaidCreditInquiryConsent")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/credit-applications/{id:guid}/credit-eligibility/reconcile", ReconcileCreditEligibilityAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("ReconcileCreditEligibility")
            .Produces<CreditEligibilityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        api.MapPost("/credit-applications/{id:guid}/bank-funding/reconcile", ReconcileBankFundingAsync)
            .RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation)
            .WithName("ReconcileBankFunding")
            .Produces<BankFundingResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }


    private static Task<CreditApplicationRow?> LatestCustomerApplicationAsync(
        CharkhooneDbContext db, Guid id, CancellationToken ct) =>
        db.CreditApplications.AsNoTracking().Where(x => x.ApplicantUserId == id)
            .OrderByDescending(x => x.UpdatedAtUtc).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);

    private sealed record CustomerDraftRequest(string? Role, bool Confirm);

    private static async Task<IResult> EnsureCustomerDraftAsync(
        CustomerDraftRequest request, ClaimsPrincipal principal, IUserIdentityLookup userIdentityLookup,
        CharkhooneDbContext db, ICreditApplicationService applications, TimeProvider timeProvider, CancellationToken ct)
    {
        if (request.Role != "Tenant" || !request.Confirm)
            return Results.BadRequest(new { code = "explicit_tenant_draft_confirmation_required" });
        var identity = await ResolveUserAsync(principal, userIdentityLookup, ct);
        if (identity.Error is not null) return identity.Error;
        var userId = identity.UserId!.Value;

        // Serialize the shared customer intake route across web/mobile retries.
        // Keep the older multi-application API's semantics unchanged.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var key = BitConverter.ToInt64(userId.ToByteArray(), 0);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", ct);
        var existing = await LatestCustomerApplicationAsync(db, userId, ct);
        if (existing is not null)
        {
            await tx.CommitAsync(ct);
            if (existing.Status != CreditApplicationStatus.Draft)
                return Results.Conflict(new { code = "customer_application_already_exists" });
            return Results.Ok(new CreditApplicationResponse(existing.Id, existing.Status.ToString(),
                existing.CreatedAtUtc, existing.UpdatedAtUtc));
        }

        var created = await applications.CreateDraftAsync(userId, timeProvider.GetUtcNow(), ct);
        await tx.CommitAsync(ct);
        return Results.Json(ToResponse(created), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ReadCustomerRegistrationAsync(
        ClaimsPrincipal principal, IUserIdentityLookup userIdentityLookup, CharkhooneDbContext db,
        IPhoneNationalMatchService matches, CancellationToken ct)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, ct);
        if (identity.Error is not null) return identity.Error;
        var userId = identity.UserId!.Value;
        var phone = principal.FindFirst("phone_number")?.Value;
        var phoneVerified = string.Equals(principal.FindFirst("phone_number_verified")?.Value,
            "true", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(phone);
        var verified = phoneVerified && await matches.IsVerifiedForPhoneAsync(userId, phone!, ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var app = await LatestCustomerApplicationAsync(db, userId, ct);
        var state = app is null ? "NoApplication" : "AwaitingPlan";
        Guid? confirmedContractId = null;
        if (app is not null)
        {
            var request = await db.VerificationRequests.AsNoTracking().SingleOrDefaultAsync(x =>
                x.CreditApplicationId == app.Id && x.Type == "PropertyContract" &&
                x.IdempotencyKey == $"property-contract:{app.Id:D}:v1", ct);
            if (request?.Status == "Confirmed")
            {
                var contract = await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.CreditApplicationId == app.Id && x.TenantUserId == userId &&
                    x.BankLoanPlanId == app.BankLoanPlanId && x.BankLoanPlanVersion == app.BankLoanPlanVersion, ct);
                var terms = contract is null ? null : await db.LeaseContractTerms.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.ContractId == contract.Id, ct);
                var validSchedule = terms is not null && await db.LeaseContractScheduleMonths.AsNoTracking()
                    .CountAsync(x => x.ContractId == terms.ContractId, ct) == 12;
                if (contract is not null && terms is not null && validSchedule &&
                    app.BankLoanPlanId is not null && !string.IsNullOrWhiteSpace(app.BankLoanPlanVersion) &&
                    app.Status is not (CreditApplicationStatus.Draft or CreditApplicationStatus.IdentityPending or
                        CreditApplicationStatus.OrganizationCheckPending or CreditApplicationStatus.PlanSelectionPending or CreditApplicationStatus.PropertyContractPending) &&
                    !string.IsNullOrWhiteSpace(request.ExternalReference) &&
                    terms.SourceReference == request.ExternalReference.Trim())
                {
                    state = "Confirmed";
                    confirmedContractId = contract.Id;
                }
                else state = "NeedsReview";
            }
            else if (request?.Status == "NeedsDocuments") state = "NeedsDocuments";
            else if (request?.ReasonCode == "property_contract_evidence_adapter_unconfigured") state = "ProviderUnavailable";
            else if (request is not null) state = "NeedsReview";
            else if (app.Status == CreditApplicationStatus.PropertyContractPending) state = "ProviderUnavailable";
            else if (app.Status is CreditApplicationStatus.ExternalChecksPending or CreditApplicationStatus.ApprovedFunded)
                state = "NeedsReview";
        }
        await tx.CommitAsync(ct);
        // No real registry or identity-match provider adapter is shipped yet.
        // This is a read path, not a provider inquiry, identity claim or charge.
        return Results.Ok(new CustomerRegistrationStatus(
            app is null ? null : new CustomerRegistrationApplication(app.Id, app.Status.ToString(), app.UpdatedAtUtc),
            verified, phoneVerified, app is null, false, false, state, confirmedContractId));
    }

    private static async Task<IResult> CreateCreditApplicationAsync(
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        ICreditApplicationService creditApplications,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        var created = await creditApplications.CreateDraftAsync(
            identity.UserId!.Value,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return Results.Json(ToResponse(created), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> SubmitCreditApplicationAsync(
        Guid id,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        ICreditApplicationService creditApplications,
        IPhoneNationalMatchService phoneNationalMatches,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        // Draft creation and the free calculator require no paid identity inquiry.
        // A binding financing submission outside local Development must have a
        // previously attested ownership match for this account and the current
        // *OIDC-verified* mobile number. Never accept phone from the request body.
        if (!environment.IsDevelopment())
        {
            var claimVerified = string.Equals(
                principal.FindFirst("phone_number_verified")?.Value,
                "true", StringComparison.OrdinalIgnoreCase);
            var currentPhone = principal.FindFirst("phone_number")?.Value;
            if (!claimVerified || string.IsNullOrWhiteSpace(currentPhone) ||
                !await phoneNationalMatches.IsVerifiedForPhoneAsync(
                    identity.UserId!.Value, currentPhone, cancellationToken))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "National ID and mobile ownership must be verified before financing submission.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "phone_national_identity_match_required",
                    });
            }
        }

        var result = await creditApplications.SubmitAsync(
            id,
            identity.UserId!.Value,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return result.Outcome switch
        {
            SubmitCreditApplicationOutcome.Submitted or SubmitCreditApplicationOutcome.AlreadySubmitted
                => Results.Ok(ToResponse(result.Application!)),
            SubmitCreditApplicationOutcome.NotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Credit application was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_not_found",
                    }),
            SubmitCreditApplicationOutcome.InvalidState
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Credit application cannot be submitted from its current state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_invalid_state",
                        ["currentStatus"] = result.Application?.Status.ToString(),
                    }),
            _ => throw new InvalidOperationException("Unsupported credit application submission outcome."),
        };
    }

    private static async Task<IResult> BrowsePublicLoanPlansAsync(
        ClaimsPrincipal principal, IUserIdentityLookup userIdentityLookup,
        CharkhooneDbContext dbContext, CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null) return identity.Error;
        var plans = await EfBankLoanPlanReadService.ReadPublishedPublicAsync(dbContext, cancellationToken);
        return Results.Ok(plans.Select(plan => new BankLoanPlanListItemResponse(
            plan.PlanId, plan.Version, plan.BankId, plan.Title, plan.InterestTerms, plan.TermMonths)).ToArray());
    }

    public sealed class CatalogOfferRow {public Guid PlanId{get;set;}public string Version{get;set;}="";public string BankName{get;set;}="";public string Title{get;set;}="";public string InterestTerms{get;set;}="";public int TermMonths{get;set;}public string? StructuredDetailsJson{get;set;}}
    private static async Task<IResult> BrowsePublicPlanOffersAsync(ClaimsPrincipal principal,IUserIdentityLookup userIdentityLookup,
        CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";
        if(!config.GetValue<bool>("BankPlanAuthoring:CatalogPublicationEnabled"))return Results.NotFound();
        var identity=await ResolveUserAsync(principal,userIdentityLookup,ct);if(identity.Error is not null)return identity.Error;
        var rows=await db.Database.SqlQuery<CatalogOfferRow>($"""
            SELECT v."PlanId",v."Version",d."Name" AS "BankName",v."Title",v."InterestTerms",v."TermMonths",v."StructuredDetailsJson"
            FROM public.bank_loan_plan_versions v JOIN public.central_bank_directory d ON d."BankId"=v."BankId"
            WHERE v."Scope"='Public' AND v."Status"='Published' AND v."StructuredDetailsJson" IS NOT NULL
            ORDER BY d."Name",v."Title",v."Id" LIMIT 101
            """).ToListAsync(ct);
        if(rows.Count>100)return Results.Conflict();
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(),TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        return Results.Ok(rows.Where(x=>Charkhoone.Infrastructure.Partners.BankPlanDraftDetails.Parse(x.StructuredDetailsJson) is {} terms && terms.Scope=="Public"&&string.CompareOrdinal(terms.StartsOn,today)<=0&&string.CompareOrdinal(terms.EndsOn,today)>=0)
            .Select(x=>new{x.PlanId,x.Version,x.BankName,x.Title,x.InterestTerms,x.TermMonths}));
    }

    private static async Task<IResult> ListBankLoanPlansAsync(
        Guid id,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        IBankLoanPlanReadService planReader,
        bool? includeStructuredPublic,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        var result = await planReader.ListAvailableAsync(
            id,
            identity.UserId!.Value,
            cancellationToken,includeStructuredPublic==true);

        return result.Outcome switch
        {
            ListBankLoanPlansOutcome.Available
                => Results.Ok(new BankLoanPlanListResponse(
                    result.CreditApplicationId,
                    result.ApplicationStatus!.Value.ToString(),
                    result.Plans
                        .Select(plan => new BankLoanPlanListItemResponse(
                            plan.PlanId,
                            plan.Version,
                            plan.BankId,
                            plan.Title,
                            plan.InterestTerms,
                            plan.TermMonths,plan.StructuredPublicTerms))
                        .ToArray())),
            ListBankLoanPlansOutcome.NotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Credit application was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_not_found",
                    }),
            ListBankLoanPlansOutcome.InvalidState
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Bank loan plans are available only while the application is awaiting plan selection.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_loan_plan_list_invalid_state",
                        ["currentStatus"] = result.ApplicationStatus?.ToString(),
                    }),
            _ => throw new InvalidOperationException("Unsupported bank-loan plan list outcome."),
        };
    }

    private static async Task<IResult> SelectBankLoanPlanAsync(
        Guid id,
        SelectBankLoanPlanRequest request,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        ICreditApplicationService creditApplications,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request.PlanId == Guid.Empty || string.IsNullOrWhiteSpace(request.Version))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Bank loan plan id and version are required.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "invalid_bank_loan_plan_selection",
                });
        }

        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        var result = await creditApplications.SelectBankLoanPlanAsync(
            id,
            identity.UserId!.Value,
            request.PlanId,
            request.Version,
            timeProvider.GetUtcNow(),
            cancellationToken,request.ConfirmStructuredPlan);

        return result.Outcome switch
        {
            SelectBankLoanPlanOutcome.Selected or SelectBankLoanPlanOutcome.AlreadySelected
                => Results.Ok(ToResponse(result)),
            SelectBankLoanPlanOutcome.NotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Credit application was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_not_found",
                    }),
            SelectBankLoanPlanOutcome.PlanNotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Bank loan plan version was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_loan_plan_not_found",
                    }),
            SelectBankLoanPlanOutcome.PlanUnavailable
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Bank loan plan version is not available for public applicant selection.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_loan_plan_unavailable",
                    }),
            SelectBankLoanPlanOutcome.Conflict
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "A different bank loan plan version is already bound to this application.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_loan_plan_selection_conflict",
                    }),
            SelectBankLoanPlanOutcome.InvalidState
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Bank loan plan cannot be selected from the current application state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_loan_plan_selection_invalid_state",
                    }),
            _ => throw new InvalidOperationException("Unsupported bank loan plan selection outcome."),
        };
    }


    private sealed record KhodnevisLookupRequest(string? NationalId, bool Confirm);

    private static async Task<IResult> ReconcileVerifiedKhodnevisAsync(
        Guid id,
        KhodnevisLookupRequest request,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        IPhoneNationalMatchService phoneNationalMatches,
        IPropertyContractRegistrationService registrations,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null) return identity.Error;

        var nationalId = request.NationalId?.Trim();
        if (!request.Confirm || !EfPhoneNationalMatchService.ValidNationalId(nationalId))
            return Results.BadRequest(new { code = "explicit_khodnevis_identity_confirmation_required" });

        var verifiedPhone = principal.FindFirst("phone_number")?.Value;
        if (!string.Equals(principal.FindFirst("phone_number_verified")?.Value,
                "true", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(verifiedPhone)
            || !await phoneNationalMatches.IsVerifiedForPairAsync(
                identity.UserId!.Value, verifiedPhone, nationalId!, cancellationToken))
        {
            return Results.Conflict(new { code = "khodnevis_national_phone_match_required" });
        }

        // Exact national ID must match previously attested evidence for this user's
        // current verified mobile before any configured contract source is called.
        var result = await registrations.ReconcileAsync(
            id, identity.UserId!.Value, timeProvider.GetUtcNow(), cancellationToken, nationalId);
        return result.Outcome switch
        {
            ReconcilePropertyContractOutcome.Registered
                or ReconcilePropertyContractOutcome.AlreadyRegistered
                or ReconcilePropertyContractOutcome.NeedsDocuments
                or ReconcilePropertyContractOutcome.Indeterminate
                => Results.Ok(ToResponse(result)),
            ReconcilePropertyContractOutcome.NotFound
                => Results.NotFound(new { code = "credit_application_not_found" }),
            ReconcilePropertyContractOutcome.Conflict
                => Results.Conflict(new { code = "property_contract_conflict" }),
            _ => Results.Conflict(new { code = "property_contract_invalid_state" }),
        };
    }

    private static async Task<IResult> ReconcilePropertyContractAsync(
        Guid id,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        IPropertyContractRegistrationService registrations,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        // The old bodyless endpoint cannot prove an exact national-ID/phone pair.
        // Only retain it for isolated local Development fixtures.
        if (!environment.IsDevelopment())
            return Results.Conflict(new { code = "khodnevis_national_phone_match_required" });

        var result = await registrations.ReconcileAsync(
            id,
            identity.UserId!.Value,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return result.Outcome switch
        {
            ReconcilePropertyContractOutcome.Registered
                or ReconcilePropertyContractOutcome.AlreadyRegistered
                or ReconcilePropertyContractOutcome.NeedsDocuments
                or ReconcilePropertyContractOutcome.Indeterminate
                => Results.Ok(ToResponse(result)),
            ReconcilePropertyContractOutcome.NotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Credit application was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_not_found",
                    }),
            ReconcilePropertyContractOutcome.Conflict
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Trusted property-contract evidence conflicts with persisted contract state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "property_contract_conflict",
                    }),
            ReconcilePropertyContractOutcome.InvalidState
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Property-contract evidence cannot be reconciled from the current application state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "property_contract_invalid_state",
                    }),
            _ => throw new InvalidOperationException("Unsupported property-contract reconciliation outcome."),
        };
    }

    // The credit provider's OTP protocol has not been supplied. No start, resend,
    // verify, consent, billing or result mutation is exposed by this status endpoint.
    private static async Task<IResult> ReadCreditVerificationStatusAsync(
        Guid id, ClaimsPrincipal principal, IUserIdentityLookup userIdentityLookup,
        CharkhooneDbContext dbContext, CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null) return identity.Error;
        var application = await dbContext.CreditApplications.AsNoTracking()
            .Where(x => x.Id == id && x.ApplicantUserId == identity.UserId!.Value)
            .Select(x => new { x.Id, x.Status }).SingleOrDefaultAsync(cancellationToken);
        if (application is null) return Results.NotFound();
        return Results.Ok(new
        {
            applicationId = application.Id,
            applicationStatus = application.Status.ToString(),
            providerOtpRequired = true,
            availability = "ProviderUnavailable",
            canStart = false,
            canVerify = false,
        });
    }

    private sealed record PaidInquiryConsentRequest(bool Confirm, Guid PlanId, string PlanVersion);

    private static async Task<IResult> RecordPaidInquiryConsentAsync(
        Guid id,
        PaidInquiryConsentRequest request,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        CharkhooneDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null) return identity.Error;
        if (!request.Confirm || request.PlanId == Guid.Empty || string.IsNullOrWhiteSpace(request.PlanVersion))
            return Results.BadRequest(new { code = "explicit_paid_inquiry_consent_required" });

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var application = await dbContext.CreditApplications
            .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {id} AND \"ApplicantUserId\" = {identity.UserId!.Value} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        if (application is null) return Results.NotFound();
        if (application.Status is not (CreditApplicationStatus.ExternalChecksPending or CreditApplicationStatus.ExternalCheckIndeterminate)
            || application.BankLoanPlanId != request.PlanId
            || !string.Equals(application.BankLoanPlanVersion, request.PlanVersion.Trim(), StringComparison.Ordinal))
            return Results.Conflict(new { code = "paid_inquiry_plan_or_state_conflict" });

        var actor = identity.UserId!.Value.ToString("D");
        var reason = $"plan:{request.PlanId:D}:version:{request.PlanVersion.Trim()}";
        var existing = await dbContext.AuditEvents.AnyAsync(x =>
            x.AggregateType == "CreditApplication" && x.AggregateId == id
            && x.Action == "paid_credit_inquiry_consent_v1"
            && x.ActorId == actor && x.Reason == reason, cancellationToken);

        if (!existing)
        {
            dbContext.AuditEvents.Add(new AuditEventRow
            {
                Id = Guid.NewGuid(),
                AggregateType = "CreditApplication", AggregateId = id,
                ActorId = actor, Action = "paid_credit_inquiry_consent_v1",
                Reason = reason, OccurredAtUtc = timeProvider.GetUtcNow(),
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(new
        {
            confirmed = true, applicationId = id, planId = request.PlanId,
            planVersion = request.PlanVersion.Trim(), inquiryPerformed = false, chargeIncurred = false,
        });
    }

    private static async Task<IResult> ReconcileCreditEligibilityAsync(
        Guid id,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        ICreditEligibilityService creditEligibility,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        var result = await creditEligibility.EvaluateAsync(
            id,
            identity.UserId!.Value,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return result.Outcome switch
        {
            EvaluateCreditEligibilityOutcome.Applied
                or EvaluateCreditEligibilityOutcome.AlreadyEvaluated
                or EvaluateCreditEligibilityOutcome.Indeterminate
                => Results.Ok(ToResponse(result)),
            EvaluateCreditEligibilityOutcome.NotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Credit application was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_not_found",
                    }),
            EvaluateCreditEligibilityOutcome.Conflict
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Persisted credit-eligibility evidence conflicts with the trusted contract snapshot.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_eligibility_snapshot_conflict",
                    }),
            EvaluateCreditEligibilityOutcome.InvalidState
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Credit eligibility cannot be reconciled from the current trusted application state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_eligibility_invalid_state",
                    }),
            _ => throw new InvalidOperationException("Unsupported credit-eligibility outcome."),
        };
    }

    private static async Task<IResult> ReconcileBankFundingAsync(
        Guid id,
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        IBankFundingService bankFunding,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var identity = await ResolveUserAsync(principal, userIdentityLookup, cancellationToken);
        if (identity.Error is not null)
        {
            return identity.Error;
        }

        var result = await bankFunding.ProcessAsync(
            id,
            identity.UserId!.Value,
            timeProvider.GetUtcNow(),
            cancellationToken);

        return result.Outcome switch
        {
            ProcessBankFundingOutcome.Funded
                or ProcessBankFundingOutcome.AlreadyFunded
                or ProcessBankFundingOutcome.BankApprovalIndeterminate
                or ProcessBankFundingOutcome.BankDeclined
                or ProcessBankFundingOutcome.FundingIndeterminate
                or ProcessBankFundingOutcome.AwaitingDestinationAwareFunding
                => Results.Ok(ToResponse(result)),
            ProcessBankFundingOutcome.NotFound
                => Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Credit application was not found.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "credit_application_not_found",
                    }),
            ProcessBankFundingOutcome.Conflict
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Persisted bank/funding evidence conflicts with trusted eligibility or contract state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_funding_evidence_conflict",
                    }),
            ProcessBankFundingOutcome.InvalidState
                => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Bank funding cannot be reconciled from the current trusted application state.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "bank_funding_invalid_state",
                    }),
            _ => throw new InvalidOperationException("Unsupported bank-funding outcome."),
        };
    }

    private static async Task<(Guid? UserId, IResult? Error)> ResolveUserAsync(
        ClaimsPrincipal principal,
        IUserIdentityLookup userIdentityLookup,
        CancellationToken cancellationToken)
    {
        var subject = principal.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject))
        {
            return (null, Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Authenticated subject is missing.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "missing_oidc_subject",
                }));
        }

        var internalUserId = await userIdentityLookup.FindInternalUserIdAsync(
            subject,
            cancellationToken);

        if (internalUserId is null)
        {
            return (null, Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Authenticated user is not mapped to a Charkhoone user.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "local_user_not_found",
                }));
        }

        return (internalUserId.Value, null);
    }

    private static BankFundingResponse ToResponse(ProcessBankFundingResult result)
    {
        var funding = result.Funding;
        return new BankFundingResponse(
            result.Outcome.ToString(),
            funding?.CreditApplicationId,
            funding?.ApplicationStatus.ToString(),
            funding?.ContractId,
            funding?.BankId,
            funding?.FullDepositEquivalentRial,
            funding?.MaximumEligibleLoanRial,
            funding?.BankApprovedLoanRial,
            funding?.TenantContributionRial,
            funding?.FundReference,
            funding?.UpdatedAtUtc);
    }

    private static CreditEligibilityResponse ToResponse(
        EvaluateCreditEligibilityResult result)
    {
        var eligibility = result.Eligibility;
        return new CreditEligibilityResponse(
            result.Outcome.ToString(),
            eligibility?.CreditApplicationId,
            eligibility?.ApplicationStatus.ToString(),
            eligibility?.ExternalCreditStatus.ToString(),
            eligibility?.Provider,
            eligibility?.ExternalSubGrade,
            eligibility?.FullDepositEquivalentRial,
            eligibility?.LoanRatio,
            eligibility?.MaximumEligibleLoanRial,
            eligibility?.UpdatedAtUtc);
    }

    private static PropertyContractRegistrationResponse ToResponse(
        ReconcilePropertyContractResult result)
    {
        var registration = result.Registration;
        return new PropertyContractRegistrationResponse(
            result.Outcome.ToString(),
            registration?.CreditApplicationId,
            registration?.ApplicationStatus.ToString(),
            registration?.ContractId,
            registration?.ContractStatus.ToString(),
            registration?.OwnerUserId,
            registration?.PropertyId,
            registration?.BankLoanPlanId,
            registration?.BankLoanPlanVersion,
            registration?.FullDepositEquivalentRial,
            registration?.SourceReference,
            registration?.UpdatedAtUtc);
    }

    private static BankLoanPlanSelectionResponse ToResponse(SelectBankLoanPlanResult result)
    {
        var selection = result.Selection!;
        return new BankLoanPlanSelectionResponse(
            result.Outcome.ToString(),
            selection.CreditApplicationId,
            selection.ApplicationStatus.ToString(),
            selection.PlanId,
            selection.PlanVersion,
            selection.BankId,
            selection.Title,
            selection.UpdatedAtUtc);
    }

    private static CreditApplicationResponse ToResponse(CreditApplicationView application) =>
        new(
            application.Id,
            application.Status.ToString(),
            application.CreatedAtUtc,
            application.UpdatedAtUtc);
}

public sealed record CreditApplicationResponse(
    Guid Id,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);


public sealed record BankLoanPlanListResponse(
    Guid CreditApplicationId,
    string ApplicationStatus,
    IReadOnlyList<BankLoanPlanListItemResponse> Items);

public sealed record BankLoanPlanListItemResponse(
    Guid PlanId,
    string Version,
    string BankId,
    string Title,
    string InterestTerms,
    int TermMonths,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StructuredPublicPlanTerms? StructuredPublicTerms=null);


public sealed record SelectBankLoanPlanRequest(
    Guid PlanId,
    string Version,bool ConfirmStructuredPlan=false);

public sealed record BankLoanPlanSelectionResponse(
    string Outcome,
    Guid CreditApplicationId,
    string ApplicationStatus,
    Guid PlanId,
    string PlanVersion,
    string BankId,
    string Title,
    DateTimeOffset UpdatedAtUtc);


public sealed record PropertyContractRegistrationResponse(
    string Outcome,
    Guid? CreditApplicationId,
    string? ApplicationStatus,
    Guid? ContractId,
    string? ContractStatus,
    Guid? OwnerUserId,
    Guid? PropertyId,
    Guid? BankLoanPlanId,
    string? BankLoanPlanVersion,
    decimal? FullDepositEquivalentRial,
    string? SourceReference,
    DateTimeOffset? UpdatedAtUtc);


public sealed record CreditEligibilityResponse(
    string Outcome,
    Guid? CreditApplicationId,
    string? ApplicationStatus,
    string? ExternalCreditStatus,
    string? Provider,
    string? ExternalSubGrade,
    decimal? FullDepositEquivalentRial,
    decimal? LoanRatio,
    decimal? MaximumEligibleLoanRial,
    DateTimeOffset? UpdatedAtUtc);


public sealed record BankFundingResponse(
    string Outcome,
    Guid? CreditApplicationId,
    string? ApplicationStatus,
    Guid? ContractId,
    string? BankId,
    decimal? FullDepositEquivalentRial,
    decimal? MaximumEligibleLoanRial,
    decimal? BankApprovedLoanRial,
    decimal? TenantContributionRial,
    string? FundReference,
    DateTimeOffset? UpdatedAtUtc);

public sealed record CustomerRegistrationApplication(Guid CreditApplicationId, string Status, DateTimeOffset UpdatedAtUtc);
public sealed record CustomerRegistrationStatus(CustomerRegistrationApplication? Application, bool IdentityVerified,
    bool PhoneVerified, bool CanCreateDraft, bool CanVerifyIdentity, bool CanLookupContract, string RegistrationStatus, Guid? ContractId);
