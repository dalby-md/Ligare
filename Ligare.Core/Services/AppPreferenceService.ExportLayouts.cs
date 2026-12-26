namespace Ligare.Core.Services;

public sealed record ExportLayout(string Id, string Name, IReadOnlyList<string> Columns,
    string SortMode, IReadOnlyDictionary<string, string> SortDirections);

public sealed record ExportLayouts(IReadOnlyList<ExportLayout> Personal,
    IReadOnlyList<ExportLayout> BuiltIn, string SelectedId);

public sealed record ExportLayoutChange(string Action, string? Id = null, string? Name = null,
    IReadOnlyCollection<string>? Columns = null, string? SortMode = null,
    IReadOnlyDictionary<string, string>? SortDirections = null);

public sealed partial class AppPreferenceService
{
    private static readonly ExportLayout[] BuiltInLayouts =
    [
        BuiltIn("brief", "Essential columns", ["TITLE", "LIST", "STATUS", "DEADLINE"]),
        BuiltIn("support", "Support handover", ["ID", "TITLE", "LIST", "STATUS", "PRIORITY",
            "WAITING_FOR", "OWNER", "RESPONSIBLE", "DEADLINE", "CHECKLIST", "UPDATED"]),
        BuiltIn("full", "All columns", TaskMarkdownExportColumns.All)
    ];

    private static ExportLayout BuiltIn(string id, string name, IReadOnlyList<string> columns) =>
        new(id, name, columns, TaskMarkdownExportSortModes.CurrentTaskOrder,
            TaskMarkdownExportSortDirections.Normalize(null));

    public async Task<ExportLayouts> GetExportLayoutsAsync(CancellationToken cancellationToken) =>
        ReadLayouts(await ReadPreferencesAsync(cancellationToken));

    private ExportLayouts ReadLayouts(StoredPreferences preferences)
    {
        // Migrate on first write. An empty collection means the user deleted their last layout.
        var personal = preferences.ExportLayouts ??
        [
            new ExportLayout("saved", "My default layout",
                NormalizeOrDefaultTaskExportColumns(preferences.TaskExportColumns),
                TaskMarkdownExportSortModes.Normalize(preferences.TaskExportSortMode),
                TaskMarkdownExportSortDirections.Normalize(preferences.TaskExportSortDirections))
        ];
        var selected = preferences.LastExportLayoutId;
        if (selected is null || !personal.Concat(BuiltInLayouts).Any(layout => layout.Id == selected))
            selected = personal.FirstOrDefault()?.Id ?? BuiltInLayouts[0].Id;
        return new ExportLayouts(personal, BuiltInLayouts, selected);
    }

    public async Task<ExportLayouts> UpdateExportLayoutsAsync(ExportLayoutChange change, CancellationToken cancellationToken)
    {
        // Apply just the requested operation to the latest file, including edits from other tabs.
        var fileLock = GetFileLock();
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            var preferences = await ReadPreferencesCoreAsync(throwOnIoError: true, cancellationToken);
            var current = ReadLayouts(preferences);
            var personal = current.Personal.ToList();
            var index = personal.FindIndex(layout => layout.Id == change.Id);
            var selected = current.SelectedId;
            switch (change.Action)
            {
                case "use" when index >= 0 || BuiltInLayouts.Any(layout => layout.Id == change.Id):
                    selected = change.Id!;
                    if (selected == current.SelectedId && preferences.ExportLayouts is not null)
                        return current;
                    break;
                case "create":
                    selected = Guid.NewGuid().ToString("N");
                    personal.Add(FromChange(selected, ValidateName(change.Name, personal), change));
                    break;
                case "save" when index >= 0:
                    selected = personal[index].Id;
                    personal[index] = FromChange(selected, personal[index].Name, change);
                    break;
                case "rename" when index >= 0:
                    personal[index] = personal[index] with
                    {
                        Name = ValidateName(change.Name, personal.Where(layout => layout.Id != change.Id))
                    };
                    break;
                case "delete" when index >= 0:
                    personal.RemoveAt(index);
                    if (selected == change.Id)
                        selected = personal.FirstOrDefault()?.Id ?? BuiltInLayouts[0].Id;
                    break;
                default:
                    throw new ValidationException("This layout is unavailable or read-only. Reopen Export tasks to refresh.", "id");
            }

            await WritePreferencesCoreAsync(preferences with
            {
                ExportLayouts = personal,
                LastExportLayoutId = selected
            }, cancellationToken);
            return new ExportLayouts(personal, BuiltInLayouts, selected);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private static ExportLayout FromChange(string id, string name, ExportLayoutChange change) =>
        new(id, name, TaskMarkdownExportColumns.Normalize(change.Columns ?? []),
            TaskMarkdownExportSortModes.Normalize(change.SortMode),
            TaskMarkdownExportSortDirections.Normalize(change.SortDirections));

    private static string ValidateName(string? value, IEnumerable<ExportLayout> personal)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80 || name.Any(char.IsControl))
            throw new ValidationException("Enter a layout name of 1 to 80 characters.", "name");
        if (personal.Concat(BuiltInLayouts).Any(layout => string.Equals(layout.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException("A layout with this name already exists.", "name");
        return name;
    }
}
