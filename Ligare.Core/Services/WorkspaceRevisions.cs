using System.Collections.Concurrent;

namespace Ligare.Core.Services;

// A cache hint for a single Ligare instance. A restart also invalidates existing browser revisions.
public sealed class WorkspaceRevisions
{
    private readonly ConcurrentDictionary<Guid, Guid> _revisions = new();

    public Guid Get(Guid workspaceId) => _revisions.GetOrAdd(workspaceId, static _ => Guid.NewGuid());

    public void MarkChanged(Guid workspaceId) => _revisions[workspaceId] = Guid.NewGuid();
}
