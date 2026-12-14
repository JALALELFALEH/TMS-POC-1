namespace TmsPro.Modules.Tenancy;

public sealed class TenantIsolationRecord
{
    private TenantIsolationRecord() { }

    public TenantIsolationRecord(Guid id, string reference, string description)
    {
        Id = id;
        Reference = reference;
        Description = description;
        CreatedAtUtc = DateTime.UtcNow;
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Reference { get; private set; } = null!;
    public string Description { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }

    public void ChangeDescription(string description) => Description = description;
}
