using Xunit;

namespace TmsPro.Tenancy.IntegrationTests;

public sealed class TenantIsolationTests : IAsyncDisposable
{
    private readonly IsolationScenarios scenarios = new();

    [Fact] public Task MT01_A_reads_own_rows() => scenarios.MT01();
    [Fact] public Task MT02_B_reads_own_rows() => scenarios.MT02();
    [Fact] public Task MT03_A_cannot_read_B_rows() => scenarios.MT03();
    [Fact] public Task MT04_A_cannot_update_B_rows() => scenarios.MT04();
    [Fact] public Task MT05_A_cannot_delete_B_rows() => scenarios.MT05();
    [Fact] public Task MT06_A_cannot_insert_B_rows() => scenarios.MT06();
    [Fact] public Task MT07_missing_context_is_denied() => scenarios.MT07();
    [Fact] public Task MT08_invalid_context_is_denied() => scenarios.MT08();
    [Fact] public Task MT09_ownership_cannot_change() => scenarios.MT09();
    [Fact] public Task MT10_duplicate_reference_in_one_tenant_is_denied() => scenarios.MT10();
    [Fact] public Task MT11_same_reference_in_different_tenants_is_allowed() => scenarios.MT11();
    [Fact] public Task MT12_foreign_keys_require_matching_tenants() => scenarios.MT12();
    [Fact] public Task MT13_ignoring_query_filters_does_not_ignore_RLS() => scenarios.MT13();
    [Fact] public Task MT14_raw_SQL_is_tenant_scoped() => scenarios.MT14();
    [Fact] public Task MT15_pooled_connections_do_not_leak_tenants() => scenarios.MT15();
    [Fact] public Task MT16_concurrent_operations_do_not_leak_tenants() => scenarios.MT16();
    [Fact] public Task MT17_rollback_clears_tenant_and_discards_changes() => scenarios.MT17();
    [Fact] public Task MT18_exception_and_cancellation_clear_tenant() => scenarios.MT18();
    [Fact] public Task MT19_runtime_cannot_escalate_or_bypass_RLS() => scenarios.MT19();
    [Fact] public Task MT20_P0_health_and_connectivity() => scenarios.MT20();

    public ValueTask DisposeAsync() => scenarios.DisposeAsync();
}
