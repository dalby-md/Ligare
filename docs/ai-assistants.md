# Connecting AI Assistants to Ligare

Ligare includes a built-in **Streamable HTTP MCP** endpoint (`/mcp`) authenticated with scoped Personal Access Tokens (`Authorization: Bearer <token>`).

## Quick Setup

1. Sign in to Ligare and switch to the workspace you want the assistant to access.
2. Open **MCP Tokens** in the top bar and generate a token (`read,write` or `read`).
3. Add a remote HTTP MCP server in your assistant (Claude, Codex, Antigravity, etc.):
   - **URL:** `https://<your-host>/mcp` (or `http://localhost:5000/mcp` locally)
   - **Header:** `Authorization: Bearer <your-token>`

See [help/mcp-server.md](help/mcp-server.md) and [DEPLOYMENT.md](DEPLOYMENT.md) for details.
