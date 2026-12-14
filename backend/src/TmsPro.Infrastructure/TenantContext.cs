namespace TmsPro.Infrastructure;

internal sealed class TenantContext(Guid? tenantId)
{
    internal Guid? TenantId { get; } = tenantId is not null && tenantId != Guid.Empty ? tenantId : null;

    internal Guid RequireTenant() =>
        TenantId ?? throw new UnauthorizedAccessException("A trusted tenant context is required.");
}
