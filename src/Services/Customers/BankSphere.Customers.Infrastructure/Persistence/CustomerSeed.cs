using System.Globalization;
using BankSphere.Customers.Domain;
using BankSphere.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Customers.Infrastructure;

public static class CustomerSeed
{
    public static Task LoadAsync(CustomersDbContext database, CancellationToken cancellationToken) =>
        database.SeedBatchAsync(token => StageAsync(database, token), cancellationToken);

    private static async Task StageAsync(CustomersDbContext database, CancellationToken cancellationToken)
    {
        var ids = Enumerable.Range(0, SyntheticDataset.CustomerCount).Select(SyntheticDataset.CustomerId).ToArray();
        var existing = (await database.Customers.Where(row => ids.Contains(row.Id)).Select(row => row.Id)
            .ToListAsync(cancellationToken)).ToHashSet();
        var firstNames = new[] { "Ari", "Camille", "Dara", "Jules", "Noor", "Sasha", "Remy", "Mika" };
        var occupations = new[] { "Teacher", "Engineer", "Nurse", "Designer", "Librarian" };
        var now = SyntheticDataset.Epoch;
        for (var index = 0; index < ids.Length; index++)
        {
            if (existing.Contains(ids[index])) continue;
            var random = new Random(9010 + index);
            var suffix = index.ToString("D3", CultureInfo.InvariantCulture);
            var person = new IndividualProfile(firstNames[random.Next(firstNames.Length)], "Demo-" + suffix,
                null, new DateOnly(random.Next(1955, 2003), random.Next(1, 13), random.Next(1, 29)),
                "Example Borough", "FR", "FR");
            var customer = Customer.RegisterCustomer(CustomerType.Individual, CustomerSegment.Retail, person, null,
                new(occupations[random.Next(occupations.Length)], EmploymentStatus.Employed, null, null,
                    "EUR 30,000–70,000", "Salary", "Savings", "Household spending"), "Synthetic", "fr", "email", now, ids[index]);
            customer.UpdateContactInformation("email", $"customer-{suffix}@example.test", now);
            customer.AddIdentityDocument("Synthetic ID", "FR", new(2024, 1, 1), new(2040, 1, 1), $"synthetic-id:{suffix}", now);
            customer.VerifyIdentity(customer.IdentityDocuments.Single().Id, now.AddYears(10), now);
            customer.ChangeCustomerStatus(CustomerStatus.Active, now);
            database.Customers.Add(customer);
        }
    }
}
