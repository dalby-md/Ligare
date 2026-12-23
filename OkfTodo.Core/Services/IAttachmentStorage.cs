using Microsoft.Extensions.Options;
using OkfTodo.Core.Options;

namespace Photino.Okf_Todo.Services;

public interface IAttachmentStorage
{
    Task<(byte[] DbBytes, string? StorageKey)> StoreAsync(
        Guid workspaceId,
        int taskId,
        string fileName,
        byte[] content,
        CancellationToken cancellationToken);

    Task<byte[]> ReadAsync(
        byte[] dbBytes,
        string? storageKey,
        CancellationToken cancellationToken);

    Task DeleteAsync(string? storageKey, CancellationToken cancellationToken);
}

public sealed class ConfigurableAttachmentStorage(IOptions<AttachmentOptions> options) : IAttachmentStorage
{
    private readonly AttachmentOptions _options = options.Value;

    public async Task<(byte[] DbBytes, string? StorageKey)> StoreAsync(
        Guid workspaceId,
        int taskId,
        string fileName,
        byte[] content,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(_options.Storage, AttachmentStorageModes.FileSystem, StringComparison.OrdinalIgnoreCase))
        {
            return (content, null);
        }

        var safeExtension = Path.GetExtension(fileName);
        if (safeExtension.Length > 16 || safeExtension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            safeExtension = string.Empty;
        }

        var key = Path.Combine(workspaceId.ToString("N"), $"{taskId}_{Guid.NewGuid():N}{safeExtension}");
        var fullPath = Path.Combine(Path.GetFullPath(_options.FileSystemRoot), key);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, content, cancellationToken);
        return ([], key);
    }

    public async Task<byte[]> ReadAsync(
        byte[] dbBytes,
        string? storageKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return dbBytes;
        }

        var root = Path.GetFullPath(_options.FileSystemRoot);
        var fullPath = Path.GetFullPath(Path.Combine(root, storageKey));
        if (!fullPath.StartsWith(root, StringComparison.Ordinal))
        {
            throw new BridgeException("InvalidStorageKey", "Invalid attachment storage path.");
        }

        if (!File.Exists(fullPath))
        {
            throw new BridgeException("NotFound", "Attachment file was not found in storage.");
        }

        return await File.ReadAllBytesAsync(fullPath, cancellationToken);
    }

    public Task DeleteAsync(string? storageKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return Task.CompletedTask;
        }

        var root = Path.GetFullPath(_options.FileSystemRoot);
        var fullPath = Path.GetFullPath(Path.Combine(root, storageKey));
        if (fullPath.StartsWith(root, StringComparison.Ordinal) && File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        return Task.CompletedTask;
    }
}
