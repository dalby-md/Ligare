using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OkfTodo.Core.Options;
using OkfTodo.Web.Hubs;
using OkfTodo.Web.Security;
using Photino.Okf_Todo.Bridge;
using Photino.Okf_Todo.Data;
using Photino.Okf_Todo.Services;

namespace OkfTodo.Web.Endpoints;

public static class BridgeEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapBridgeAndFileEndpoints(this WebApplication app)
    {
        app.MapPost("/api/bridge", async (
            HttpContext httpContext,
            BridgeMessageHandler handler,
            HttpCurrentUserContext currentUser,
            IWorkspaceChangeNotifier notifier,
            IAntiforgery antiforgery,
            CancellationToken ct) =>
        {
            if (!currentUser.IsApiTokenAuth)
            {
                try
                {
                    await antiforgery.ValidateRequestAsync(httpContext);
                }
                catch (AntiforgeryValidationException)
                {
                    return Results.Json(
                        BridgeResponse.Failure(null, "app.error", "InvalidCsrf", "Invalid or missing CSRF token.", new { }),
                        JsonOptions,
                        statusCode: StatusCodes.Status400BadRequest);
                }
            }

            using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
            var rawBody = await reader.ReadToEndAsync(ct);

            string? commandType = null;
            try
            {
                var req = JsonSerializer.Deserialize<BridgeRequest>(rawBody, JsonOptions);
                commandType = req?.Type;
            }
            catch
            {
                // Let BridgeMessageHandler return structured InvalidMessage error
            }

            var responseJson = await handler.HandleAsync(rawBody, ct);

            if (commandType is not null
                && ApplicationCommandService.IsMutatingCommand(commandType)
                && currentUser.WorkspaceId is Guid workspaceId
                && responseJson.Contains("\"ok\":true", StringComparison.OrdinalIgnoreCase))
            {
                await notifier.NotifyWorkspaceChangedAsync(workspaceId, commandType, null, ct);
            }

            return Results.Content(responseJson, "application/json", Encoding.UTF8);
        }).RequireAuthorization();

        app.MapGet("/api/images/{id:int}", async (
            int id,
            ImageService imageService,
            CancellationToken ct) =>
        {
            try
            {
                var raw = await imageService.GetRawAsync(id, ct);
                return Results.File(raw.ImageData, raw.MimeType);
            }
            catch (BridgeException ex) when (ex.Code == "NotFound")
            {
                return Results.NotFound();
            }
        }).RequireAuthorization();

        app.MapPost("/api/tasks/{taskId:int}/attachments", async (
            int taskId,
            HttpRequest request,
            TaskAttachmentService attachmentService,
            HttpCurrentUserContext currentUser,
            IWorkspaceChangeNotifier notifier,
            IOptions<AttachmentOptions> attachmentOptions,
            CancellationToken ct) =>
        {
            if (!currentUser.CanWriteWorkspace)
            {
                return Results.Forbid();
            }

            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = "Multipart form data is required." });
            }

            var form = await request.ReadFormAsync(ct);
            var file = form.Files.FirstOrDefault();
            if (file is null || file.Length == 0)
            {
                return Results.BadRequest(new { error = "ValidationFailed", message = "A non-empty file is required." });
            }

            if (file.Length > attachmentOptions.Value.MaxFileSizeBytes)
            {
                return Results.BadRequest(new { error = "FileTooLarge", message = "Attachment exceeds maximum allowed size." });
            }

            await using var ms = new MemoryStream((int)file.Length);
            await file.CopyToAsync(ms, ct);
            var description = form["description"].FirstOrDefault();

            var list = await attachmentService.CreateFromBytesAsync(
                taskId,
                file.FileName,
                file.ContentType,
                ms.ToArray(),
                description,
                ct);

            if (currentUser.WorkspaceId is Guid wsId)
            {
                await notifier.NotifyWorkspaceChangedAsync(wsId, "task.attachment.create", new { taskId }, ct);
            }

            return Results.Ok(list);
        }).RequireAuthorization().DisableAntiforgery().RequireRateLimiting("uploads");

        app.MapGet("/api/attachments/{attachmentId:int}", async (
            int attachmentId,
            TaskAttachmentService attachmentService,
            CancellationToken ct) =>
        {
            try
            {
                var raw = await attachmentService.GetRawAsync(attachmentId, ct);
                return Results.File(raw.Bytes, raw.ContentType, raw.FileName);
            }
            catch (ValidationException)
            {
                return Results.NotFound();
            }
        }).RequireAuthorization();

        app.MapGet("/api/workspaces/export", async (
            AppDbContext dbContext,
            HttpCurrentUserContext currentUser,
            CancellationToken ct) =>
        {
            if (currentUser.WorkspaceId is not Guid wsId)
            {
                return Results.BadRequest(new { error = "NoWorkspace", message = "No active workspace selected." });
            }

            var workspace = await dbContext.Workspaces
                .AsNoTracking()
                .SingleOrDefaultAsync(w => w.Id == wsId, ct);
            var lists = await dbContext.TaskLists.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct);
            var tasks = await dbContext.TaskItems
                .AsNoTracking()
                .Include(t => t.ChecklistItems)
                .Include(t => t.Comments)
                .Include(t => t.Tags).ThenInclude(tt => tt.TaskTag)
                .Include(t => t.LogEntries)
                .OrderBy(t => t.Id)
                .Select(t => new
                {
                    t.Id,
                    t.TaskListId,
                    t.Title,
                    t.Body,
                    t.Owner,
                    t.Responsible,
                    t.AssignedToUserId,
                    t.Deadline,
                    t.IsStarred,
                    t.CreatedAt,
                    t.UpdatedAt,
                    t.CompletedAt,
                    t.CancelledAt,
                    t.DeletedAt,
                    Tags = t.Tags.Where(tt => tt.TaskTag != null).Select(tt => tt.TaskTag!.Value).ToList(),
                    Checklist = t.ChecklistItems.OrderBy(c => c.SortOrder).Select(c => new { c.Text, c.IsCompleted }).ToList(),
                    Comments = t.Comments.OrderBy(c => c.CreatedAt).Select(c => new { c.AuthorName, c.CommentText, c.CreatedAt }).ToList(),
                    History = t.LogEntries.OrderBy(l => l.CreatedAt).Select(l => new { l.AuthorName, l.Message, l.CreatedAt }).ToList()
                })
                .ToListAsync(ct);

            var snapshot = new
            {
                exportedAtUtc = DateTime.UtcNow,
                workspace = workspace is null ? null : new { workspace.Id, workspace.Name, workspace.Slug },
                lists = lists.Select(l => new { l.Id, l.Name, l.SortOrder }),
                tasks
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
            var fileName = $"okf-todo-{workspace?.Slug ?? "workspace"}-{DateTime.UtcNow:yyyyMMdd}.json";
            return Results.File(bytes, "application/json", fileName);
        }).RequireAuthorization();
    }
}
