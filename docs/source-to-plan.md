# From Excel notes to a task plan

Ligare is a self-hosted web task manager. Use an AI assistant to review notes, propose tasks and save the ones you approve. Continue the work in Ligare with checklists, waiting information, and a Timeline of comments and changes.

**[Run Ligare](../README.md#quick-start)** · **[Download the example workbook](../demonstratio-kit/work-notes.xlsx)** · **[Connect an assistant](ai-assistants.md)**

## Before: six notes about two pieces of work

This example uses a fictional spreadsheet containing related actions, a repeated report, an unanswered request, and separate release work. No real customer data is involved.

| Source | Note | Context supplied in the spreadsheet |
| --- | --- | --- |
| SRC-01 | Invoice export times out | Reported after an upgrade; cause unknown. Reference DEMO-17. |
| SRC-02 | Check export logs | Logs for DEMO-17 have not been checked. |
| SRC-03 | Get a failing example from Maria | Already requested; no reply or promised date. |
| SRC-04 | Prepare release checklist | Separate work; release version, date, and owner undecided. |
| SRC-05 | Export timeout — follow up | Another note about the same DEMO-17 problem; no new failure confirmed. |
| SRC-06 | Rollback and verification steps | Include these in release preparation; deployment procedure undecided. |

Six rows do not automatically mean six tasks. Maria has been asked for an example, which does not make her the investigation owner, and a timeout reported after an upgrade does not prove the upgrade caused it.

## After: two reviewed tasks

With explicit approval, the assistant saves two structured tasks and reads them back:

### Investigate invoice export timeout (DEMO-17)

Combines SRC-01, SRC-02, SRC-03, and SRC-05, separating confirmed facts, proposed next steps, open questions, and source references:

- [ ] Check available export logs for timeout details.
- [ ] Obtain the failing example already requested from Maria.
- [ ] Reproduce and investigate the timeout when enough evidence is available.

The task records an active wait for **Maria — failing example for DEMO-17** while log inspection remains actionable, leaving cause, owner, and deadline unset.

### Prepare release checklist

Covers SRC-04 and SRC-06 separately:

- [ ] Agree the release version and deployment procedure.
- [ ] Define rollback steps.
- [ ] Define post-deployment verification steps.

Both tasks belong in the agreed demonstration list with **Active** status and **Normal** priority. These are defaults. The spreadsheet supplies no urgency. See the [expected review criteria](../demonstratio-kit/expected-outcome.md) and [sample saved result](../demonstratio-kit/evidence/saved-result.json).

## How to try the workflow

1. [Set up an isolated demonstration workspace](../demonstratio-kit/README.md#1-set-up-an-isolated-workspace).
2. [Connect your assistant over MCP](help/mcp-server.md) with a token for that workspace. Paste the prompt from **Help → OKF layer → Copy prompt** and confirm the assistant can see the intended list.
3. Attach `work-notes.xlsx` and ask for a proposal without saving. Review grouping, checklist items, waiting state, and assumptions.
4. Explicitly approve the final proposal, ask the assistant to save it and read back the stored tasks, and then continue working with the tasks in Ligare.

For an independent trial, give the assistant only `work-notes.xlsx` and the Help prompt; keep this worked summary and `expected-outcome.md` out of its context.

## What the application and assistant each do

Your assistant interprets the workbook and uses [Ligare's MCP tools](ai-assistants.md) to save approved tasks in the selected workspace. Ligare provides [OKF documentation](what-is-okf.md) for the task model.

An external AI assistant may send material or tool outputs to its model provider. Use fictional or redacted data when testing.

## Share feedback

If you try the workflow, [start a discussion](https://github.com/dalby-md/Ligare/discussions) noting which assistant and input format you used, whether related notes were grouped usefully, and whether missing facts were left open. Never attach your personal task database or private customer material.
