using System.Text.Json.Serialization;

namespace BankSphere.Security;

// Returned only for the subject of an independently validated native Identity bearer session.
public sealed record ManagedResourceGrant([property: JsonConverter(typeof(JsonStringEnumConverter<BankingResource>))] BankingResource Resource, Guid ResourceId, bool Write);

public sealed record ManagedResourceScope(ManagedResourceGrant[] Grants)
{
    public const string Header = "X-BankSphere-Resource-Scope";
}
