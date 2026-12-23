# Ligare product requirements

Ligare lets people manage tasks in a browser on a server they control. A single owner can use a personal workspace. Teams can share workspaces and assign access by role.

## Core requirement: minimal hosting

The [minimum host](DEPLOYMENT.md#minimum-host) must support the browser and every MCP tool on one ASP.NET Core instance. The default installation uses local accounts, SQLite and persistent writable storage. Ordinary HTTPS must work through a host that buffers responses.

Ligare must work without WebSockets, SignalR, server-sent events, background workers, containers or an external database. [ADR 0004](adr-0004-minimal-hosting.md) explains how the browser refreshes and how MCP replies work.

## Workspaces and access

- In `Personal` mode, one owner can manage tasks without team controls. In `MultiUser` mode, members can switch between workspaces.
- Owners manage membership. Owners and editors can change tasks. Viewers can inspect tasks. Workspace boundaries apply to the browser, API and MCP, including files and embedded images.
- A personal access token grants access within its workspace and the user's role. A read-only token must never permit task changes.

## Everyday work

Users can create and find tasks, organize them into lists, record waiting items, add checklists and comments, and review changes in the Timeline. They can write in HTML or Markdown, upload files, complete and reopen tasks, and restore tasks from Trash.

Keyboard shortcuts must work in the browser. Refreshing a task list must preserve an unfinished edit. Users can download an inventory as Markdown or export workspace data as JSON. Administrators manage [backups and recovery](DEPLOYMENT.md#backups-and-recovery).

## Optional integrations

Teams can use SQL Server or PostgreSQL instead of SQLite, and Google or Microsoft Entra ID for sign-in. An assistant can use the [OKF guides](help/okf-layer.md) to understand the task model and [MCP tools](help/mcp-server.md) to work with tasks. Users can complete the same everyday work without an assistant.

See the [implementation plan](IMPLEMENTATION_PLAN.md) for the checks that cover these requirements.
