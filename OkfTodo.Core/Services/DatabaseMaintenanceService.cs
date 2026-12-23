namespace Photino.Okf_Todo.Services;

public sealed class DatabaseMaintenanceService
{
    public Task<DatabaseMaintenanceResult> PrepareRestoreAsync(CancellationToken cancellationToken) =>
        throw new BridgeException(
            "NotSupportedInWeb",
            "Raw database file replacement is disabled in web mode. Use Workspace Export or server-side database backups.");

    public Task<DatabaseMaintenanceResult> PrepareResetAsync(DatabaseResetRequest request, CancellationToken cancellationToken) =>
        throw new BridgeException(
            "NotSupportedInWeb",
            "Raw database reset is disabled in web mode. Manage workspaces or database lifecycle on the server.");
}

public static class DatabaseResetModes
{
    public const string Empty = "EMPTY";
    public const string Sample = "SAMPLE";
}

public static class DatabaseOperationTypes
{
    public const string Restore = "RESTORE";
    public const string ResetEmpty = "RESET_EMPTY";
    public const string ResetSample = "RESET_SAMPLE";
}

public sealed record DatabaseResetRequest(string? Mode, string? Confirmation);

public sealed record DatabaseMaintenanceResult(
    bool Cancelled,
    string? Operation,
    string? SourceFileName,
    string? TargetFileName,
    string? TargetPath,
    string? SafetyBackupPath,
    bool RequiresRestart)
{
    public static DatabaseMaintenanceResult CancelledResult { get; } =
        new(true, null, null, null, null, null, false);
}
