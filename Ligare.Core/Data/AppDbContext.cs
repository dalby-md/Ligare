using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Ligare.Core.Data;

public sealed class AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>
{
    private readonly ICurrentUserContext _currentUser;

    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        ICurrentUserContext? currentUser = null)
        : base(options)
    {
        _currentUser = currentUser ?? AmbientUserContext.System();
    }

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<WorkspaceMember> WorkspaceMembers => Set<WorkspaceMember>();

    public DbSet<WorkspaceInvite> WorkspaceInvites => Set<WorkspaceInvite>();

    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();

    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();

    public DbSet<Issue> Issues => Set<Issue>();

    public DbSet<ImageAsset> Images => Set<ImageAsset>();

    public DbSet<TaskItem> TaskItems => Set<TaskItem>();

    public DbSet<TaskList> TaskLists => Set<TaskList>();

    public DbSet<TaskType> TaskTypes => Set<TaskType>();

    public DbSet<TaskStatus> TaskStatuses => Set<TaskStatus>();

    public DbSet<TaskPriority> TaskPriorities => Set<TaskPriority>();

    public DbSet<TaskSource> TaskSources => Set<TaskSource>();

    public DbSet<TaskWaitingFor> TaskWaitingFors => Set<TaskWaitingFor>();

    public DbSet<TaskComment> TaskComments => Set<TaskComment>();

    public DbSet<TaskLogEntry> TaskLogEntries => Set<TaskLogEntry>();

    public DbSet<TaskLogType> TaskLogTypes => Set<TaskLogType>();

    public DbSet<TaskChecklistItem> TaskChecklistItems => Set<TaskChecklistItem>();

    public DbSet<TaskAttachment> TaskAttachments => Set<TaskAttachment>();

    public DbSet<TaskTag> TaskTags => Set<TaskTag>();

    public DbSet<TaskTaskTag> TaskTaskTags => Set<TaskTaskTag>();

    public DbSet<TaskRelation> TaskRelations => Set<TaskRelation>();

    public DbSet<TaskRelationType> TaskRelationTypes => Set<TaskRelationType>();

    public DbSet<BodyFormat> BodyFormats => Set<BodyFormat>();

    private bool BypassTenantFilter => _currentUser.BypassTenantFilter;

    private Guid? CurrentWorkspaceId => _currentUser.WorkspaceId;

    public bool IsSqliteProvider =>
        string.Equals(Database.ProviderName, "Microsoft.EntityFrameworkCore.Sqlite", StringComparison.OrdinalIgnoreCase);

    public bool IsPostgresProvider =>
        Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

    public static bool ContainsCaseInsensitive(string? value, string search) =>
        SqliteConnectionSetupInterceptor.EvaluateCaseInsensitiveContains(value, search);

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddInterceptors(SqliteConnectionSetupInterceptor.Instance);
    }

    public override int SaveChanges()
    {
        return SaveChanges(acceptAllChangesOnSuccess: true);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampMultiUserMetadata();

        if (!HasPendingSelectedLookupChanges() || Database.CurrentTransaction is not null)
        {
            NormalizeSelectedLookups();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        using var transaction = Database.BeginTransaction();
        NormalizeSelectedLookups();
        var affected = base.SaveChanges(acceptAllChangesOnSuccess);
        transaction.Commit();
        return affected;
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        StampMultiUserMetadata();

        if (!HasPendingSelectedLookupChanges() || Database.CurrentTransaction is not null)
        {
            await NormalizeSelectedLookupsAsync(cancellationToken);
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        await NormalizeSelectedLookupsAsync(cancellationToken);
        var affected = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return affected;
    }

    private void StampMultiUserMetadata()
    {
        var workspaceId = _currentUser.WorkspaceId;
        var userId = _currentUser.UserId;
        var displayName = string.IsNullOrWhiteSpace(_currentUser.DisplayName)
            ? _currentUser.Email
            : _currentUser.DisplayName;

        foreach (var entry in ChangeTracker.Entries<IWorkspaceScoped>())
        {
            if (entry.State == EntityState.Added && entry.Entity.WorkspaceId == Guid.Empty)
            {
                if (workspaceId is null || workspaceId == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        $"Cannot create {entry.Entity.GetType().Name} without an active WorkspaceId.");
                }

                entry.Entity.WorkspaceId = workspaceId.Value;
            }
        }

        foreach (var entry in ChangeTracker.Entries<TaskItem>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedByUserId ??= userId;
                entry.Entity.UpdatedByUserId ??= userId;
                if (entry.Entity.ConcurrencyStamp == Guid.Empty)
                {
                    entry.Entity.ConcurrencyStamp = Guid.NewGuid();
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                if (userId is not null)
                {
                    entry.Entity.UpdatedByUserId = userId;
                }

                entry.Entity.ConcurrencyStamp = Guid.NewGuid();
            }
        }

        foreach (var entry in ChangeTracker.Entries<TaskComment>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.AuthorUserId ??= userId;
                if (string.IsNullOrWhiteSpace(entry.Entity.AuthorName))
                {
                    entry.Entity.AuthorName = displayName;
                }
            }
        }

        foreach (var entry in ChangeTracker.Entries<TaskLogEntry>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.AuthorUserId ??= userId;
                if (string.IsNullOrWhiteSpace(entry.Entity.AuthorName))
                {
                    entry.Entity.AuthorName = displayName;
                }
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var isSqlite = IsSqliteProvider;
        // PostgreSQL folds unquoted identifiers to lowercase in raw SQL expressions.
        string Column(string name) => IsPostgresProvider ? $"\"{name}\"" : name;

        if (isSqlite)
        {
            modelBuilder.HasDbFunction(
                typeof(AppDbContext).GetMethod(
                    nameof(ContainsCaseInsensitive),
                    [typeof(string), typeof(string)])!)
                .HasName(SqliteConnectionSetupInterceptor.CaseInsensitiveContainsFunctionName);
        }

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.Property(u => u.DisplayName).HasMaxLength(200).IsRequired();
            entity.Property(u => u.CreatedUtc).IsRequired();
        });

        modelBuilder.Entity<Workspace>(entity =>
        {
            entity.Property(w => w.Name).HasMaxLength(200).IsRequired();
            entity.Property(w => w.Slug).HasMaxLength(128).IsRequired();
            entity.HasIndex(w => w.Slug).IsUnique();
            entity.Property(w => w.CreatedUtc).IsRequired();
        });

        modelBuilder.Entity<WorkspaceMember>(entity =>
        {
            entity.HasKey(m => new { m.WorkspaceId, m.UserId });
            entity.Property(m => m.Role).HasMaxLength(32).IsRequired();
            entity.Property(m => m.JoinedUtc).IsRequired();

            entity.HasOne(m => m.Workspace)
                .WithMany(w => w.Members)
                .HasForeignKey(m => m.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.User)
                .WithMany(u => u.WorkspaceMemberships)
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkspaceInvite>(entity =>
        {
            entity.Property(i => i.Email).HasMaxLength(256).IsRequired();
            entity.Property(i => i.Role).HasMaxLength(32).IsRequired();
            entity.Property(i => i.TokenHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(i => i.TokenHash).IsUnique();
            entity.HasIndex(i => new { i.Email, i.AcceptedUtc });

            entity.HasOne(i => i.Workspace)
                .WithMany(w => w.Invites)
                .HasForeignKey(i => i.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiToken>(entity =>
        {
            entity.Property(t => t.Name).HasMaxLength(200).IsRequired();
            entity.Property(t => t.TokenPrefix).HasMaxLength(24).IsRequired();
            entity.Property(t => t.TokenHash).HasMaxLength(128).IsRequired();
            entity.Property(t => t.Scopes).HasMaxLength(128).IsRequired();
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasIndex(t => new { t.UserId, t.RevokedUtc });

            entity.HasOne(t => t.User)
                .WithMany(u => u.ApiTokens)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(t => t.Workspace)
                .WithMany()
                .HasForeignKey(t => t.WorkspaceId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<UserPreference>(entity =>
        {
            entity.HasKey(p => p.UserId);
            entity.Property(p => p.PreferencesJson).IsRequired();
            entity.Property(p => p.UpdatedUtc).IsRequired();

            entity.HasOne(p => p.User)
                .WithOne(u => u.Preference)
                .HasForeignKey<UserPreference>(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Issue>(entity =>
        {
            entity.Property(issue => issue.Title).HasMaxLength(500).IsRequired();
            entity.Property(issue => issue.Status).HasMaxLength(64).IsRequired();
            entity.Property(issue => issue.BodyHtml).IsRequired();
            entity.Property(issue => issue.BodyMarkdown).IsRequired();
            entity.Property(issue => issue.EditorMode).HasMaxLength(32).IsRequired();
            entity.Property(issue => issue.CreatedUtc).IsRequired();
            entity.Property(issue => issue.ModifiedUtc).IsRequired();

            entity.HasMany(issue => issue.Images)
                .WithOne(image => image.Issue)
                .HasForeignKey(image => image.IssueId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ImageAsset>(entity =>
        {
            entity.Property(image => image.MimeType).HasMaxLength(128).IsRequired();
            entity.Property(image => image.Filename).HasMaxLength(512);
            entity.Property(image => image.ImageData).IsRequired();
            entity.Property(image => image.CreatedUtc).IsRequired();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Images_OneOwner",
                $"({Column(nameof(ImageAsset.IssueId))} IS NOT NULL AND {Column(nameof(ImageAsset.TaskId))} IS NULL) OR ({Column(nameof(ImageAsset.IssueId))} IS NULL AND {Column(nameof(ImageAsset.TaskId))} IS NOT NULL)"));

            entity.HasOne(image => image.Issue)
                .WithMany(issue => issue.Images)
                .HasForeignKey(image => image.IssueId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(image => image.Task)
                .WithMany(task => task.Images)
                .HasForeignKey(image => image.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(image =>
                BypassTenantFilter || (image.Task != null && image.Task.WorkspaceId == CurrentWorkspaceId));
        });

        ConfigureLookup<TaskType>(modelBuilder);
        ConfigureLookup<TaskStatus>(modelBuilder);
        ConfigureLookup<TaskPriority>(modelBuilder);
        ConfigureLookup<TaskSource>(modelBuilder);
        ConfigureLookup<TaskLogType>(modelBuilder);
        ConfigureLookup<BodyFormat>(modelBuilder);

        modelBuilder.Entity<TaskRelationType>(entity =>
        {
            ConfigureLookupEntity(entity);
            entity.Property(relationType => relationType.ReverseName).HasMaxLength(200).IsRequired();
        });

        modelBuilder.Entity<TaskItem>(entity =>
        {
            entity.Property(task => task.Title).HasMaxLength(500).IsRequired();
            if (IsPostgresProvider)
            {
                // Deadlines are calendar dates. Store midnight UTC in timestamptz without
                // shifting the date, and restore the timezone-free value on read.
                entity.Property(task => task.Deadline).HasConversion(
                    date => DateTime.SpecifyKind(date!.Value, DateTimeKind.Utc),
                    date => DateTime.SpecifyKind(date, DateTimeKind.Unspecified));
            }
            entity.Property(task => task.SourceReference).HasMaxLength(500);
            entity.Property(task => task.SourceUrl).HasMaxLength(2000);
            entity.Property(task => task.Owner).HasMaxLength(200);
            entity.Property(task => task.Responsible).HasMaxLength(200);
            entity.Property(task => task.ConcurrencyStamp).IsConcurrencyToken();
            entity.Property(task => task.CreatedAt).IsRequired();
            entity.Property(task => task.UpdatedAt).IsRequired();
            entity.Property(task => task.IsStarred).HasDefaultValue(false);
            entity.Property(task => task.IsSampleData).HasDefaultValue(false);

            entity.HasIndex(task => new { task.WorkspaceId, task.DeletedAt, task.IsStarred });
            entity.HasIndex(task => task.StarredAt);
            entity.HasIndex(task => task.IsSampleData);
            entity.HasIndex(task => task.TaskListId);
            entity.HasIndex(task => task.AssignedToUserId);

            entity.HasOne(task => task.Workspace)
                .WithMany()
                .HasForeignKey(task => task.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(task => task.TaskList)
                .WithMany(taskList => taskList.Tasks)
                .HasForeignKey(task => task.TaskListId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(task => task.BodyFormat)
                .WithMany(bodyFormat => bodyFormat.Tasks)
                .HasForeignKey(task => task.BodyFormatId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(task => task.TaskType)
                .WithMany(taskType => taskType.Tasks)
                .HasForeignKey(task => task.TaskTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(task => task.TaskStatus)
                .WithMany(taskStatus => taskStatus.Tasks)
                .HasForeignKey(task => task.TaskStatusId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(task => task.TaskPriority)
                .WithMany(priority => priority.Tasks)
                .HasForeignKey(task => task.TaskPriorityId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(task => task.TaskSource)
                .WithMany(source => source.Tasks)
                .HasForeignKey(task => task.TaskSourceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(task => task.Images)
                .WithOne(image => image.Task)
                .HasForeignKey(image => image.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(task =>
                BypassTenantFilter || task.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskWaitingFor>(entity =>
        {
            entity.Property(waitingFor => waitingFor.Label).HasMaxLength(500).IsRequired();
            entity.Property(waitingFor => waitingFor.WaitingSince).IsRequired();
            entity.Property(waitingFor => waitingFor.CreatedAt).IsRequired();
            entity.Property(waitingFor => waitingFor.UpdatedAt).IsRequired();

            entity.HasOne(waitingFor => waitingFor.Task)
                .WithMany(task => task.WaitingTargets)
                .HasForeignKey(waitingFor => waitingFor.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(waitingFor => waitingFor.TaskId)
                .IsUnique()
                .HasFilter($"{Column(nameof(TaskWaitingFor.ResolvedAt))} IS NULL");

            entity.HasQueryFilter(w =>
                BypassTenantFilter || w.Task!.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskComment>(entity =>
        {
            entity.Property(comment => comment.CommentText).IsRequired();
            entity.Property(comment => comment.AuthorName).HasMaxLength(200);
            entity.Property(comment => comment.CreatedAt).IsRequired();

            entity.HasOne(comment => comment.Task)
                .WithMany(task => task.Comments)
                .HasForeignKey(comment => comment.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(c =>
                BypassTenantFilter || c.Task!.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskLogEntry>(entity =>
        {
            entity.Property(log => log.Message).IsRequired();
            entity.Property(log => log.AuthorName).HasMaxLength(200);
            entity.Property(log => log.CreatedAt).IsRequired();

            entity.HasOne(log => log.Task)
                .WithMany(task => task.LogEntries)
                .HasForeignKey(log => log.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(log => log.TaskLogType)
                .WithMany(logType => logType.LogEntries)
                .HasForeignKey(log => log.TaskLogTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(l =>
                BypassTenantFilter || l.Task!.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskChecklistItem>(entity =>
        {
            entity.Property(item => item.Text).IsRequired();
            entity.Property(item => item.CreatedAt).IsRequired();
            entity.Property(item => item.UpdatedAt).IsRequired();

            entity.HasOne(item => item.Task)
                .WithMany(task => task.ChecklistItems)
                .HasForeignKey(item => item.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(i =>
                BypassTenantFilter || i.Task!.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskAttachment>(entity =>
        {
            entity.Property(attachment => attachment.FileName).HasMaxLength(512).IsRequired();
            entity.Property(attachment => attachment.ContentType).HasMaxLength(256);
            entity.Property(attachment => attachment.Sha256Hash).HasMaxLength(128);
            entity.Property(attachment => attachment.StorageKey).HasMaxLength(512);
            entity.Property(attachment => attachment.ContentBlob).IsRequired();
            entity.Property(attachment => attachment.CreatedAt).IsRequired();

            entity.HasOne(attachment => attachment.Task)
                .WithMany(task => task.Attachments)
                .HasForeignKey(attachment => attachment.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(a =>
                BypassTenantFilter || a.Task!.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskList>(entity =>
        {
            var nameProp = entity.Property(taskList => taskList.Name)
                .HasMaxLength(200)
                .IsRequired();
            if (isSqlite)
            {
                nameProp.UseCollation("NOCASE");
            }

            entity.Property(taskList => taskList.CreatedAt).IsRequired();
            entity.Property(taskList => taskList.UpdatedAt).IsRequired();
            entity.HasIndex(taskList => new { taskList.WorkspaceId, taskList.Name }).IsUnique();
            entity.HasIndex(taskList => new { taskList.WorkspaceId, taskList.SortOrder });

            entity.HasOne(taskList => taskList.Workspace)
                .WithMany()
                .HasForeignKey(taskList => taskList.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(list =>
                BypassTenantFilter || list.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskTag>(entity =>
        {
            var valueProp = entity.Property(tag => tag.Value)
                .HasMaxLength(200)
                .IsRequired();
            if (isSqlite)
            {
                valueProp.UseCollation("NOCASE");
            }

            entity.HasIndex(tag => new { tag.WorkspaceId, tag.Value }).IsUnique();

            entity.HasOne(tag => tag.Workspace)
                .WithMany()
                .HasForeignKey(tag => tag.WorkspaceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(tag =>
                BypassTenantFilter || tag.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskTaskTag>(entity =>
        {
            entity.HasKey(taskTag => new { taskTag.TaskId, taskTag.TaskTagId });

            entity.HasOne(taskTag => taskTag.Task)
                .WithMany(task => task.Tags)
                .HasForeignKey(taskTag => taskTag.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(taskTag => taskTag.TaskTag)
                .WithMany(tag => tag.Tasks)
                .HasForeignKey(taskTag => taskTag.TaskTagId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(tt =>
                BypassTenantFilter || tt.Task!.WorkspaceId == CurrentWorkspaceId);
        });

        modelBuilder.Entity<TaskRelation>(entity =>
        {
            entity.Property(relation => relation.CreatedAt).IsRequired();

            entity.ToTable(table => table.HasCheckConstraint(
                "CK_TaskRelations_SourceTarget_Different",
                $"{Column(nameof(TaskRelation.SourceTaskId))} <> {Column(nameof(TaskRelation.TargetTaskId))}"));

            entity.HasOne(relation => relation.SourceTask)
                .WithMany(task => task.SourceRelations)
                .HasForeignKey(relation => relation.SourceTaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(relation => relation.TargetTask)
                .WithMany(task => task.TargetRelations)
                .HasForeignKey(relation => relation.TargetTaskId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(relation => relation.TaskRelationType)
                .WithMany(type => type.Relations)
                .HasForeignKey(relation => relation.TaskRelationTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(r =>
                BypassTenantFilter || r.SourceTask!.WorkspaceId == CurrentWorkspaceId);
        });
    }

    private static void ConfigureLookup<TLookup>(ModelBuilder modelBuilder)
        where TLookup : LookupEntity
    {
        modelBuilder.Entity<TLookup>(ConfigureLookupEntity);
    }

    private static void ConfigureLookupEntity<TLookup>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TLookup> entity)
        where TLookup : LookupEntity
    {
        entity.Property(lookup => lookup.Code).HasMaxLength(64).IsRequired();
        entity.Property(lookup => lookup.Name).HasMaxLength(200).IsRequired();
        entity.Property(lookup => lookup.Description).HasMaxLength(500);
        entity.Property(lookup => lookup.CreatedAt).IsRequired();
        entity.Property(lookup => lookup.UpdatedAt).IsRequired();
        entity.Property(lookup => lookup.BackgroundColor).HasMaxLength(32);
        entity.Property(lookup => lookup.ForegroundColor).HasMaxLength(32);
        entity.Property(lookup => lookup.IsSelected).HasDefaultValue(false);
        entity.HasIndex(lookup => lookup.Code).IsUnique();
    }

    private bool HasPendingSelectedLookupChanges()
    {
        return ChangeTracker.Entries<LookupEntity>()
            .Any(entry => entry.Entity.IsSelected
                && entry.State is EntityState.Added or EntityState.Modified);
    }

    private void NormalizeSelectedLookups()
    {
        NormalizeSelectedLookup<BodyFormat>();
        NormalizeSelectedLookup<TaskLogType>();
        NormalizeSelectedLookup<TaskType>();
        NormalizeSelectedLookup<TaskStatus>();
        NormalizeSelectedLookup<TaskPriority>();
        NormalizeSelectedLookup<TaskRelationType>();
        NormalizeSelectedLookup<TaskSource>();
    }

    private void NormalizeSelectedLookup<TLookup>()
        where TLookup : LookupEntity
    {
        var query = PrepareSelectedLookupNormalizationQuery<TLookup>();
        query?.ExecuteUpdate(updates => updates.SetProperty(lookup => lookup.IsSelected, false));
    }

    private async Task NormalizeSelectedLookupsAsync(CancellationToken cancellationToken)
    {
        await NormalizeSelectedLookupAsync<BodyFormat>(cancellationToken);
        await NormalizeSelectedLookupAsync<TaskLogType>(cancellationToken);
        await NormalizeSelectedLookupAsync<TaskType>(cancellationToken);
        await NormalizeSelectedLookupAsync<TaskStatus>(cancellationToken);
        await NormalizeSelectedLookupAsync<TaskPriority>(cancellationToken);
        await NormalizeSelectedLookupAsync<TaskRelationType>(cancellationToken);
        await NormalizeSelectedLookupAsync<TaskSource>(cancellationToken);
    }

    private async Task NormalizeSelectedLookupAsync<TLookup>(CancellationToken cancellationToken)
        where TLookup : LookupEntity
    {
        var query = PrepareSelectedLookupNormalizationQuery<TLookup>();
        if (query is not null)
        {
            await query.ExecuteUpdateAsync(
                updates => updates.SetProperty(lookup => lookup.IsSelected, false),
                cancellationToken);
        }
    }

    private IQueryable<TLookup>? PrepareSelectedLookupNormalizationQuery<TLookup>()
        where TLookup : LookupEntity
    {
        var selectedEntries = ChangeTracker.Entries<TLookup>()
            .Where(entry => entry.Entity.IsSelected
                && entry.State is EntityState.Added or EntityState.Modified)
            .ToList();

        if (selectedEntries.Count == 0)
        {
            return null;
        }

        var selectedEntity = selectedEntries[^1].Entity;

        foreach (var entry in ChangeTracker.Entries<TLookup>()
            .Where(entry => !ReferenceEquals(entry.Entity, selectedEntity) && entry.Entity.IsSelected))
        {
            entry.Entity.IsSelected = false;
            if (entry.State == EntityState.Unchanged)
            {
                entry.State = EntityState.Modified;
            }
        }

        return selectedEntity.Id == 0
            ? Set<TLookup>().Where(lookup => lookup.IsSelected)
            : Set<TLookup>().Where(lookup => lookup.Id != selectedEntity.Id && lookup.IsSelected);
    }
}
