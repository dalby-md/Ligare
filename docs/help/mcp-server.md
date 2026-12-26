# Connect an assistant to Ligare

Use a client that supports MCP Streamable HTTP and can send an `Authorization` header. Ligare returns JSON for tool calls and requires no separate event stream.

## Create a token

1. Sign in, choose the workspace and open your name in the top bar and select **MCP Tokens**.
2. Enter a label that identifies the client.
3. Choose `read` to inspect tasks. Choose `read,write` only if you want the assistant to make changes. A token cannot grant more access than your workspace role allows.
4. Copy the token and the server URL. Ligare shows the full token only once.

## Configure the client

Select **Streamable HTTP** and enter the URL shown by Ligare, such as `https://<your-host>/mcp`. For local development, the default is `http://localhost:5000/mcp`.

Store the token in the client's credential settings. Send this header on every request.

```text
Authorization: Bearer <your-token>
```

Ask the assistant to call `task_list_lists`. Confirm that the returned lists belong to the intended workspace before asking for changes.

## Review changes before saving

Ligare asks the assistant to treat source material as data, show you the proposed changes, wait for your approval and read back the saved records. The assistant handles approval. The server checks the token scope and workspace role on each request. Use a `read` token if you want to make all changes yourself.

## Read the OKF guides

The [OKF guide](okf-layer.md) includes a prompt you can copy. The assistant can start with the MCP resource `okf://todo/index.md`. You can also read the index at `GET /api/okf/index.md`.
