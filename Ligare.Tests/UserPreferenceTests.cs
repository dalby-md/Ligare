using Ligare.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ligare.Tests;

public sealed class UserPreferenceTests : IDisposable
{
    private sealed class PreferencePath : IAppPreferencePathProvider
    {
        private readonly string path = Path.Combine(Path.GetTempPath(), $"ligare-prefs-{Guid.NewGuid():N}.json");
        public string GetPreferencesPath() => path;
    }

    private readonly PreferencePath user = new();
    private readonly PreferencePath otherUser = new();

    public void Dispose()
    {
        File.Delete(user.GetPreferencesPath());
        File.Delete(otherUser.GetPreferencesPath());
    }

    private AppPreferenceService Preferences(TestDatabase db, PreferencePath? path = null) =>
        new(db.DbContext, path ?? user, NullLogger<AppPreferenceService>.Instance);

    [Fact]
    public async Task LegacyColumnsBecomeAPersonalLayoutAndSurviveFirstWrite()
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        await service.SaveTaskExportColumnPreferenceAsync(new(["TITLE", "STATUS"], "RECIPE",
            new Dictionary<string, string> { ["TITLE"] = "DESC" }), default);
        var original = await service.GetExportLayoutsAsync(default);
        var migrated = Assert.Single(original.Personal);
        Assert.Equal("My default layout", migrated.Name);
        Assert.Equal(migrated.Id, original.SelectedId);
        Assert.Equal(["TITLE", "STATUS"], migrated.Columns);
        Assert.Equal("RECIPE", migrated.SortMode);
        Assert.Equal("DESC", migrated.SortDirections["TITLE"]);
        await service.UpdateExportLayoutsAsync(new("use", "support"), default);
        await service.SaveLayoutPreferenceAsync(new(null, null, "STACKED"), default);
        var reopened = await Preferences(db).GetExportLayoutsAsync(default);
        Assert.Equal("support", reopened.SelectedId);
        Assert.Equal(migrated.Columns, Assert.Single(reopened.Personal).Columns);
        Assert.Equal("DESC", reopened.Personal[0].SortDirections["TITLE"]);
    }

    [Fact]
    public async Task PersonalLayoutChangesAreIsolatedAndDoNotModifyBuiltIns()
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        var other = Preferences(db, otherUser);
        var created = await service.UpdateExportLayoutsAsync(new("create", Name: " Daily ", Columns: ["title"]), default);
        var id = created.SelectedId;
        Assert.Equal("Daily", created.Personal.Single(layout => layout.Id == id).Name);
        await service.UpdateExportLayoutsAsync(new("save", id, Columns: ["STATUS", "ID"], SortMode: "RECIPE"), default);
        await service.UpdateExportLayoutsAsync(new("rename", id, "Standup"), default);
        var updated = await service.GetExportLayoutsAsync(default);
        var standup = updated.Personal.Single(layout => layout.Name == "Standup");
        Assert.Equal(id, standup.Id);
        Assert.Equal(["STATUS", "ID"], standup.Columns);
        Assert.Equal("RECIPE", standup.SortMode);
        Assert.Equal(["brief", "support", "full"], updated.BuiltIn.Select(layout => layout.Id));
        Assert.Single((await other.GetExportLayoutsAsync(default)).Personal);
        await Assert.ThrowsAsync<ValidationException>(() => other.UpdateExportLayoutsAsync(new("delete", id), default));
        Assert.Equal(id, (await service.GetExportLayoutsAsync(default)).SelectedId);
    }

    [Theory]
    [InlineData("save", "brief")]
    [InlineData("rename", "support")]
    [InlineData("delete", "full")]
    [InlineData("use", "unknown")]
    [InlineData("save", "missing")]
    [InlineData("unrecognized", "saved")]
    public async Task UnknownOrReadOnlyLayoutCannotBeChanged(string action, string id)
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.UpdateExportLayoutsAsync(new(action, id, "Test", ["TITLE"]), default));
        Assert.False(File.Exists(user.GetPreferencesPath()));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("My default layout")]
    [InlineData("  essential COLUMNS ")]
    [InlineData("A\nB")]
    public async Task InvalidAndDuplicateNamesAreRejected(string name)
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            service.UpdateExportLayoutsAsync(new("create", Name: name, Columns: ["TITLE"]), default));
        Assert.Equal("name", error.Field);
    }

    [Fact]
    public async Task InvalidSaveLeavesThePreviousLayoutIntact()
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        var created = await service.UpdateExportLayoutsAsync(new("create", Name: "Review", Columns: ["ID"]), default);
        var id = created.SelectedId;
        foreach (var request in new ExportLayoutChange[]
        {
            new("save", id, Columns: []),
            new("save", id, Columns: ["TITLE", "TITLE"]),
            new("save", id, Columns: ["BODY"]),
            new("save", id, Columns: ["ID"], SortMode: "INVALID"),
            new("save", id, Columns: ["TITLE"], SortDirections: new Dictionary<string, string> { ["TITLE"] = "bad" }),
            new("rename", id, new string('a', 81))
        })
            await Assert.ThrowsAsync<ValidationException>(() => service.UpdateExportLayoutsAsync(request, default));
        var stored = await Preferences(db).GetExportLayoutsAsync(default);
        Assert.Equal(["ID"], stored.Personal.Single(layout => layout.Name == "Review").Columns);
        Assert.Equal(id, stored.SelectedId);
    }

    [Fact]
    public async Task DeletingLastPersonalLayoutDoesNotResurrectLegacyColumns()
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        var original = await service.GetExportLayoutsAsync(default);
        await service.UpdateExportLayoutsAsync(new("delete", original.SelectedId), default);
        var reopened = await Preferences(db).GetExportLayoutsAsync(default);
        Assert.Empty(reopened.Personal);
        Assert.Equal("brief", reopened.SelectedId);
    }

    [Fact]
    public async Task ConcurrentCreatesPreserveOtherLayoutsAndPreferences()
    {
        await using var db = await TestDatabase.CreateAsync();
        await Task.WhenAll(
            Preferences(db).UpdateExportLayoutsAsync(new("create", Name: "Weekly", Columns: ["TITLE"]), default),
            Preferences(db).UpdateExportLayoutsAsync(new("create", Name: "Monthly", Columns: ["ID"]), default),
            Preferences(db).SaveLayoutPreferenceAsync(new(null, null, "STACKED"), default));
        var reopened = Preferences(db);
        Assert.Equal(3, (await reopened.GetExportLayoutsAsync(default)).Personal.Count);
        Assert.Equal("STACKED", (await reopened.GetLayoutPreferenceAsync(default)).LayoutMode);
    }

    [Fact]
    public async Task SimultaneousRecipeLayoutAndEditorChangesStayWithTheirUser()
    {
        await using var db = await TestDatabase.CreateAsync();
        await Task.WhenAll(
            Preferences(db).SaveEditorPreferenceAsync(new("HTML", "MARKDOWN", 420), default),
            Preferences(db).SaveLayoutPreferenceAsync(new(null, null, "STACKED", ColorScheme: "DARK"), default),
            Preferences(db).SaveTaskExportColumnPreferenceAsync(new(["TITLE", "STATUS"], "RECIPE",
                new Dictionary<string, string> { ["TITLE"] = "DESC" }), default));

        var reloaded = Preferences(db);
        var recipe = await reloaded.GetTaskExportColumnPreferenceAsync(default);
        Assert.Equal(["TITLE", "STATUS"], recipe.Columns);
        Assert.Equal("RECIPE", recipe.SortMode);
        Assert.Equal("DESC", recipe.SortDirections["TITLE"]);
        Assert.Equal(420, (await reloaded.GetEditorPreferenceAsync(default)).EditorHeight);
        Assert.Equal("DARK", (await reloaded.GetLayoutPreferenceAsync(default)).ColorScheme);

        var other = Preferences(db, otherUser);
        Assert.Equal(TaskMarkdownExportColumns.Default, (await other.GetTaskExportColumnPreferenceAsync(default)).Columns);
        Assert.Equal("LIGHT", (await other.GetLayoutPreferenceAsync(default)).ColorScheme);
        Assert.Equal(360, (await other.GetEditorPreferenceAsync(default)).EditorHeight);
    }

    [Theory]
    [InlineData("active", "PRIORITY")]
    [InlineData("ready", "DUE_DATE")]
    [InlineData("starred", "NEWEST_CREATED")]
    [InlineData("attention", "TASK_TYPE")]
    [InlineData("actnow", "TITLE_ASC")]
    [InlineData("waiting", "WAITING_LONGEST")]
    [InlineData("completed", "RECENTLY_UPDATED")]
    [InlineData("all", "STATUS")]
    [InlineData("trash", "OLDEST_CREATED")]
    public async Task QueueOrderPersistsIndependentlyOfRecipe(string view, string mode)
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        await service.SaveLayoutPreferenceAsync(new(null, null, null,
            TaskSortModes: new Dictionary<string, string> { [view] = mode },
            TaskSortDirections: new Dictionary<string, string> { [view] = "DESC" }), default);
        await service.SaveTaskExportColumnPreferenceAsync(new(["TITLE"], "RECIPE"), default);
        var reloaded = await Preferences(db).GetLayoutPreferenceAsync(default);
        Assert.Equal(mode, reloaded.TaskSortModes[view]);
        Assert.Equal("DESC", reloaded.TaskSortDirections[view]);
    }

    [Theory]
    [InlineData(0, "ASK", "STAY_WITH_UNDO")]
    [InlineData(14, "SAVE", "SWITCH_TO_VIEW")]
    [InlineData(365, "SAVE", "STAY_WITH_UNDO")]
    public async Task PartialLayoutChangePreservesNavigationAndDeadlines(int days, string draft, string finished)
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        await service.SaveLayoutPreferenceAsync(new(null, null, null,
            UnsavedChangesAction: draft, UpcomingDeadlineDays: days, FinishedTaskNavigation: finished), default);
        await service.SaveLayoutPreferenceAsync(new(null, null, null, ShowOwner: true), default);
        var actual = await Preferences(db).GetLayoutPreferenceAsync(default);
        Assert.True(actual.ShowOwner);
        Assert.Equal(days, actual.UpcomingDeadlineDays);
        Assert.Equal(draft, actual.UnsavedChangesAction);
        Assert.Equal(finished, actual.FinishedTaskNavigation);
    }

    [Theory]
    [InlineData("taskListWidth")]
    [InlineData("taskListHeight")]
    [InlineData("layoutMode")]
    [InlineData("taskFilterLayout")]
    [InlineData("colorScheme")]
    [InlineData("fontSize")]
    [InlineData("unsavedChangesAction")]
    [InlineData("finishedTaskNavigation")]
    [InlineData("upcomingDeadlineDays")]
    [InlineData("taskSortModes")]
    [InlineData("taskSortDirections")]
    public async Task InvalidLayoutDoesNotOverwriteExistingSettings(string field)
    {
        await using var db = await TestDatabase.CreateAsync();
        var service = Preferences(db);
        await service.SaveLayoutPreferenceAsync(new(null, null, "STACKED"), default);
        var change = new LayoutPreferenceSaveRequest(null, null, "AUTO");
        var badSort = new Dictionary<string, string> { ["active"] = "unknown" };
        change = field switch
        {
            "taskListWidth" => change with { TaskListWidth = 159 },
            "taskListHeight" => change with { TaskListHeight = 119 },
            "layoutMode" => change with { LayoutMode = "unknown" },
            "taskFilterLayout" => change with { TaskFilterLayout = "unknown" },
            "colorScheme" => change with { ColorScheme = "unknown" },
            "fontSize" => change with { FontSize = "unknown" },
            "unsavedChangesAction" => change with { UnsavedChangesAction = "discard" },
            "finishedTaskNavigation" => change with { FinishedTaskNavigation = "unknown" },
            "upcomingDeadlineDays" => change with { UpcomingDeadlineDays = 366 },
            "taskSortModes" => change with { TaskSortModes = badSort },
            "taskSortDirections" => change with { TaskSortDirections = badSort },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SaveLayoutPreferenceAsync(change, default));
        Assert.Equal(field, error.Field);
        Assert.Equal("STACKED", (await Preferences(db).GetLayoutPreferenceAsync(default)).LayoutMode);
    }

    [Theory]
    [InlineData(200, "HTML", "MARKDOWN")]
    [InlineData(1800, "MARKDOWN", "WYSIWYG")]
    public async Task EditorHeightLimitsRoundTrip(int height, string format, string mode)
    {
        await using var db = await TestDatabase.CreateAsync();
        await Preferences(db).SaveEditorPreferenceAsync(new(format, mode, height), default);
        Assert.Equal(new EditorPreferenceDto(format, mode, height), await Preferences(db).GetEditorPreferenceAsync(default));
    }

    [Theory]
    [InlineData(199, "HTML", "MARKDOWN", "editorHeight")]
    [InlineData(1801, "HTML", "MARKDOWN", "editorHeight")]
    [InlineData(300, "HTML", "PLAIN", "markdownEditType")]
    [InlineData(300, "UNKNOWN", "MARKDOWN", "bodyFormatCode")]
    public async Task InvalidEditorSettingsIdentifyTheField(int height, string format, string mode, string field)
    {
        await using var db = await TestDatabase.CreateAsync();
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Preferences(db).SaveEditorPreferenceAsync(new(format, mode, height), default));
        Assert.Equal(field, error.Field);
    }
}
