# Remote MCP Server (Ligare)

Ligare exposes a built-in **Streamable HTTP Model Context Protocol (MCP)** server at `/mcp` so AI assistants (Claude, Codex, Antigravity, and other MCP clients) can inspect and manage tasks inside a specific workspace.

## 1. Create a Personal Access Token

1. Sign in to Ligare and select the target workspace.
2. Click **MCP Tokens** in the top bar.
3. Enter a label (for example, `Claude Desktop`) and choose scopes:
   - **`read,write`** — full task, checklist, comment, relation, and list management.
   - **`read`** — read-only inspection (mutations are rejected).
4. Copy the generated token (it is shown once) and the MCP URL (`https://<your-host>/mcp`).

## 2. Connect Your MCP Client

Configure your client with:
- **Transport:** Stateless Streamable HTTP. Ligare returns one JSON response per request. Choose Streamable HTTP in the client and use `/mcp`. No separate event stream is needed. Send the bearer token on every request so the server can resolve workspace membership and permissions.
- **URL:** `https://<your-host>/mcp` (or `http://localhost:5000/mcp` locally)
- **Header:** `Authorization: Bearer <your-token>`

## 3. OKF Knowledge Resources

Ligare also serves its Open Knowledge Format (OKF) guides:
- As MCP resources (`okf://todo/index.md` and related schema/lifecycle pages)
- Over HTTP at `GET /api/okf/index.md`
