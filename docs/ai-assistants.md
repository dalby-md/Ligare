# Use an AI assistant with Ligare

To connect Claude, Codex, Antigravity or another assistant, follow the [MCP setup guide](help/mcp-server.md). Your client needs to support Streamable HTTP and send a bearer token with each request.

## Try a read-only session

1. Choose a workspace and create a `read` token under **MCP Tokens**.
2. Connect your client and ask it to list the available task lists. Check that they match the workspace you selected.
3. Open **Help → OKF layer** and select **Copy prompt**. The [OKF guide](help/okf-layer.md) explains how the assistant can use the task model to interpret your notes.

For an example with fictional data, try [turning Excel notes into a task plan](source-to-plan.md). If you want the assistant to save the plan, review the proposal first. Saving requires a `read,write` token and a workspace role that permits edits.
