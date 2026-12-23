# ADR 0004. Keep hosting requirements minimal

## Status

Accepted for the Ligare web application. This replaces the desktop hosting assumptions in ADR 0001 and ADR 0003 for the web application. The migration policy in ADR 0002 still applies.

## Decision

An operator can run one instance with HTTPS and persistent writable storage. SQLite, local accounts and database attachments are the defaults. Keep the [minimum host](DEPLOYMENT.md#minimum-host) usable without extra services, a container, a dedicated worker or control over proxy buffering.

The browser checks an authenticated workspace revision every ten seconds while visible and again on return. A successful command through the bridge or MCP changes the revision for that workspace. Direct attachment uploads do the same. A changed revision refreshes lists. Reopen a task to see changes to its details. The editor keeps its current contents.

Use the [JSON response option in MCP Streamable HTTP](https://modelcontextprotocol.io/specification/2025-06-18/basic/transports). The C# SDK currently produces event frames internally. Ligare reads them in memory and sends the final JSON-RPC result or error in one HTTP response. Accepted notifications return an empty 202 response.

## Consequences

- A single application process holds the workspace revisions in memory. Restarting it invalidates previous revisions. Multiple replicas would need a shared revision source for reliable updates.
- List changes can take a polling interval to appear. A hidden tab pauses checks. A busy view or open dialog can delay the refresh.
- The host and client need no event stream. MCP calls must finish within the host's HTTP timeout. Each reply consumes memory until complete, and clients receive no intermediate progress events.
- Test these properties with [the .NET and browser suites](testing/ui-tests.md) when changing transports or upgrading the MCP SDK.
