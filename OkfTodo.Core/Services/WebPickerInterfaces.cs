namespace Photino.Okf_Todo.Services;

public interface IBackupDestinationPicker
{
    Task<string?> PickAsync(
        string suggestedFileName,
        string? initialDirectory,
        CancellationToken cancellationToken);
}

public interface ITaskMarkdownExportDestinationPicker
{
    Task<string?> PickAsync(
        string suggestedFileName,
        string? initialDirectory,
        CancellationToken cancellationToken);
}

public interface IDatabaseRestoreSourcePicker
{
    Task<string?> PickAsync(
        string? initialDirectory,
        CancellationToken cancellationToken);
}

public interface IAutomaticBackupDirectoryPicker
{
    Task<string?> PickDirectoryAsync(
        string? initialDirectory,
        CancellationToken cancellationToken);
}

public sealed class WebUnsupportedPicker :
    IBackupDestinationPicker,
    ITaskMarkdownExportDestinationPicker,
    IDatabaseRestoreSourcePicker,
    IAutomaticBackupDirectoryPicker
{
    public Task<string?> PickAsync(string suggestedFileName, string? initialDirectory, CancellationToken cancellationToken) =>
        throw new BridgeException("NotSupportedInWeb", "Use the browser download endpoint instead of a native desktop file dialog.");

    public Task<string?> PickAsync(string? initialDirectory, CancellationToken cancellationToken) =>
        throw new BridgeException("NotSupportedInWeb", "Database restore from local file dialogs is disabled in web mode.");

    public Task<string?> PickDirectoryAsync(string? initialDirectory, CancellationToken cancellationToken) =>
        throw new BridgeException("NotSupportedInWeb", "Automatic local folder backups are managed on the server in web mode.");
}

public sealed class ApplicationLifetimeService
{
    public ApplicationCloseResult RequestClose(TimeSpan? closeDelay = null) =>
        new(false);
}

public sealed record ApplicationCloseResult(bool Closing);

public sealed class WebNoOpExternalLinkLauncher : IExternalLinkLauncher
{
    public void Open(Uri uri)
    {
        // In browser mode, links are opened client-side rather than spawning a server OS process.
    }
}
