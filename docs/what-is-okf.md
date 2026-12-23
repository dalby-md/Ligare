# What is OKF?

OKF stands for **Open Knowledge Format**. In Ligare, it is a set of linked
Markdown files that explains the application and its data to an AI assistant.

The [OKF bundle](okf/todo-database/index.md) describes the SQLite schema, relationships, and rules for changing tasks. Ligare serves the documentation from the same web application that hosts your workspaces. The assistant uses MCP tools to read live tasks with your workspace permissions.

## Why an AI assistant needs OKF

The guides explain the meaning of task fields and lookup codes, how related records fit together, which changes require Timeline entries, and how to preserve existing data when updating a task.

The OKF files provide that missing context. They let the assistant start with a
small entry page and follow links only to the information needed for the current
request.

## Set up OKF access

1. [Connect your assistant](ai-assistants.md) to the Ligare MCP endpoint for the intended workspace.
2. Open **Help → OKF layer → Copy prompt** and paste the prompt into your assistant.
3. Ask the assistant to read `okf://todo/index.md` before proposing changes. Review the proposal before allowing a write.

You can also browse the documentation at `/api/okf/index.md` while signed in. See the [OKF layer guide](help/okf-layer.md) for examples and the [MCP server guide](help/mcp-server.md) for token scopes.

Your assistant may send prompts and tool outputs to its model provider. Check its privacy settings before sharing sensitive material.
