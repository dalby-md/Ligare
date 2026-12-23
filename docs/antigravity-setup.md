# Connecting Antigravity to Ligare (MCP)

Ligare exposes a remote **Streamable HTTP MCP** endpoint at `/mcp`.

1. Sign in to Ligare, select your workspace, and click **MCP Tokens** in the top bar.
2. Create a Personal Access Token (`read,write` or `read`) and copy the token.
3. Add a remote HTTP MCP server in Antigravity pointing to `https://<your-host>/mcp` (or `http://localhost:5000/mcp` locally) with header:
   ```text
   Authorization: Bearer <your-token>
   ```

See [help/mcp-server.md](help/mcp-server.md) and [DEPLOYMENT.md](DEPLOYMENT.md) for details.
