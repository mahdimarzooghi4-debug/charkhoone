using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Charkhoone.Api.Identity;

public sealed record KeycloakManagedUser(
    string Id,
    string Username,
    string? Email,
    string? FirstName,
    string? LastName,
    bool Enabled,
    bool EmailVerified,
    long? CreatedTimestamp);

public sealed record KeycloakUserSearchResult(
    IReadOnlyList<KeycloakManagedUser> Items,
    int Page,
    int PageSize,
    bool HasMore);

public enum KeycloakAccountState { Enabled, Disabled, Missing, Unavailable }

// Evidence only. No value grants permission to mutate a target account.
public enum KeycloakAccountProtectionEvidence { ProtectedRoleObserved, Unclassified, Missing, Unavailable }
public enum KeycloakBrokerageManagerRoleState { Assigned, NotAssigned, Unavailable }
public enum KeycloakBrokerageEmployeeRoleState { EligibleUnassigned, Assigned, Blocked, Unavailable }
public enum KeycloakEmployeeRoleKind { Brokerage, Bank, Organization }

public enum KeycloakUserMutationResult
{
    Succeeded,
    Conflict,
    NotFound,
    NotConfigured,
    ProviderUnavailable,
}

public sealed class KeycloakAdminUsersClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IHostEnvironment environment,
    IBrokerageManagerRoleEvidence? brokerageRoleEvidence = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public const string EmployeeRoleHttpClientName = nameof(KeycloakAdminUsersClient)+".EmployeeRole";

    public async Task<KeycloakUserSearchResult?> SearchAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var settings = ReadSettings();
        if (settings is null)
        {
            return null;
        }

        var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
        var accessToken = await GetAccessTokenAsync(client, settings, cancellationToken);
        if (accessToken is null)
        {
            return null;
        }

        var query = new List<string>
        {
            $"first={(page - 1) * pageSize}",
            $"max={pageSize + 1}",
        };
        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            BuildAdminUri(settings, $"users?{string.Join("&", query)}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        ApplyPublicHostHeaders(request, settings);
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        var users = await JsonSerializer.DeserializeAsync<List<KeycloakManagedUser>>(
            content,
            JsonOptions,
            cancellationToken) ?? [];
        var hasMore = users.Count > pageSize;
        if (hasMore)
        {
            users.RemoveAt(users.Count - 1);
        }

        return new KeycloakUserSearchResult(users, page, pageSize, hasMore);
    }

    // Read only: exact realm subject, never a username/email search or credential mutation.
    public async Task<KeycloakAccountState> ReadAccountStateAsync(string subject, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty)
            return KeycloakAccountState.Unavailable;

        var settings = ReadSettings();
        if (settings is null) return KeycloakAccountState.Unavailable;
        try
        {
            var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
            var token = await GetAccessTokenAsync(client, settings, cancellationToken);
            if (string.IsNullOrWhiteSpace(token)) return KeycloakAccountState.Unavailable;
            using var request = new HttpRequestMessage(HttpMethod.Get,
                BuildAdminUri(settings, $"users/{Uri.EscapeDataString(subject)}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            ApplyPublicHostHeaders(request, settings);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return KeycloakAccountState.Missing;
            if (!response.IsSuccessStatusCode) return KeycloakAccountState.Unavailable;

            await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("id", out var returnedId) || returnedId.ValueKind != JsonValueKind.String ||
                !string.Equals(returnedId.GetString(), subject, StringComparison.Ordinal) ||
                !root.TryGetProperty("enabled", out var enabled) ||
                enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return KeycloakAccountState.Unavailable;

            return enabled.GetBoolean() ? KeycloakAccountState.Enabled : KeycloakAccountState.Disabled;
        }
        catch (HttpRequestException) { return KeycloakAccountState.Unavailable; }
        catch (JsonException) { return KeycloakAccountState.Unavailable; }
        catch (InvalidOperationException) { return KeycloakAccountState.Unavailable; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return KeycloakAccountState.Unavailable; }
    }

    // Read effective client roles, including composite roles. No role writes or new service-account permissions.
    public async Task<KeycloakBrokerageManagerRoleState> ReadBrokerageManagerRoleStateAsync(
        string subject, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty)
            return KeycloakBrokerageManagerRoleState.Unavailable;
        // Production can opt into the least-privilege issuer evidence channel.
        // Never fall back to broader admin-role permissions on failure.
        if (configuration.GetValue<bool>("IdentityOtp:BrokerageRoleEvidenceEnabled"))
            return brokerageRoleEvidence is null ? KeycloakBrokerageManagerRoleState.Unavailable
                : await brokerageRoleEvidence.ReadAsync(subject, cancellationToken);
        var settings = ReadSettings();
        if (settings is null) return KeycloakBrokerageManagerRoleState.Unavailable;
        try
        {
            var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
            var token = await GetAccessTokenAsync(client, settings, cancellationToken);
            if (string.IsNullOrWhiteSpace(token)) return KeycloakBrokerageManagerRoleState.Unavailable;

            async Task<JsonDocument?> ReadAsync(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, BuildAdminUri(settings, path));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                ApplyPublicHostHeaders(request, settings);
                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode) return null;
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }

            using var clients = await ReadAsync("clients?clientId=charkhoone-api");
            if (clients is null || clients.RootElement.ValueKind != JsonValueKind.Array ||
                clients.RootElement.GetArrayLength() != 1)
                return KeycloakBrokerageManagerRoleState.Unavailable;
            var target = clients.RootElement[0];
            if (target.ValueKind != JsonValueKind.Object ||
                !target.TryGetProperty("clientId", out var name) || name.ValueKind != JsonValueKind.String ||
                name.GetString() != "charkhoone-api" ||
                !target.TryGetProperty("id", out var key) || key.ValueKind != JsonValueKind.String ||
                !Guid.TryParseExact(key.GetString(), "D", out var clientUuid) || clientUuid == Guid.Empty)
                return KeycloakBrokerageManagerRoleState.Unavailable;

            using var roles = await ReadAsync($"users/{Uri.EscapeDataString(subject)}/role-mappings/clients/{clientUuid:D}/composite");
            if (roles is null || roles.RootElement.ValueKind != JsonValueKind.Array)
                return KeycloakBrokerageManagerRoleState.Unavailable;
            var assigned = false;
            foreach (var role in roles.RootElement.EnumerateArray())
            {
                if (role.ValueKind != JsonValueKind.Object ||
                    !role.TryGetProperty("name", out var roleName) || roleName.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(roleName.GetString()) ||
                    !role.TryGetProperty("clientRole", out var clientRole) || clientRole.ValueKind != JsonValueKind.True ||
                    !role.TryGetProperty("containerId", out var container) || container.ValueKind != JsonValueKind.String ||
                    !string.Equals(container.GetString(), clientUuid.ToString("D"), StringComparison.Ordinal))
                    return KeycloakBrokerageManagerRoleState.Unavailable;
                if (string.Equals(roleName.GetString(), "brokerage-staff-manager", StringComparison.Ordinal))
                    assigned = true;
            }
            return assigned ? KeycloakBrokerageManagerRoleState.Assigned : KeycloakBrokerageManagerRoleState.NotAssigned;
        }
        catch (HttpRequestException) { return KeycloakBrokerageManagerRoleState.Unavailable; }
        catch (JsonException) { return KeycloakBrokerageManagerRoleState.Unavailable; }
        catch (InvalidOperationException) { return KeycloakBrokerageManagerRoleState.Unavailable; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return KeycloakBrokerageManagerRoleState.Unavailable; }
    }

    // The deployed admin gate uses a realm role; the stage application issuer uses client roles.
    // Observe both without broadening either authorization policy. An empty role result is not
    // proof that an account is ordinary or safe to disable.
    public async Task<KeycloakAccountProtectionEvidence> ReadAccountProtectionEvidenceAsync(
        string subject, CancellationToken ct)
    {
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty)
            return KeycloakAccountProtectionEvidence.Unavailable;
        var settings = ReadSettings();
        if (settings is null) return KeycloakAccountProtectionEvidence.Unavailable;
        try
        {
            var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
            var token = await GetAccessTokenAsync(client, settings, ct);
            if (string.IsNullOrWhiteSpace(token)) return KeycloakAccountProtectionEvidence.Unavailable;

            async Task<(HttpStatusCode Status, JsonDocument? Body)> ReadAsync(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, BuildAdminUri(settings, path));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                ApplyPublicHostHeaders(request, settings);
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode) return (response.StatusCode, null);
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                return (response.StatusCode, await JsonDocument.ParseAsync(stream, cancellationToken: ct));
            }

            var target = $"users/{Uri.EscapeDataString(subject)}";
            var accountRead = await ReadAsync(target);
            using var account = accountRead.Body;
            if (accountRead.Status == HttpStatusCode.NotFound) return KeycloakAccountProtectionEvidence.Missing;
            if (account is null || account.RootElement.ValueKind != JsonValueKind.Object ||
                !account.RootElement.TryGetProperty("id", out var returnedId) || returnedId.ValueKind != JsonValueKind.String ||
                !string.Equals(returnedId.GetString(), subject, StringComparison.Ordinal) ||
                !account.RootElement.TryGetProperty("enabled", out var enabled) ||
                enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return KeycloakAccountProtectionEvidence.Unavailable;

            var realmRead = await ReadAsync($"{target}/role-mappings/realm/composite");
            using var realm = realmRead.Body;
            if (realm is null || !TryReadRoleNames(realm.RootElement, false, null, out var realmNames))
                return KeycloakAccountProtectionEvidence.Unavailable;
            if (realmNames.Contains("platform-admin", StringComparer.Ordinal))
                return KeycloakAccountProtectionEvidence.ProtectedRoleObserved;

            var clientsRead = await ReadAsync("clients?clientId=charkhoone-api");
            using var clients = clientsRead.Body;
            if (clients is null || clients.RootElement.ValueKind != JsonValueKind.Array ||
                clients.RootElement.GetArrayLength() != 1) return KeycloakAccountProtectionEvidence.Unavailable;
            var api = clients.RootElement[0];
            if (api.ValueKind != JsonValueKind.Object ||
                !api.TryGetProperty("clientId", out var name) || name.ValueKind != JsonValueKind.String ||
                name.GetString() != "charkhoone-api" ||
                !api.TryGetProperty("id", out var key) || key.ValueKind != JsonValueKind.String ||
                !Guid.TryParseExact(key.GetString(), "D", out var clientUuid) || clientUuid == Guid.Empty)
                return KeycloakAccountProtectionEvidence.Unavailable;
            var rolesRead = await ReadAsync($"{target}/role-mappings/clients/{clientUuid:D}/composite");
            using var roles = rolesRead.Body;
            if (roles is null || !TryReadRoleNames(roles.RootElement, true, clientUuid.ToString("D"), out var clientNames))
                return KeycloakAccountProtectionEvidence.Unavailable;
            if (clientNames.Contains("platform-admin", StringComparer.Ordinal) ||
                clientNames.Contains("brokerage-staff-manager", StringComparer.Ordinal))
                return KeycloakAccountProtectionEvidence.ProtectedRoleObserved;

            // Other clients, groups, provider administrators, future roles and local memberships
            // are not classified here. Never infer delegated mutation eligibility.
            return KeycloakAccountProtectionEvidence.Unclassified;
        }
        catch (HttpRequestException) { return KeycloakAccountProtectionEvidence.Unavailable; }
        catch (JsonException) { return KeycloakAccountProtectionEvidence.Unavailable; }
        catch (InvalidOperationException) { return KeycloakAccountProtectionEvidence.Unavailable; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return KeycloakAccountProtectionEvidence.Unavailable; }
    }

    // Display-only evidence for a bounded page in the central administrator's directory.
    // Only exclusive customer or an unambiguous exact realm administrator role is labeled; never use
    // this evidence to grant access or decide whether an account may be changed.
    public async Task<Dictionary<string,string>> ReadVerifiedDirectoryAccountKindsAsync(
        IEnumerable<string> pageSubjects, CancellationToken ct, bool exportSnapshot = false)
    {
        var maximumSubjects = exportSnapshot ? 100 : 25;
        var subjects = pageSubjects.Where(s => Guid.TryParseExact(s, "D", out var id) &&
                id != Guid.Empty && id.ToString("D") == s)
            .Distinct(StringComparer.Ordinal).Take(maximumSubjects + 1).ToArray();
        var result = new Dictionary<string,string>(StringComparer.Ordinal);
        var settings = ReadSettings();
        if (settings is null || subjects.Length == 0 || subjects.Length > maximumSubjects) return result;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
            var token = await GetAccessTokenAsync(client, settings, budget.Token);
            if (string.IsNullOrWhiteSpace(token)) return result;

            async Task<JsonDocument?> ReadAsync(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, BuildAdminUri(settings, path));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                ApplyPublicHostHeaders(request, settings);
                using var response = await client.SendAsync(request, budget.Token);
                if (!response.IsSuccessStatusCode) return null;
                await using var stream = await response.Content.ReadAsStreamAsync(budget.Token);
                return await JsonDocument.ParseAsync(stream, cancellationToken: budget.Token);
            }

            using var clients = await ReadAsync("clients?clientId=charkhoone-api");
            if (clients is null || clients.RootElement.ValueKind != JsonValueKind.Array ||
                clients.RootElement.GetArrayLength() != 1) return result;
            var api = clients.RootElement[0];
            if (api.ValueKind != JsonValueKind.Object ||
                !api.TryGetProperty("clientId", out var name) || name.ValueKind != JsonValueKind.String ||
                name.GetString() != "charkhoone-api" ||
                !api.TryGetProperty("id", out var key) || key.ValueKind != JsonValueKind.String ||
                !Guid.TryParseExact(key.GetString(), "D", out var clientUuid) || clientUuid == Guid.Empty)
                return result;

            async Task<(string Subject,string Kind)?> AccountKindAsync(string subject)
            {
                try
                {
                    var path = $"users/{Uri.EscapeDataString(subject)}/role-mappings";
                    using var roles = await ReadAsync($"{path}/clients/{clientUuid:D}/composite");
                    if (roles is null || !TryReadRoleNames(roles.RootElement, true, clientUuid.ToString("D"), out var clientNames))
                        return null;
                    // Do not infer a partner manager/employee category from an issuer role alone.
                    var customerCandidate = clientNames.Count == 1 && clientNames[0] == "customer";
                    var adminCandidate = clientNames.Count == 0 || (clientNames.Count == 1 && clientNames[0] == "platform-admin");
                    if (!customerCandidate && !adminCandidate) return null;
                    using var realm = await ReadAsync($"{path}/realm/composite");
                    if (realm is null || !TryReadRoleNames(realm.RootElement, false, null, out var realmNames) ||
                        realmNames.Any(n => n is "internal-staff" or "bank-staff" or "organization-staff" or
                            "brokerage-staff-manager" or "brokerage-staff" or "bank-staff-employee" or "organization-staff-employee"))
                        return null;
                    var realmAdmin = realmNames.Contains("platform-admin", StringComparer.Ordinal);
                    if (customerCandidate && !realmAdmin) return (subject, "customer");
                    // PlatformAdminRole.IsAssigned specifically checks the exact realm role.
                    if (adminCandidate && realmAdmin && !realmNames.Contains("customer", StringComparer.Ordinal))
                        return (subject, "platform-admin");
                    return null;
                }
                catch (HttpRequestException) { return null; }
                catch (JsonException) { return null; }
                catch (InvalidOperationException) { return null; }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
            }

            foreach (var group in subjects.Chunk(4))
            {
                if (budget.IsCancellationRequested) break;
                var verified = await Task.WhenAll(group.Select(AccountKindAsync));
                foreach (var item in verified) if (item is { } account) result.Add(account.Subject, account.Kind);
            }
            return result;
        }
        catch (HttpRequestException) { return result; }
        catch (JsonException) { return result; }
        catch (InvalidOperationException) { return result; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return result; }
    }

    private sealed record EmployeeRoleBinding(Guid ClientId,Guid RoleId,string RoleName,HashSet<string> AllowedBaselineRoles);
    private EmployeeRoleBinding? EmployeeRoleSettings(KeycloakEmployeeRoleKind kind)
    {
        var name=kind switch {KeycloakEmployeeRoleKind.Brokerage=>"brokerage-staff",KeycloakEmployeeRoleKind.Bank=>"bank-staff-employee",KeycloakEmployeeRoleKind.Organization=>"organization-staff-employee",_=>null};
        if(name is null||!configuration.GetValue<bool>("KeycloakAdmin:"+kind+"EmployeeRoleIssuanceEnabled")||
            !Guid.TryParseExact(configuration["IdentityOtp:"+kind+"EmployeeRoleClientUuid"],"D",out var client)||client==Guid.Empty||
            !Guid.TryParseExact(configuration["IdentityOtp:"+kind+"EmployeeRoleUuid"],"D",out var role)||role==Guid.Empty)return null;
        var allowed=(configuration["IdentityOtp:StaffInitialPasswordAllowedRoleIds"]??"").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        return allowed.Count==0||allowed.Contains(role.ToString("D"))||allowed.Any(x=>!Guid.TryParseExact(x,"D",out var id)||id==Guid.Empty||id.ToString("D")!=x)
            ?null:new(client,role,name,allowed);
    }
    private static bool ExactEmployeeRole(JsonElement role,EmployeeRoleBinding binding)=>
        role.ValueKind==JsonValueKind.Object&&role.TryGetProperty("id",out var id)&&id.ValueKind==JsonValueKind.String&&id.GetString()==binding.RoleId.ToString("D")&&
        role.TryGetProperty("name",out var name)&&name.ValueKind==JsonValueKind.String&&name.GetString()==binding.RoleName&&
        role.TryGetProperty("clientRole",out var clientRole)&&clientRole.ValueKind==JsonValueKind.True&&
        role.TryGetProperty("containerId",out var container)&&container.ValueKind==JsonValueKind.String&&container.GetString()==binding.ClientId.ToString("D")&&
        role.TryGetProperty("composite",out var composite)&&composite.ValueKind==JsonValueKind.False;

    private static bool BaselineRole(JsonElement role,EmployeeRoleBinding binding)
    {
        if(role.ValueKind!=JsonValueKind.Object||!role.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.String||
            !binding.AllowedBaselineRoles.Contains(id.GetString()??"")||!role.TryGetProperty("name",out var name)||name.ValueKind!=JsonValueKind.String||
            !role.TryGetProperty("composite",out var composite)||composite.ValueKind is not(JsonValueKind.True or JsonValueKind.False)||
            !role.TryGetProperty("clientRole",out var clientRole)||clientRole.ValueKind is not(JsonValueKind.True or JsonValueKind.False)||
            !role.TryGetProperty("containerId",out var owner)||owner.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(owner.GetString()))return false;
        // An accidentally allowlisted application or administrative role is never
        // a harmless onboarding baseline. The dedicated employee role is handled separately.
        return name.GetString() is {Length:>0} n && n is not ("platform-admin" or "realm-admin" or "manage-users" or "manage-realm" or "manage-clients" or
            "brokerage-staff-manager" or "brokerage-staff" or "bank-staff" or "organization-staff" or "bank-staff-employee" or "organization-staff-employee" or "customer");
    }

    private async Task<KeycloakBrokerageEmployeeRoleState> InspectEmployeeRoleAsync(HttpClient client,AdminClientSettings settings,string token,
        EmployeeRoleBinding binding,string subject,string expectedUsernameHash,CancellationToken ct)
    {
        async Task<JsonDocument?> Read(string path){
            using var request=new HttpRequestMessage(HttpMethod.Get,BuildAdminUri(settings,path));
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);ApplyPublicHostHeaders(request,settings);
            using var response=await client.SendAsync(request,ct);
            if(!response.IsSuccessStatusCode)return null;
            await using var stream=await response.Content.ReadAsStreamAsync(ct);
            return await JsonDocument.ParseAsync(stream,cancellationToken:ct);
        }
        var target="users/"+Uri.EscapeDataString(subject);
        using var account=await Read(target);
        if(account is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        var user=account.RootElement;
        if(user.ValueKind!=JsonValueKind.Object||!user.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.String||id.GetString()!=subject||
            !user.TryGetProperty("enabled",out var enabled)||enabled.ValueKind!=JsonValueKind.True||
            !user.TryGetProperty("username",out var username)||username.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(username.GetString())||
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(username.GetString()!.Trim().ToLowerInvariant())))!=expectedUsernameHash||
            !user.TryGetProperty("requiredActions",out var actions)||actions.ValueKind!=JsonValueKind.Array||actions.GetArrayLength()!=0||
            (user.TryGetProperty("serviceAccountClientId",out var service)&&service.ValueKind!=JsonValueKind.Null))
            return KeycloakBrokerageEmployeeRoleState.Blocked;
        using var groups=await Read(target+"/groups?first=0&max=1");
        if(groups is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        if(groups.RootElement.ValueKind!=JsonValueKind.Array||groups.RootElement.GetArrayLength()!=0)return KeycloakBrokerageEmployeeRoleState.Blocked;
        using var app=await Read("clients/"+binding.ClientId.ToString("D"));
        if(app is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        if(app.RootElement.ValueKind!=JsonValueKind.Object||!app.RootElement.TryGetProperty("id",out var appId)||appId.ValueKind!=JsonValueKind.String||
            appId.GetString()!=binding.ClientId.ToString("D")||!app.RootElement.TryGetProperty("clientId",out var appName)||appName.ValueKind!=JsonValueKind.String||
            appName.GetString()!="charkhoone-api")return KeycloakBrokerageEmployeeRoleState.Blocked;
        using var role=await Read("clients/"+binding.ClientId.ToString("D")+"/roles/"+binding.RoleName);
        if(role is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        if(!ExactEmployeeRole(role.RootElement,binding))return KeycloakBrokerageEmployeeRoleState.Blocked;
        var checkedRoles=new HashSet<string>(StringComparer.Ordinal);
        async Task<bool> VerifyBaseline(JsonElement candidate){
            if(!BaselineRole(candidate,binding))return false;
            var roleId=candidate.GetProperty("id").GetString()!;
            if(!checkedRoles.Add(roleId))return true;
            if(checkedRoles.Count>32)return false;
            if(candidate.GetProperty("composite").ValueKind==JsonValueKind.False)return true;
            using var composites=await Read("roles-by-id/"+roleId+"/composites");
            if(composites is null||composites.RootElement.ValueKind!=JsonValueKind.Array||composites.RootElement.GetArrayLength()>32)return false;
            foreach(var child in composites.RootElement.EnumerateArray())if(!await VerifyBaseline(child))return false;
            return true;
        }
        using var realm=await Read(target+"/role-mappings/realm/composite");
        if(realm is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        if(realm.RootElement.ValueKind!=JsonValueKind.Array||realm.RootElement.GetArrayLength()>32)return KeycloakBrokerageEmployeeRoleState.Blocked;
        foreach(var baseline in realm.RootElement.EnumerateArray())if(!await VerifyBaseline(baseline))return KeycloakBrokerageEmployeeRoleState.Blocked;
        using var direct=await Read(target+"/role-mappings");
        if(direct is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        if(direct.RootElement.ValueKind!=JsonValueKind.Object)return KeycloakBrokerageEmployeeRoleState.Blocked;
        if(direct.RootElement.TryGetProperty("realmMappings",out var directRealm)){
            if(directRealm.ValueKind!=JsonValueKind.Array||directRealm.GetArrayLength()>32)return KeycloakBrokerageEmployeeRoleState.Blocked;
            foreach(var baseline in directRealm.EnumerateArray())if(!await VerifyBaseline(baseline))return KeycloakBrokerageEmployeeRoleState.Blocked;
        }
        if(direct.RootElement.TryGetProperty("clientMappings",out var directClients)){
            if(directClients.ValueKind!=JsonValueKind.Object)return KeycloakBrokerageEmployeeRoleState.Blocked;
            foreach(var entry in directClients.EnumerateObject()){
                if(entry.Value.ValueKind!=JsonValueKind.Object||!entry.Value.TryGetProperty("mappings",out var roles)||roles.ValueKind!=JsonValueKind.Array||roles.GetArrayLength()>32)
                    return KeycloakBrokerageEmployeeRoleState.Blocked;
                foreach(var mapped in roles.EnumerateArray())if(!ExactEmployeeRole(mapped,binding)&&!await VerifyBaseline(mapped))return KeycloakBrokerageEmployeeRoleState.Blocked;
            }
        }
        using var effective=await Read(target+"/role-mappings/clients/"+binding.ClientId.ToString("D")+"/composite");
        if(effective is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        if(effective.RootElement.ValueKind!=JsonValueKind.Array||effective.RootElement.GetArrayLength()>1||
            effective.RootElement.EnumerateArray().Any(x=>!ExactEmployeeRole(x,binding)))return KeycloakBrokerageEmployeeRoleState.Blocked;
        return effective.RootElement.GetArrayLength()==1?KeycloakBrokerageEmployeeRoleState.Assigned:KeycloakBrokerageEmployeeRoleState.EligibleUnassigned;
    }

    // Only the scope-pinned employee issuance workflow uses this default-off adapter.
    // It does not broaden the existing admin service account's permissions.
    public Task<KeycloakBrokerageEmployeeRoleState> ReadBrokerageEmployeeRoleAsync(string subject,string expectedUsernameHash,CancellationToken ct)=>
        ResolveEmployeeRoleAsync(KeycloakEmployeeRoleKind.Brokerage,subject,expectedUsernameHash,null,ct);
    public Task<KeycloakBrokerageEmployeeRoleState> AssignBrokerageEmployeeRoleAsync(string subject,string expectedUsernameHash,Func<CancellationToken,Task<bool>> stillAuthorized,CancellationToken ct)=>
        ResolveEmployeeRoleAsync(KeycloakEmployeeRoleKind.Brokerage,subject,expectedUsernameHash,stillAuthorized,ct);

    public Task<KeycloakBrokerageEmployeeRoleState> ReadScopedPartnerEmployeeRoleAsync(KeycloakEmployeeRoleKind kind,string subject,string expectedUsernameHash,CancellationToken ct)=>
        ResolveEmployeeRoleAsync(kind,subject,expectedUsernameHash,null,ct);
    public Task<KeycloakBrokerageEmployeeRoleState> AssignScopedPartnerEmployeeRoleAsync(KeycloakEmployeeRoleKind kind,string subject,string expectedUsernameHash,Func<CancellationToken,Task<bool>> stillAuthorized,CancellationToken ct)=>
        ResolveEmployeeRoleAsync(kind,subject,expectedUsernameHash,stillAuthorized,ct);

    private async Task<KeycloakBrokerageEmployeeRoleState> ResolveEmployeeRoleAsync(KeycloakEmployeeRoleKind kind,string subject,string expectedUsernameHash,Func<CancellationToken,Task<bool>>? assign,CancellationToken ct)
    {
        if(!Guid.TryParseExact(subject,"D",out var id)||id==Guid.Empty||id.ToString("D")!=subject||
            expectedUsernameHash.Length!=64||expectedUsernameHash.Any(c=>!char.IsAsciiHexDigit(c)))return KeycloakBrokerageEmployeeRoleState.Blocked;
        var binding=EmployeeRoleSettings(kind);var settings=ReadSettings(employeeRoleIssuer:true);
        if(binding is null||settings is null)return KeycloakBrokerageEmployeeRoleState.Unavailable;
        try{
            var client=httpClientFactory.CreateClient(EmployeeRoleHttpClientName);
            var token=await GetAccessTokenAsync(client,settings,ct);
            if(string.IsNullOrWhiteSpace(token))return KeycloakBrokerageEmployeeRoleState.Unavailable;
            var state=await InspectEmployeeRoleAsync(client,settings,token,binding,subject,expectedUsernameHash,ct);
            if(assign is null||state!=KeycloakBrokerageEmployeeRoleState.EligibleUnassigned)return state;
            if(!await assign(ct))return KeycloakBrokerageEmployeeRoleState.Blocked;
            var target=$"users/{subject}/role-mappings/clients/{binding.ClientId:D}";
            using var request=new HttpRequestMessage(HttpMethod.Post,BuildAdminUri(settings,target)){
                Content=new StringContent(JsonSerializer.Serialize(new[]{new{id=binding.RoleId.ToString("D"),name=binding.RoleName,clientRole=true,composite=false,containerId=binding.ClientId.ToString("D")}},JsonOptions),Encoding.UTF8,"application/json")
            };
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);ApplyPublicHostHeaders(request,settings);
            using var result=await client.SendAsync(request,ct);
            if(result.StatusCode!=HttpStatusCode.NoContent)return KeycloakBrokerageEmployeeRoleState.Unavailable;
            // HTTP success is not role evidence. Verify the exact effective role and all account gates again.
            return await InspectEmployeeRoleAsync(client,settings,token,binding,subject,expectedUsernameHash,ct);
        }
        catch(HttpRequestException){return KeycloakBrokerageEmployeeRoleState.Unavailable;}
        catch(JsonException){return KeycloakBrokerageEmployeeRoleState.Unavailable;}
        catch(InvalidOperationException){return KeycloakBrokerageEmployeeRoleState.Unavailable;}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return KeycloakBrokerageEmployeeRoleState.Unavailable;}
    }

    private static bool TryReadRoleNames(JsonElement roles, bool clientRole, string? container, out List<string> names)
    {
        names = [];
        if (roles.ValueKind != JsonValueKind.Array) return false;
        foreach (var role in roles.EnumerateArray())
        {
            if (role.ValueKind != JsonValueKind.Object ||
                !role.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(name.GetString()) ||
                !role.TryGetProperty("clientRole", out var client) ||
                client.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                client.GetBoolean() != clientRole ||
                !role.TryGetProperty("containerId", out var owner) || owner.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(owner.GetString()) ||
                (container is not null && !string.Equals(owner.GetString(), container, StringComparison.Ordinal)))
                return false;
            names.Add(name.GetString()!);
        }
        return true;
    }

    // Only the scoped admission workflow calls this. New identities have no credential,
    // role, verified phone, or login access until the separate onboarding contract succeeds.
    public async Task<(string State, Guid? Subject)> CreatePendingScopedAsync(
        CreateKeycloakUserRequest input, CancellationToken ct)
    {
        var settings = ReadSettings();
        if (settings is null) return ("unknown", null);
        var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
        var token = await GetAccessTokenAsync(client, settings, ct);
        if (string.IsNullOrWhiteSpace(token)) return ("unknown", null);
        var payload = new { username = input.Username, email = input.Email, firstName = input.FirstName,
            lastName = input.LastName, enabled = false, emailVerified = false };
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildAdminUri(settings, "users"))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        ApplyPublicHostHeaders(request, settings);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return ("conflict", null);
        if (response.StatusCode != HttpStatusCode.Created || response.Headers.Location is not { } location)
            return ("unknown", null);
        var resolved = location.IsAbsoluteUri ? location : new Uri(BuildAdminUri(settings, "users"), location);
        var path = resolved.AbsolutePath;
        var prefix = BuildAdminUri(settings, "users").AbsolutePath + "/";
        var knownOrigin = string.Equals(resolved.GetLeftPart(UriPartial.Authority), settings.BaseUrl.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
            (settings.PublicBaseUrl is not null && string.Equals(resolved.GetLeftPart(UriPartial.Authority), settings.PublicBaseUrl.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase));
        if (!knownOrigin || !string.IsNullOrEmpty(resolved.UserInfo) || !path.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(path[prefix.Length..], "D", out var subject) || subject == Guid.Empty ||
            !string.IsNullOrEmpty(resolved.Query) || !string.IsNullOrEmpty(resolved.Fragment))
            return ("unknown", null);
        try
        {
            // Never follow provider-supplied URLs. Read the exact subject from the configured realm.
            using var read = new HttpRequestMessage(HttpMethod.Get, BuildAdminUri(settings, $"users/{subject:D}"));
            read.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            ApplyPublicHostHeaders(read, settings);
            using var confirmation = await client.SendAsync(read, ct);
            if (!confirmation.IsSuccessStatusCode) return ("unknown", subject);
            await using var stream = await confirmation.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != subject.ToString("D") ||
                !root.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("username", out var name) || name.ValueKind != JsonValueKind.String ||
                !string.Equals(name.GetString(), input.Username, StringComparison.OrdinalIgnoreCase))
                return ("unknown", subject);
            return ("created", subject);
        }
        catch (HttpRequestException) { return ("unknown", subject); }
        catch (JsonException) { return ("unknown", subject); }
        catch (InvalidOperationException) { return ("unknown", subject); }
        catch (OperationCanceledException) { return ("unknown", subject); }
    }

    public async Task<KeycloakUserMutationResult> CreateAsync(
        CreateKeycloakUserRequest input,
        CancellationToken cancellationToken)
    {
        var settings = ReadSettings();
        if (settings is null)
        {
            return KeycloakUserMutationResult.NotConfigured;
        }

        var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
        var accessToken = await GetAccessTokenAsync(client, settings, cancellationToken);
        if (accessToken is null)
        {
            return KeycloakUserMutationResult.ProviderUnavailable;
        }

        var payload = new
        {
            username = input.Username.Trim(),
            email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim(),
            firstName = string.IsNullOrWhiteSpace(input.FirstName) ? null : input.FirstName.Trim(),
            lastName = string.IsNullOrWhiteSpace(input.LastName) ? null : input.LastName.Trim(),
            enabled = true,
            emailVerified = false,
            requiredActions = new[] { "UPDATE_PASSWORD" },
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            BuildAdminUri(settings, "users"))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        ApplyPublicHostHeaders(request, settings);
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode switch
        {
            HttpStatusCode.Created => KeycloakUserMutationResult.Succeeded,
            HttpStatusCode.Conflict => KeycloakUserMutationResult.Conflict,
            _ when response.IsSuccessStatusCode => KeycloakUserMutationResult.Succeeded,
            _ => KeycloakUserMutationResult.ProviderUnavailable,
        };
    }

    public async Task<KeycloakUserMutationResult> SetEnabledAsync(
        string userId,
        bool enabled,
        CancellationToken cancellationToken,
        Func<string, CancellationToken, Task<bool>>? isReservedUsername = null,
        bool requireDisabled = false)
    {
        var settings = ReadSettings();
        if (settings is null)
        {
            return KeycloakUserMutationResult.NotConfigured;
        }

        var client = httpClientFactory.CreateClient(nameof(KeycloakAdminUsersClient));
        var accessToken = await GetAccessTokenAsync(client, settings, cancellationToken);
        if (accessToken is null)
        {
            return KeycloakUserMutationResult.ProviderUnavailable;
        }

        var target = BuildAdminUri(settings, $"users/{Uri.EscapeDataString(userId)}");
        using var getRequest = new HttpRequestMessage(HttpMethod.Get, target);
        getRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        ApplyPublicHostHeaders(getRequest, settings);
        using var currentResponse = await client.SendAsync(getRequest, cancellationToken);
        if (currentResponse.StatusCode == HttpStatusCode.NotFound)
        {
            return KeycloakUserMutationResult.NotFound;
        }

        if (!currentResponse.IsSuccessStatusCode)
        {
            return KeycloakUserMutationResult.ProviderUnavailable;
        }

        await using var content = await currentResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        var current = document.RootElement;
        if (current.ValueKind != JsonValueKind.Object ||
            !current.TryGetProperty("id", out var returnedId) || returnedId.ValueKind != JsonValueKind.String ||
            !string.Equals(returnedId.GetString(), userId, StringComparison.Ordinal) ||
            !current.TryGetProperty("username", out var username) || username.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(username.GetString()) ||
            !current.TryGetProperty("enabled", out var state) ||
            state.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return KeycloakUserMutationResult.ProviderUnavailable;
        }
        if (enabled && isReservedUsername is not null && await isReservedUsername(username.GetString()!, cancellationToken))
            return KeycloakUserMutationResult.Conflict;
        if (requireDisabled && state.GetBoolean()) return KeycloakUserMutationResult.Conflict;
        if (state.GetBoolean() == enabled) return KeycloakUserMutationResult.Succeeded;

        // Only the requested account state may change. Never round-trip roles, attributes,
        // credentials or other identity metadata from the provider's representation.
        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, target)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { enabled }, JsonOptions), Encoding.UTF8, "application/json"),
        };
        updateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        ApplyPublicHostHeaders(updateRequest, settings);
        using var updateResponse = await client.SendAsync(updateRequest, cancellationToken);
        return updateResponse.StatusCode == HttpStatusCode.NotFound
            ? KeycloakUserMutationResult.NotFound
            : updateResponse.IsSuccessStatusCode
                ? KeycloakUserMutationResult.Succeeded
                : KeycloakUserMutationResult.ProviderUnavailable;
    }

    private async Task<string?> GetAccessTokenAsync(
        HttpClient client,
        AdminClientSettings settings,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(settings.BaseUrl, $"realms/{Uri.EscapeDataString(settings.Realm)}/protocol/openid-connect/token"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = settings.ClientId,
                ["client_secret"] = settings.ClientSecret,
            }),
        };
        ApplyPublicHostHeaders(request, settings);
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        return document.RootElement.TryGetProperty("access_token", out var token)
            ? token.GetString()
            : null;
    }

    private AdminClientSettings? ReadSettings(bool employeeRoleIssuer = false)
    {
        var baseUrlText = configuration["KeycloakAdmin:BaseUrl"]?.Trim();
        var realm = configuration["KeycloakAdmin:Realm"]?.Trim();
        var provisioningClientId = configuration["KeycloakAdmin:ClientId"]?.Trim();
        var provisioningClientSecret = configuration["KeycloakAdmin:ClientSecret"];
        var clientId = employeeRoleIssuer ? configuration["KeycloakAdmin:EmployeeRoleClientId"]?.Trim() : provisioningClientId;
        var clientSecret = employeeRoleIssuer ? configuration["KeycloakAdmin:EmployeeRoleClientSecret"] : provisioningClientSecret;
        // Never fall back to the existing provisioning service, whose user-management
        // role can bypass fine-grained role mapping policies at the identity provider.
        if (employeeRoleIssuer && (string.IsNullOrWhiteSpace(provisioningClientId) || string.IsNullOrWhiteSpace(provisioningClientSecret) ||
            string.Equals(clientId, provisioningClientId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(clientSecret, provisioningClientSecret, StringComparison.Ordinal))) return null;
        var authorityText = configuration["Authentication:Authority"]?.Trim();
        Uri? publicBaseUrl = null;
        if (Uri.TryCreate(authorityText, UriKind.Absolute, out var authorityUri)
            && authorityUri.Scheme == Uri.UriSchemeHttps
            && string.Equals(authorityUri.AbsolutePath.TrimEnd('/'), $"/realms/{realm}", StringComparison.Ordinal))
        {
            publicBaseUrl = new Uri(authorityUri.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
        }
        var baseUrlIsInternalIdentityApi = baseUrlText is not null
            && Uri.TryCreate(baseUrlText, UriKind.Absolute, out var internalUrl)
            && internalUrl.Scheme == Uri.UriSchemeHttp
            && string.Equals(internalUrl.Host, "charkhoone-identity-admin", StringComparison.OrdinalIgnoreCase)
            && internalUrl.Port == 8080;
        if (string.IsNullOrWhiteSpace(baseUrlText)
            || string.IsNullOrWhiteSpace(realm)
            || string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(clientSecret)
            || !Uri.TryCreate(baseUrlText, UriKind.Absolute, out var baseUrl)
            || (baseUrl.Scheme != Uri.UriSchemeHttps && !baseUrlIsInternalIdentityApi && !environment.IsDevelopment())
            || !string.IsNullOrEmpty(baseUrl.UserInfo)
            || !string.IsNullOrEmpty(baseUrl.Query)
            || !string.IsNullOrEmpty(baseUrl.Fragment)
            || baseUrl.AbsolutePath != "/")
        {
            return null;
        }

        var matchesPublicAuthority = publicBaseUrl is not null
            && Uri.Compare(
                new Uri(baseUrl.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute),
                publicBaseUrl,
                UriComponents.AbsoluteUri,
                UriFormat.SafeUnescaped,
                StringComparison.OrdinalIgnoreCase) == 0;
        if (!baseUrlIsInternalIdentityApi && !matchesPublicAuthority && !environment.IsDevelopment())
        {
            return null;
        }

        return new AdminClientSettings(baseUrl, realm, clientId, clientSecret, publicBaseUrl);
    }

    private static void ApplyPublicHostHeaders(HttpRequestMessage request, AdminClientSettings settings)
    {
        if (settings.PublicBaseUrl is null)
        {
            return;
        }

        var publicHost = settings.PublicBaseUrl.Authority;
        request.Headers.Host = publicHost;
        request.Headers.TryAddWithoutValidation("X-Forwarded-Host", publicHost);
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", Uri.UriSchemeHttps);
    }

    private static Uri BuildAdminUri(AdminClientSettings settings, string path) =>
        new(settings.BaseUrl, $"admin/realms/{Uri.EscapeDataString(settings.Realm)}/{path}");

    private sealed record AdminClientSettings(
        Uri BaseUrl,
        string Realm,
        string ClientId,
        string ClientSecret,
        Uri? PublicBaseUrl);
}

public sealed record CreateKeycloakUserRequest(
    string Username,
    string? Email,
    string? FirstName,
    string? LastName);
