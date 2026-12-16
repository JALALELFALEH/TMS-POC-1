using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Payments;

namespace TmsPro.Modules.FeatureManagement;

public sealed record FeatureDefinition(
    Guid Id, string Code, string Name, string Description, bool IsActive, bool IsImplemented,
    int? ConfigurationSchemaVersion, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

public sealed record FeatureDependency(Guid FeatureId, Guid RequiredFeatureId);
public sealed record FeaturePermission(Guid FeatureId, string PermissionCode);

public sealed class TenantFeature
{
    public Guid TenantId { get; set; }
    public Guid FeatureId { get; set; }
    public bool IsEnabled { get; set; }
    public int? ConfigurationLimit { get; set; }
    public decimal? ApprovalThresholdMad { get; set; }
    public int? ConfigurationSchemaVersion { get; set; }
    public Guid GrantedByUserId { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long Version { get; set; }
}

public sealed record EffectiveFeature(bool Available, string[] BlockedBy);

public sealed class FeatureAvailability(
    IReadOnlyCollection<FeatureDefinition> definitions,
    IReadOnlyCollection<FeatureDependency> dependencies,
    IReadOnlyCollection<FeaturePermission> mappings,
    IReadOnlyCollection<TenantFeature> grants)
{
    public const string PocFeature = "POC_CONFIGURABLE_ACTION";
    public const string PocPermission = "poc_configurable_action.execute";
    public const int DefaultLimit = 10;
    public const int MaximumLimit = 10000;
    public const int SchemaVersion = 1;

    private readonly Dictionary<Guid, FeatureDefinition> definitionsById = definitions.ToDictionary(row => row.Id);
    private readonly Dictionary<Guid, TenantFeature> grantsById = grants.ToDictionary(row => row.FeatureId);
    private readonly ILookup<Guid, Guid> required = dependencies.ToLookup(row => row.FeatureId, row => row.RequiredFeatureId);
    private readonly ILookup<string, Guid> mapped = mappings.ToLookup(row => row.PermissionCode, row => row.FeatureId);

    public IReadOnlyCollection<FeatureDefinition> Definitions => definitions;
    public IReadOnlyCollection<FeatureDependency> Dependencies => dependencies;
    public IReadOnlyCollection<FeaturePermission> Mappings => mappings;
    public TenantFeature? Grant(Guid id) => grantsById.GetValueOrDefault(id);

    public EffectiveFeature Evaluate(Guid id)
    {
        var blocked = BlockedParents(id, [id]);
        return new(IsConfiguredAndActive(id) && blocked.Length == 0, blocked);
    }

    public bool Allows(string permission, string requiredFeature)
    {
        var mapping = mapped[permission].ToArray();
        return mapping.Any(id => definitionsById.GetValueOrDefault(id)?.Code == requiredFeature) &&
            mapping.All(id => definitionsById.GetValueOrDefault(id)?.IsImplemented == true && Evaluate(id).Available);
    }

    public bool IsDelegable(string permission)
    {
        if (permission == PaymentPolicy.Create) return Allows(permission, PaymentPolicy.Feature);
        if (permission == PocPermission)
        {
            return Allows(permission, PocFeature);
        }
        if (permission is InvoicePolicy.Create or InvoicePolicy.Update or InvoicePolicy.Validate)
        {
            return Allows(permission, InvoicePolicy.Feature);
        }
        return mapped[permission].All(id =>
            definitionsById.GetValueOrDefault(id)?.IsImplemented == true && Evaluate(id).Available);
    }

    private string[] BlockedParents(Guid id, HashSet<Guid> path) =>
        required[id].Where(parent => !IsAvailable(parent, path))
            .Select(parent => definitionsById.GetValueOrDefault(parent)?.Code ?? "Unknown dependency")
            .Order(StringComparer.Ordinal).ToArray();

    private bool IsAvailable(Guid id, HashSet<Guid> path)
    {
        if (!path.Add(id)) return false;
        try
        {
            return IsConfiguredAndActive(id) && required[id].All(parent => IsAvailable(parent, path));
        }
        finally
        {
            path.Remove(id);
        }
    }

    private bool IsConfiguredAndActive(Guid id) =>
        definitionsById.TryGetValue(id, out var definition) && definition.IsActive &&
        Grant(id) is { IsEnabled: true } grant &&
        (definition.ConfigurationSchemaVersion is null ||
         (definition.ConfigurationSchemaVersion == SchemaVersion && grant.ConfigurationSchemaVersion == SchemaVersion &&
          (definition.Code == InvoiceApproval.Feature
              ? grant.ApprovalThresholdMad is > 0 and <= InvoiceApproval.MaximumThreshold
              : grant.ConfigurationLimit is >= 1 and <= MaximumLimit)));
}
