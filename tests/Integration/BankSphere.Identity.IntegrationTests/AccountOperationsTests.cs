using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.Accounts.Domain;
using BankSphere.Accounts.Infrastructure;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task AccountLifecycleUsesAuthoritativeInputsExactGrantsVersionsAndReconciliation()
    {
        var now = DateTimeOffset.UtcNow;
        var currency = new Currency("EUR");
        var customer = Guid.NewGuid();
        var account = BankAccount.OpenAccount(customer, AccountType.Current, "TEST", "Synthetic", currency,
            "TEST", "Testing", new(100, currency), new(500, currency), "fixture", now);
        var zero = new Money(0, currency);
        await using (var db = new AccountsDbContext(fixture.Options<AccountsDbContext>("accounts")))
        {
            db.Accounts.Add(account);
            db.Set<AccountBalanceProjection>().Add(new(account.Id,
                AccountBalanceSnapshot.FromProjection(zero, zero, zero, now, "synthetic-ledger-fixture", BalanceSource.AuthoritativeLedger)));
            await db.SaveChangesAsync();
        }

        var op = (await fixture.TokensAsync("banking-reader", "banking-operator")).GetProperty("access_token").GetString()!;
        var officer = (await fixture.TokensAsync("compliance-officer")).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(op).Subject;
        var officerSubject = new JsonWebToken(officer).Subject;
        var readGrant = $"BankingResources:Subjects:{subject}:Read:Accounts:0";
        var writeGrant = $"BankingResources:Subjects:{subject}:Write:Accounts:0";
        var evidence = $"AccountActivationEvidence:{account.Id:D}";
        await using var app = await fixture.BankingAppAsync("Accounts", resourceSettings: new()
        {
            [readGrant] = account.Id.ToString(),
            [$"BankingResources:Subjects:{officerSubject}:Write:Accounts:0"] = account.Id.ToString(),
            [$"{evidence}:CustomerId"] = customer.ToString(),
            [$"{evidence}:Eligibility:CustomerEligible"] = "true",
            [$"{evidence}:Eligibility:ComplianceEligible"] = "true",
            [$"{evidence}:Eligibility:CheckedAtUtc"] = now.ToString("O"),
            [$"{evidence}:Eligibility:EvidenceReference"] = "verified-fixture"
        });
        var config = app.Services.GetRequiredService<IConfiguration>();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://accounts.test/");
        var route = $"/accounts/{account.Id}";
        client.DefaultRequestHeaders.Authorization = new("Bearer", op);

        using var balanceResponse = await client.GetAsync($"{route}/balance");
        Assert.Equal(HttpStatusCode.OK, balanceResponse.StatusCode);
        var balance = await ReadAsync(balanceResponse);
        Assert.Equal("EUR", balance.GetProperty("currency").GetString());
        Assert.Equal(0m, balance.GetProperty("bookedBalance").GetDecimal());
        Assert.Equal(0m, balance.GetProperty("availableBalance").GetDecimal());
        Assert.Equal("AuthoritativeLedger", balance.GetProperty("source").GetString());
        Assert.Equal("synthetic-ledger-fixture", balance.GetProperty("ledgerReference").GetString());

        var activate = new { expectedVersion = account.Version };
        var activationKey = Guid.NewGuid().ToString("N");
        using var readOnly = await PostAsync("activation", activate, activationKey);
        Assert.Equal(HttpStatusCode.NotFound, readOnly.StatusCode);
        config[writeGrant] = account.Id.ToString();
        using var missing = await PostAsync("activation", activate, activationKey, reconcile: true);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("idempotency.outcome_missing", (await ReadAsync(missing)).GetProperty("code").GetString());

        var duplicates = await Task.WhenAll(PostAsync("activation", activate, activationKey), PostAsync("activation", activate, activationKey));
        using var first = duplicates[0];
        using var second = duplicates[1];
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Collection(duplicates.Select(response => response.Headers.GetValues("Idempotency-Replayed").Single()).Order(),
            value => Assert.Equal("false", value), value => Assert.Equal("true", value));
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        var version = (await ReadAsync(first)).GetProperty("version").GetInt64();
        Assert.Equal(account.Version + 1, version);

        using var mismatch = await PostAsync("activation", new { expectedVersion = version }, activationKey, reconcile: true);
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Equal("idempotency.payload_mismatch", (await ReadAsync(mismatch)).GetProperty("code").GetString());

        // Losing read access also prevents a previously recorded full response from being disclosed.
        config[readGrant] = Guid.NewGuid().ToString();
        using var lostRead = await PostAsync("activation", activate, activationKey, reconcile: true);
        Assert.Equal(HttpStatusCode.NotFound, lostRead.StatusCode);
        config[readGrant] = account.Id.ToString();
        config[writeGrant] = Guid.NewGuid().ToString();
        using var lostWrite = await PostAsync("activation", activate, activationKey, reconcile: true);
        Assert.Equal(HttpStatusCode.NotFound, lostWrite.StatusCode);
        config[writeGrant] = account.Id.ToString();

        using var stale = await PostAsync("suspension", new { expectedVersion = version - 1, reason = "Test" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var denied = await PostAsync("restrictions", new { expectedVersion = version, reason = "Review", restrictionType = "Review" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", officer);
        var concurrentRestrictions = await Task.WhenAll(
            PostAsync("restrictions", new { expectedVersion = version, reason = "Review", restrictionType = "Review" }),
            PostAsync("restrictions", new { expectedVersion = version, reason = "Concurrent review", restrictionType = "Review" }));
        using var restrict = Assert.Single(concurrentRestrictions, response => response.StatusCode == HttpStatusCode.OK);
        using var lostRace = Assert.Single(concurrentRestrictions, response => response.StatusCode == HttpStatusCode.Conflict);
        var receipt = await ReadAsync(restrict);
        Assert.Equal(2, receipt.EnumerateObject().Count());
        version = receipt.GetProperty("version").GetInt64();

        client.DefaultRequestHeaders.Authorization = new("Bearer", op);
        var close = new { expectedVersion = version, reason = "Customer request" };
        var closeKey = Guid.NewGuid().ToString("N");
        using var closed = await PostAsync("closure", close, closeKey);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal("Closed", (await ReadAsync(closed)).GetProperty("status").GetString());
        using var reconciled = await PostAsync("closure", close, closeKey, reconcile: true);
        Assert.Equal(await closed.Content.ReadAsStringAsync(), await reconciled.Content.ReadAsStringAsync());

        using var historyResponse = await client.GetAsync($"{route}/lifecycle-history");
        var history = (await ReadAsync(historyResponse)).EnumerateArray().ToArray();
        Assert.Equal(4, history.Length);
        Assert.Equal(officerSubject, history[2].GetProperty("changedBy").GetString());
        Assert.Equal("restriction-added", history[2].GetProperty("action").GetString());
        Assert.Equal("Customer request", history[3].GetProperty("reason").GetString());

        await using var verify = new AccountsDbContext(fixture.Options<AccountsDbContext>("accounts"));
        Assert.Equal(2, await verify.Set<MutationOutcome>().CountAsync());
        await verify.Set<MutationOutcome>().ExecuteUpdateAsync(setters => setters.SetProperty(value => value.ExpiresAtUtc, now.AddMinutes(-1)));
        using var expired = await PostAsync("closure", close, closeKey, reconcile: true);
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
        Assert.Equal("idempotency.outcome_missing", (await ReadAsync(expired)).GetProperty("code").GetString());
        await new SqlMutationOutcomeStore<AccountsDbContext>(verify).DeleteExpiredAsync(now, CancellationToken.None);
        Assert.Equal(0, await verify.Set<MutationOutcome>().CountAsync());

        async Task<HttpResponseMessage> PostAsync(string action, object command, string? key = null, bool reconcile = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{route}/{action}") { Content = JsonContent.Create(command) };
            if (key is not null) request.Headers.Add("Idempotency-Key", key);
            if (reconcile) request.Headers.Add("Idempotency-Reconcile", "true");
            return await client.SendAsync(request);
        }
    }

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();
}
