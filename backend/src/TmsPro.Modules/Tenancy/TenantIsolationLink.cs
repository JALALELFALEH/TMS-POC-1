namespace TmsPro.Modules.Tenancy;

public sealed class TenantIsolationLink
{
    private TenantIsolationLink() { }

    public TenantIsolationLink(Guid id, Guid recordId)
    {
        Id = id;
        RecordId = recordId;
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid RecordId { get; private set; }
}
