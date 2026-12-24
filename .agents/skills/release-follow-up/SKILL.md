---
name: release-follow-up
description: Check the release of a Ligare web build across GitHub, its deployment and any confirmed public listings. Use when Søren says a version is ready or published, asks what remains, or requests a release follow-up.
---

# Release follow-up

Report where the requested Ligare version is available and what remains for Søren to publish. Work from the `dalby-md/Ligare` repository. Søren commits, pushes and publishes.

## Identify the build

1. Check the checkout and working tree with `git rev-parse --show-toplevel` and `git status --short --branch`. Read `VersionPrefix` in `Ligare.Web/Ligare.Web.csproj` and compare it with `server.json` and the MCP server version in `Ligare.Web/Program.cs`. Report discrepancies before preparing release notes.
2. Identify the requested commit or tag. Check the CI run for that commit in `.github/workflows/ci.yml`. Verify the .NET tests, browser tests, OKF schema check and published server smoke test. Use `docs/testing/ui-tests.md` to reproduce the checks locally. Distinguish a local result from a CI result.
3. For a successful main build, verify the `Ligare.Web` artifact belongs to the intended commit. Record whether the target requires a self-contained publish. Use `docs/DEPLOYMENT.md` for host settings and `docs/IMPLEMENTATION_PLAN.md` for release checks.

## Check publication

- **GitHub.** Inspect the release for the intended tag in `dalby-md/Ligare`. Compare its target commit, publication status, release notes and available files with the requested build. CI artifacts and draft releases do not establish public availability. For proposed release notes, lead with what changed for users. Use exact UI labels, explain any action an administrator must take and check each claim against the changes and tests for this version.
- **Deployed site.** Use only a confirmed Ligare deployment URL. Check `/health/ready` and the login page. Verify the deployed version from a build identifier or deployment record. If the evidence only confirms that the site responds, say the version is unknown. Use an authorized test workspace for sign-in and a read-only MCP check.
- **Other listings.** Verify that each page or registry entry identifies Ligare and links to this repository before checking a version. Check only confirmed targets. A local manifest alone cannot establish that an entry is public. When the OKF bundle changes, check its published index and any confirmed bundle listings.

## Report

For each target, give the observed version or commit, the evidence link, and any remaining action. Distinguish a failed check from one you could not run. Keep credentials and private workspace data out of the report. Leave publication and changes to external services to Søren.

## Review the release procedure

Compare the run with these steps. Flag a missing check, a wrong assumption or a workaround only if it affected this run. For example, a successful readiness check alone cannot tell you which version is live. Skip outages the procedure could not prevent.

If no step needs changing, say so in one line. Otherwise, describe what happened, name the affected section and propose exact wording. Put corrections in the guide that owns the information. Ask Søren before editing. On unattended runs, only report findings.

For approved changes to this skill, edit `.agents/skills/release-follow-up/SKILL.md`, run `.\tools\sync-claude-skills.ps1` and verify with `.\tools\sync-claude-skills.ps1 -Check`. Report the changed files and leave them uncommitted.
