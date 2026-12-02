using BankSphere.Security;
using Microsoft.Extensions.Configuration;

namespace BankSphere.Identity.Infrastructure;

public sealed class AdministrationAccess
{
    private readonly Dictionary<Guid, string> subjects = [];

    private readonly HashSet<ManagedResourceGrant> catalog = [];
    public bool Enabled { get; }
    public IReadOnlyCollection<ManagedResourceGrant> Catalog => catalog;

    public AdministrationAccess(IConfiguration configuration)
    {
        var section = configuration.GetSection("Identity:Administration");
        if (!section.GetValue<bool>("Enabled")) return;
        if (configuration.GetValue<bool>("DevelopmentAccess:Enabled") || !section.GetValue<bool>("DedicatedTenantDeployment") ||
            string.Equals(configuration["Authentication:Mode"], "Entra", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Administration requires a dedicated native Identity deployment.");

        Enabled = true;
        foreach (var resource in Enum.GetValues<BankingResource>().Where(value => value != BankingResource.FraudHistories))
        foreach (var write in new[] { false, true })
        foreach (var entry in section.GetSection($"Catalog:{(write ? "Write" : "Read")}:{resource}").GetChildren())
        {
            if (!Guid.TryParse(entry.Value, out var id) || id == Guid.Empty)
                throw new InvalidOperationException("The administration catalog requires exact resource IDs.");
            catalog.Add(new(resource, id, write));
        }

        foreach (var capability in new[] { "Accounts", "Roles", "Audit", "Resources" })
        foreach (var entry in section.GetSection(capability).GetChildren())
        {
            if (!Guid.TryParse(entry.Value, out var subject) || subject == Guid.Empty || !subjects.TryAdd(subject, capability))
                throw new InvalidOperationException("Administration subjects must be valid and assigned to one duty only.");
        }
    }

    public bool Allows(Guid subject, string capability) => subjects.TryGetValue(subject, out var assigned) && assigned == capability;
    public bool IsAdministrator(Guid subject) => subjects.ContainsKey(subject);
}
