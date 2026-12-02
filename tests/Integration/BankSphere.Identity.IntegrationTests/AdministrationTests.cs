using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.TestHost;
using BankSphere.Identity.Infrastructure;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed class AdministrationTests(IdentityFixture fixture) : IClassFixture<IdentityFixture>
{
    [Fact]
    public async Task SeparateDutiesProtectAccountsAndAuditAndRoleChangesRevokeLiveSessions()
    {
        const string prefix = "/identity/administration";
        var (operatorUser, operatorPassword) = await fixture.UserAsync();
        var (roleUser, rolePassword) = await fixture.UserAsync();
        var (auditor, auditorPassword) = await fixture.UserAsync();
        var (target, targetPassword) = await fixture.UserAsync("banking-operator");
        var operatorToken = await fixture.TokensForAsync(operatorUser, operatorPassword);
        var roleToken = await fixture.TokensForAsync(roleUser, rolePassword);
        var auditorToken = await fixture.TokensForAsync(auditor, auditorPassword);
        var targetToken = await fixture.TokensForAsync(target, targetPassword);
        await using var app = await fixture.CreateIdentityAppAsync(administration: new()
        {
            ["Identity:Administration:Enabled"] = "true",
            ["Identity:Administration:DedicatedTenantDeployment"] = "true",
            ["Identity:Administration:Accounts:0"] = operatorUser.Id.ToString(),
            ["Identity:Administration:Roles:0"] = roleUser.Id.ToString(),
            ["Identity:Administration:Audit:0"] = auditor.Id.ToString()
        });

        using var accounts = fixture.Client(Access(operatorToken), app);
        using var roles = fixture.Client(Access(roleToken), app);
        using var reader = fixture.Client(Access(auditorToken), app);
        using var ordinary = fixture.Client(Access(targetToken), app);
        using var disabled = fixture.Client(Access(operatorToken));
        using var anonymous = fixture.Client(app: app);
        await Expect(HttpStatusCode.Unauthorized, anonymous.GetAsync(prefix + "/users"));
        await Expect(HttpStatusCode.Forbidden, disabled.GetAsync(prefix + "/users"));
        await Expect(HttpStatusCode.Forbidden, ordinary.GetAsync(prefix + "/users"));

        var users = await accounts.GetFromJsonAsync<JsonElement>(prefix + "/users?limit=1&search=" + Uri.EscapeDataString(target.Email!));
        var match = Assert.Single(users.GetProperty("items").EnumerateArray());
        Assert.Equal(target.Id, match.GetProperty("id").GetGuid());
        Assert.False(match.TryGetProperty("securityStamp", out _));
        Assert.False(match.TryGetProperty("passwordHash", out _));

        var subject = prefix + "/users/" + target.Id;
        await Expect(HttpStatusCode.Forbidden, roles.PutAsJsonAsync(subject + "/enabled", new { enabled = false }));
        await Expect(HttpStatusCode.Forbidden, accounts.PutAsync(subject + "/roles/banking-reader", null));
        await Expect(HttpStatusCode.Forbidden, roles.PutAsync(prefix + "/users/" + roleUser.Id + "/roles/banking-reader", null));
        await Expect(HttpStatusCode.Forbidden, roles.PutAsync(prefix + "/users/" + auditor.Id + "/roles/banking-reader", null));
        await Expect(HttpStatusCode.Conflict, roles.PutAsync(subject + "/roles/fraud-reviewer", null));

        var availableRoles = await roles.GetFromJsonAsync<JsonElement>(prefix + "/roles");
        Assert.Equal(6, availableRoles.GetArrayLength());
        await Expect(HttpStatusCode.NoContent, roles.PutAsync(subject + "/roles/banking-reader", null));
        await Expect(HttpStatusCode.Unauthorized, ordinary.GetAsync("/identity/me"));
        var sessions = await accounts.GetFromJsonAsync<JsonElement>(subject + "/sessions");
        var session = Assert.Single(sessions.GetProperty("items").EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, session.GetProperty("revokedAtUtc").ValueKind);
        Assert.False(session.TryGetProperty("securityStamp", out _));

        await Expect(HttpStatusCode.Forbidden, accounts.GetAsync(prefix + "/audit"));
        var audit = await reader.GetFromJsonAsync<JsonElement>(prefix + "/audit?actor=" + roleUser.Id + "&entity=" + target.Id);
        var record = Assert.Single(audit.GetProperty("items").EnumerateArray());
        Assert.Equal("role.assigned", record.GetProperty("action").GetString());
        Assert.Equal("banking-reader", record.GetProperty("resultingState").GetString());
        Assert.False(string.IsNullOrWhiteSpace(record.GetProperty("correlationId").GetString()));

        using var sessionOne = fixture.Client(Access(await fixture.TokensForAsync(target, targetPassword)), app);
        using var sessionTwo = fixture.Client(Access(await fixture.TokensForAsync(target, targetPassword)), app);
        var firstId = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(
            sessionOne.DefaultRequestHeaders.Authorization!.Parameter).GetClaim("sid").Value;
        await Expect(HttpStatusCode.NoContent, accounts.DeleteAsync(subject + "/sessions/" + firstId));
        await Expect(HttpStatusCode.Unauthorized, sessionOne.GetAsync("/identity/me"));
        await Expect(HttpStatusCode.OK, sessionTwo.GetAsync("/identity/me"));
        await Expect(HttpStatusCode.NoContent, accounts.PutAsJsonAsync(subject + "/enabled", new { enabled = false }));
        await Expect(HttpStatusCode.Unauthorized, sessionTwo.GetAsync("/identity/me"));
        await Expect(HttpStatusCode.NoContent, accounts.PutAsJsonAsync(subject + "/enabled", new { enabled = true }));
        using var active = fixture.Client(Access(await fixture.TokensForAsync(target, targetPassword)), app);
        await Expect(HttpStatusCode.OK, active.GetAsync("/identity/me"));
        await Expect(HttpStatusCode.NoContent, roles.DeleteAsync(subject + "/roles/banking-reader"));
        await Expect(HttpStatusCode.Unauthorized, active.GetAsync("/identity/me"));
    }

    [Fact]
    public async Task ManagedReadAndWriteGrantsAreIndependentAndLiveForOnlyTheAssignedSubject()
    {
        const string prefix = "/identity/administration";
        var (administrator, password) = await fixture.UserAsync();
        var (target, targetPassword) = await fixture.UserAsync("banking-reader");
        var other = Access(await fixture.TokensAsync("banking-reader"));
        var administratorToken = Access(await fixture.TokensForAsync(administrator, password));
        var targetToken = Access(await fixture.TokensForAsync(target, targetPassword));
        var customer = Guid.Parse(fixture.CustomerRoute.Split('/')[2]);
        await using var app = await fixture.CreateIdentityAppAsync(administration: new()
        {
            ["Identity:Administration:Enabled"] = "true",
            ["Identity:Administration:DedicatedTenantDeployment"] = "true",
            ["Identity:Administration:Resources:0"] = administrator.Id.ToString(),
            ["Identity:Administration:Catalog:Read:Customers:0"] = customer.ToString(),
            ["Identity:Administration:Catalog:Write:Customers:0"] = customer.ToString()
        });
        await using var customers = await fixture.BankingAppAsync("Customers", identityApp: app);
        using var bank = customers.GetTestClient();
        using var admin = fixture.Client(administratorToken, app);
        using var subject = fixture.Client(targetToken, app);
        var grant = prefix + "/users/" + target.Id + "/grants/Customers/" + customer;
        bank.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", targetToken);
        await Expect(HttpStatusCode.NotFound, bank.GetAsync(fixture.CustomerRoute));
        await Expect(HttpStatusCode.Forbidden, subject.PutAsync(grant + "/read", null));
        await Expect(HttpStatusCode.Forbidden, admin.PutAsync(prefix + "/users/" + administrator.Id + "/grants/Customers/" + customer + "/read", null));
        await Expect(HttpStatusCode.Forbidden, admin.PutAsync(prefix + "/users/" + target.Id + "/grants/Customers/" + Guid.NewGuid() + "/read", null));
        await Expect(HttpStatusCode.NoContent, admin.PutAsync(grant + "/write", null));
        await Expect(HttpStatusCode.Unauthorized, bank.GetAsync(fixture.CustomerRoute));

        bank.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Access(await fixture.TokensForAsync(target, targetPassword)));
        await Expect(HttpStatusCode.NotFound, bank.GetAsync(fixture.CustomerRoute));
        await Expect(HttpStatusCode.NoContent, admin.PutAsync(grant + "/read", null));
        bank.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Access(await fixture.TokensForAsync(target, targetPassword)));
        await Expect(HttpStatusCode.OK, bank.GetAsync(fixture.CustomerRoute));
        await Expect(HttpStatusCode.NoContent, admin.DeleteAsync(grant + "/read"));
        await Expect(HttpStatusCode.Unauthorized, bank.GetAsync(fixture.CustomerRoute));
        bank.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Access(await fixture.TokensForAsync(target, targetPassword)));
        await Expect(HttpStatusCode.NotFound, bank.GetAsync(fixture.CustomerRoute));
        bank.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", other);
        await Expect(HttpStatusCode.NotFound, bank.GetAsync(fixture.CustomerRoute));

        var grants = await admin.GetFromJsonAsync<JsonElement>(prefix + "/users/" + target.Id + "/grants");
        Assert.True(Assert.Single(grants.EnumerateArray()).GetProperty("write").GetBoolean());
        var history = await admin.GetFromJsonAsync<JsonElement>(prefix + "/users/" + target.Id + "/grant-history");
        Assert.Equal(3, history.GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("Authentication:Mode", "Entra")]
    [InlineData("Identity:Administration:DedicatedTenantDeployment", "false")]
    [InlineData("DevelopmentAccess:Enabled", "true")]
    public void AdministrationRejectsUnsupportedDeploymentBoundaries(string key, string value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Identity:Administration:Enabled"] = "true",
            ["Identity:Administration:DedicatedTenantDeployment"] = "true"
        };
        settings[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        Assert.Throws<InvalidOperationException>(() => new AdministrationAccess(configuration));
    }

    private static string Access(JsonElement tokens) => tokens.GetProperty("access_token").GetString()!;

    private static async Task Expect(HttpStatusCode code, Task<HttpResponseMessage> response)
    {
        using var actual = await response;
        Assert.Equal(code, actual.StatusCode);
    }
}
