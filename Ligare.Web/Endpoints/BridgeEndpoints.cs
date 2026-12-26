using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ligare.Core.Options;
using Ligare.Web.Security;
using Ligare.Core.Bridge;
using Ligare.Core.Data;
using Ligare.Core.Services;

namespace Ligare.Web.Endpoints;

public static class BridgeEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapBridgeAndFileEndpoints(this WebApplication app)
    {
        app.MapPost("/api/bridge", async (
            HttpContext httpContext,
            BridgeMessageHandler handler,
            HttpCurrentUserContext currentUser,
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

            var responseJson = await handler.HandleAsync(rawBody, ct);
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
            WorkspaceRevisions revisions,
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
                revisions.MarkChanged(wsId);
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
            WorkspaceImportExportService importExportService,
            HttpCurrentUserContext currentUser,
            CancellationToken ct) =>
        {
            if (currentUser.WorkspaceId is not Guid wsId)
            {
                return Results.BadRequest(new { error = "NoWorkspace", message = "No active workspace selected." });
            }

            var snapshot = await importExportService.ExportAsync(wsId, ct);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
            var fileName = $"ligare-{snapshot.Workspace?.Slug ?? "workspace"}-{DateTime.UtcNow:yyyyMMdd}.json";
            return Results.File(bytes, "application/json", fileName);
        }).RequireAuthorization();
    }
}
