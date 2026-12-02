using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.SharedKernel;
using BankSphere.Transactions.Domain;
using BankSphere.Transactions.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    private static readonly string[] TransactionSummaryProperties =
        ["accountId", "amount", "currency", "customerId", "direction", "externalReference",
            "id", "status", "transactionDateUtc", "type"];

    [Fact]
    public async Task TransactionDirectoriesIntersectExactReadGrantsWithFiltersAndRouteScope()
    {
        var customer = Guid.Parse(fixture.CustomerRoute.Split('/')[2]);
        var account = Guid.Parse(fixture.AccountRoute.Split('/')[2]);
        var otherCustomer = Guid.NewGuid();
        var otherAccount = Guid.NewGuid();
        var tag = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var first = Transaction("first", account, customer, 25);
        var tied = Transaction("tied", account, customer, 25);
        var different = Transaction("different", otherAccount, customer, 50, special: true);
        var unrelated = Transaction("other", otherAccount, otherCustomer, 75);
        var hidden = Transaction("hidden", account, customer, 25);

        await using (var context = new TransactionsDbContext(fixture.Options<TransactionsDbContext>("transactions")))
        {
            context.Transactions.AddRange(first, tied, different, unrelated, hidden);
            await context.SaveChangesAsync();
        }

        var token = await TokenAsync("banking-reader");
        var parentOnly = await TokenAsync("banking-reader");
        var transactionOnly = await TokenAsync("banking-reader");
        var subject = new JsonWebToken(token).Subject;
        var parentSubject = new JsonWebToken(parentOnly).Subject;
        var transactionSubject = new JsonWebToken(transactionOnly).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:Accounts:0"] = account.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Transactions:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Transactions:1"] = tied.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Transactions:2"] = different.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Transactions:3"] = unrelated.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:Transactions:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{parentSubject}:Read:Accounts:0"] = account.ToString(),
            [$"BankingResources:Subjects:{parentSubject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{transactionSubject}:Read:Transactions:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{transactionSubject}:Write:Accounts:0"] = account.ToString(),
            [$"BankingResources:Subjects:{transactionSubject}:Write:Customers:0"] = customer.ToString()
        };
        await using var app = await fixture.BankingAppAsync("Transactions", resourceSettings: settings);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var dashboard = await DashboardJsonAsync(client, "/operations/dashboard/transactions?interval=month");
        Assert.Equal(4, Metric(dashboard, "period", "total"));
        Assert.Equal(1, Metric(dashboard, "period", "incoming"));
        Assert.Equal(3, Metric(dashboard, "period", "outgoing"));
        var amounts = dashboard.GetProperty("period").GetProperty("amountByCurrency").EnumerateArray()
            .ToDictionary(item => item.GetProperty("currency").GetString()!, item => item.GetProperty("value").GetDecimal());
        Assert.Equal(125m, amounts["EUR"]);
        Assert.Equal(50m, amounts["USD"]);
        var volumes = dashboard.GetProperty("period").GetProperty("volumeByCurrency").EnumerateArray()
            .GroupBy(item => item.GetProperty("currency").GetString()!)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.GetProperty("value").GetDecimal()));
        Assert.Equal(amounts.OrderBy(item => item.Key), volumes.OrderBy(item => item.Key));
        client.DefaultRequestHeaders.Authorization = null;

        var customerPath = $"/customers/{customer}/transactions";
        var accountPath = fixture.TransactionsRoute;
        const string directory = "/transactions";

        await ExpectAsync(directory, HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new("Bearer", await TokenAsync("banking-operator"));
        await ExpectAsync(directory, HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(4, Total(await PageAsync(directory)));
        foreach (var search in new[] { first.Id.ToString("D"), first.Id.ToString("N"), " first-" + tag[..8] + " " })
        {
            var page = await PageAsync(directory + "?search=" + Uri.EscapeDataString(search));
            var item = Assert.Single(page.GetProperty("items").EnumerateArray());
            Assert.Equal(first.Id, item.GetProperty("id").GetGuid());
            Assert.Equal(first.ExternalTransactionReference, item.GetProperty("externalReference").GetString());
            Assert.Equal(TransactionSummaryProperties, item.EnumerateObject().Select(property => property.Name).Order());
        }
        foreach (var search in new[] { hidden.Id.ToString(), hidden.ExternalTransactionReference, "%" })
            Assert.Equal(0, Total(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));

        var timestamp = Uri.EscapeDataString(different.TransactionDateUtc.ToString("O"));
        foreach (var filter in new[] { "type=Deposit", "direction=Credit", "status=Pending", "currency=usd",
                     "minAmount=50&maxAmount=50", $"fromUtc={timestamp}&toUtc={timestamp}",
                     $"accountId={otherAccount}&customerId={customer}&currency=USD&type=Deposit&direction=Credit&status=Pending&minAmount=50&maxAmount=50&fromUtc={timestamp}&toUtc={timestamp}" })
            Assert.Equal(different.Id, ItemId(await PageAsync(directory + "?" + filter)));
        Assert.Equal(2, Total(await PageAsync(directory + $"?accountId={account}")));
        Assert.Equal(3, Total(await PageAsync(directory + $"?customerId={customer}")));

        var sorted = new[] { first.Id, tied.Id }.OrderBy(id => new SqlGuid(id)).ToArray();
        for (var index = 0; index < sorted.Length; index++)
        {
            var page = await PageAsync(directory + $"?sort=amount&descending=false&pageSize=1&pageNumber={index + 1}");
            Assert.Equal(4, Total(page));
            Assert.Equal(index + 1, page.GetProperty("pageNumber").GetInt32());
            Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
            Assert.Equal(sorted[index], ItemId(page));
        }
        Assert.Equal(unrelated.Id, ItemId(await PageAsync(directory + "?sort=amount&pageSize=1")));
        var beyond = await PageAsync(directory + "?pageNumber=5&pageSize=1");
        Assert.Equal(4, Total(beyond));
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        foreach (var sort in new[] { "date", "type", "direction", "status", "currency", "externalReference" })
            Assert.Equal(4, (await PageAsync(directory + "?sort=" + sort)).GetProperty("items").GetArrayLength());

        Assert.Equal(3, Total(await PageAsync(customerPath)));
        Assert.Equal(2, Total(await PageAsync(accountPath)));
        Assert.Equal(0, Total(await PageAsync(customerPath + $"?customerId={otherCustomer}")));
        Assert.Equal(0, Total(await PageAsync(accountPath + $"?accountId={otherAccount}")));
        Assert.Equal(different.Id, ItemId(await PageAsync(customerPath + $"?accountId={otherAccount}")));
        var legacy = await PageAsync(accountPath + $"?search={first.Id}");
        Assert.True(Assert.Single(legacy.GetProperty("items").EnumerateArray()).GetProperty("isSynthetic").GetBoolean());
        await ExpectAsync($"/accounts/{otherAccount}/transactions", HttpStatusCode.NotFound);
        await ExpectAsync($"/customers/{otherCustomer}/transactions", HttpStatusCode.NotFound);
        await ExpectAsync($"/transactions/{hidden.Id}", HttpStatusCode.NotFound);

        foreach (var invalid in new[] { "pageNumber=0", "pageSize=101", "sort=source", "currency=ZZZ",
                     "type=99", "direction=99", "status=99", "minAmount=-1", "maxAmount=1000000000000000", "minAmount=1.00001", "minAmount=20&maxAmount=10",
                     "fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-01T00:00:00Z",
                     "fromUtc=2026-01-01T00:00:00%2B01:00", $"accountId={Guid.Empty}", "search=" + new string('A', 101) })
            await ExpectAsync(directory + "?" + invalid, HttpStatusCode.BadRequest);

        client.DefaultRequestHeaders.Authorization = new("Bearer", parentOnly);
        foreach (var path in new[] { directory, customerPath, accountPath })
            Assert.Equal(0, Total(await PageAsync(path)));
        client.DefaultRequestHeaders.Authorization = new("Bearer", transactionOnly);
        Assert.Equal(first.Id, ItemId(await PageAsync(directory)));
        await ExpectAsync(customerPath, HttpStatusCode.NotFound);
        await ExpectAsync(accountPath, HttpStatusCode.NotFound);

        BankingTransaction Transaction(string prefix, Guid accountId, Guid customerId, decimal amount, bool special = false)
        {
            var money = new Money(amount, new Currency(special ? "USD" : "EUR"));
            var date = special ? now.AddDays(-1) : now;
            var record = new SimulatorRecord("fixture", $"{prefix}-{tag}", accountId, customerId,
                special ? TransactionType.Deposit : TransactionType.CardPayment,
                special ? TransactionStatus.Pending : TransactionStatus.Booked,
                special ? TransactionDirection.Credit : TransactionDirection.Debit,
                money, new Money(amount, new Currency(money.Currency.Code)), null, date, special ? null : date, DateOnly.FromDateTime(date.UtcDateTime),
                null, null, new("token", "protected:instrument"), "Web", "Card", "Synthetic", "Fixture",
                null, null, null, null, null, "Test", "test-batch", "directory");
            return BankingTransaction.Ingest(record, new string('A', 64), [], [], [], now);
        }

        async Task<string> TokenAsync(string role) =>
            (await fixture.TokensAsync(role)).GetProperty("access_token").GetString()!;
        async Task<JsonElement> PageAsync(string path)
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.True(response.Headers.CacheControl?.NoStore == true);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        async Task ExpectAsync(string path, HttpStatusCode expected)
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(expected, response.StatusCode);
        }
        static int Total(JsonElement page) => page.GetProperty("totalCount").GetInt32();
        static Guid ItemId(JsonElement page) => Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
    }
}
