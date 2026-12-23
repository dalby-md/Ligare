using System.Net.ServerSentEvents;
using System.Text.Json;

namespace Ligare.Web.Mcp;

// SDK 1.3 frames even stateless POST replies as SSE. Keep that framing in memory so
// IIS and reverse proxies only handle a single, complete JSON-RPC response.
internal static class McpJsonResponse
{
    public static void Wrap(EndpointBuilder endpoint)
    {
        if (endpoint.RequestDelegate is not { } handler) return;
        endpoint.RequestDelegate = context => InvokeAsync(context, handler);
    }

    private static async Task InvokeAsync(HttpContext context, RequestDelegate handler)
    {
        var response = context.Response;
        var output = response.Body;
        var ct = context.RequestAborted;
        using var buffer = new MemoryStream();
        try
        {
            response.Body = buffer;
            await handler(context);
        }
        finally
        {
            response.Body = output;
        }

        buffer.Position = 0;
        if (response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) != true)
        {
            // Preserve notification acknowledgements, validation errors and other SDK responses.
            await buffer.CopyToAsync(output, ct);
            return;
        }

        response.Headers.Remove("X-Accel-Buffering");
        response.Headers.Remove("Connection");
        response.ContentType = "application/json";
        response.ContentLength = null;
        foreach (var item in SseParser.Create(buffer).Enumerate())
        {
            if (string.IsNullOrEmpty(item.Data)) continue;
            using var json = JsonDocument.Parse(item.Data);
            var message = json.RootElement;
            // Progress notifications have no place in a single-response exchange.
            if (message.TryGetProperty("result", out _) || message.TryGetProperty("error", out _))
            {
                await response.WriteAsync(item.Data, ct);
                return;
            }
        }

        throw new InvalidDataException("MCP request completed without a JSON-RPC response.");
    }
}
