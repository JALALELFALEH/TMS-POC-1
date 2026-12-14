namespace TmsPro.Infrastructure.Access;

internal static class AccessPermissions
{
    internal const string Profile = "tenant.profile.read";
    internal const string UsersRead = "users.read";
    internal const string UsersCreate = "users.create";
    internal const string UsersUpdate = "users.update";
    internal const string UsersDisable = "users.disable";
    internal const string RolesRead = "roles.read";
    internal const string RolesCreate = "roles.create";
    internal const string RolesUpdate = "roles.update";
    internal const string RolesAssign = "roles.assign";
    internal const string RecordsRead = "isolation_records.read";
    internal const string RecordsCreate = "isolation_records.create";

    internal static readonly string[] All =
    [
        Profile, UsersRead, UsersCreate, UsersUpdate, UsersDisable, RolesRead, RolesCreate,
        RolesUpdate, RolesAssign, RecordsRead, RecordsCreate,
    ];
}
