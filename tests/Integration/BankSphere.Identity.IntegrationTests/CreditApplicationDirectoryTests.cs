using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.CreditAssessment.Domain;
using BankSphere.CreditAssessment.Infrastructure;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task CreditDirectoriesIntersectExactReadGrantsWithFiltersAndCustomerScope()
    {
        var customer = Guid.NewGuid();
        var otherCustomer = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var first = Application(customer);
        var tied = Application(customer);
        var assigned = Application(otherCustomer, special: true);
        var draft = Application(otherCustomer, submit: false);
        var hidden = Application(customer);
        await using (var context = new CreditAssessmentDbContext(fixture.Options<CreditAssessmentDbContext>("credit")))
        {
            context.Applications.AddRange(first, tied, assigned, draft, hidden);
            await context.SaveChangesAsync();
        }

        var token = await TokenAsync("banking-reader");
        var parentOnly = await TokenAsync("banking-reader");
        var caseOnly = await TokenAsync("banking-reader");
        var officerOnly = await TokenAsync("credit-officer");
        var subject = new JsonWebToken(token).Subject;
        var parentSubject = new JsonWebToken(parentOnly).Subject;
        var caseSubject = new JsonWebToken(caseOnly).Subject;
        var officerSubject = new JsonWebToken(officerOnly).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:CreditApplications:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:CreditApplications:1"] = tied.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:CreditApplications:2"] = assigned.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:CreditApplications:3"] = draft.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:CreditApplications:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{parentSubject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{caseSubject}:Read:CreditApplications:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{caseSubject}:Write:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{officerSubject}:Read:CreditApplications:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{officerSubject}:Read:Customers:0"] = customer.ToString()
        };
        await using var app = await fixture.BankingAppAsync("CreditAssessment", resourceSettings: settings);
        using var client = app.GetTestClient();
        const string directory = "/credit-applications";
        var scoped = $"/customers/{customer}/credit-applications";

        await ExpectAsync(directory, HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new("Bearer", officerOnly);
        await ExpectAsync(directory, HttpStatusCode.Forbidden);
        await ExpectAsync(scoped, HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(4, Total(await PageAsync(directory)));
        foreach (var search in new[] { first.Id.ToString("D"), first.Id.ToString("N"), " " + first.ApplicationNumber[..20] + " " })
            Assert.Equal(first.Id, ItemId(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));
        foreach (var search in new[] { hidden.Id.ToString(), hidden.ApplicationNumber, "%", "_" })
            Assert.Equal(0, Total(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));

        var timestamp = Uri.EscapeDataString(assigned.SubmittedAtUtc!.Value.ToString("O"));
        foreach (var filter in new[] { "status=Assessing", "loanProductId=Mortgage", "loanPurpose=Housing",
                     "minAmount=2000&maxAmount=2000", "currency=usd", $"fromUtc={timestamp}&toUtc={timestamp}",
                     "assignedCreditOfficerId=officer-1" })
            Assert.Equal(assigned.Id, ItemId(await PageAsync(directory + "?" + filter)));
        var summary = Assert.Single((await PageAsync(directory + "?status=Assessing")).GetProperty("items").EnumerateArray());
        Assert.Equal("officer-1", summary.GetProperty("assignedCreditOfficerId").GetString());
        string[] fields = ["applicationNumber", "assignedCreditOfficerId", "currency", "customerId", "id",
            "loanProductId", "loanPurpose", "requestedAmount", "status", "submittedAtUtc", "termMonths"];
        Assert.Equal(fields, summary.EnumerateObject().Select(property => property.Name).Order());
        var draftSummary = Assert.Single((await PageAsync(directory + "?status=Draft")).GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, draftSummary.GetProperty("submittedAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, draftSummary.GetProperty("assignedCreditOfficerId").ValueKind);
        Assert.Equal(0, Total(await PageAsync(directory + $"?status=Draft&toUtc={timestamp}")));

        var sorted = new[] { first.Id, tied.Id }.OrderBy(id => new SqlGuid(id)).ToArray();
        for (var index = 0; index < sorted.Length; index++)
        {
            var page = await PageAsync(scoped + $"?sort=amount&descending=false&pageSize=1&pageNumber={index + 1}");
            Assert.Equal(2, Total(page));
            Assert.Equal(index + 1, page.GetProperty("pageNumber").GetInt32());
            Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
            Assert.Equal(sorted[index], ItemId(page));
        }
        Assert.Equal(assigned.Id, ItemId(await PageAsync(directory + "?sort=amount&pageSize=1")));
        var beyond = await PageAsync(scoped + "?pageNumber=3&pageSize=1");
        Assert.Equal(2, Total(beyond));
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        foreach (var sort in new[] { "date", "applicationNumber", "status", "loanProductId", "currency", "termMonths" })
            Assert.Equal(4, (await PageAsync(directory + "?sort=" + sort)).GetProperty("items").GetArrayLength());

        Assert.Equal(2, Total(await PageAsync(directory + $"?customerId={otherCustomer}")));
        Assert.Equal(2, Total(await PageAsync(scoped + $"?customerId={customer}")));
        Assert.Equal(0, Total(await PageAsync(scoped + $"?customerId={otherCustomer}")));
        await ExpectAsync($"/customers/{otherCustomer}/credit-applications", HttpStatusCode.NotFound);
        await ExpectAsync($"{directory}/{hidden.Id}/status", HttpStatusCode.NotFound);
        await ExpectAsync($"{directory}/{first.Id}/status", HttpStatusCode.OK);

        foreach (var invalid in new[] { "pageNumber=0", "pageSize=101", "sort=source", "status=99", "currency=ZZZ",
                     "minAmount=-1", "maxAmount=1000000000000000", "minAmount=1.00001", "minAmount=20&maxAmount=10",
                     $"customerId={Guid.Empty}", "search=" + new string('A', 101), "loanPurpose=" + new string('A', 251),
                     "assignedCreditOfficerId=%20", "fromUtc=2026-01-01T00:00:00%2B01:00",
                     "fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-01T00:00:00Z" })
            await ExpectAsync(directory + "?" + invalid, HttpStatusCode.BadRequest);

        client.DefaultRequestHeaders.Authorization = new("Bearer", parentOnly);
        Assert.Equal(0, Total(await PageAsync(directory)));
        Assert.Equal(0, Total(await PageAsync(scoped)));
        client.DefaultRequestHeaders.Authorization = new("Bearer", caseOnly);
        Assert.Equal(first.Id, ItemId(await PageAsync(directory)));
        await ExpectAsync(scoped, HttpStatusCode.NotFound);

        CreditApplication Application(Guid owner, bool special = false, bool submit = true)
        {
            var currency = new Currency(special ? "USD" : "EUR");
            var date = special ? now.AddDays(-1) : now;
            var application = CreditApplication.CreateDraftApplication(owner, special ? "Mortgage" : "Personal",
                special ? "Housing" : "Travel", new(special ? 2000 : 1000, currency), special ? 24 : 12, "Synthetic",
                new("Employed", new(3000, currency), new(500, currency), new(100, currency), new(700, currency)), date);
            if (submit)
            {
                application.AddIncomeSource("Salary", new(3000, currency), "protected:salary", date);
                application.AttachDocument("Payslip", "protected:payslip", date);
                application.SubmitApplication(date);
            }
            if (special) application.BeginAssessment("officer-1", date);
            return application;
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
