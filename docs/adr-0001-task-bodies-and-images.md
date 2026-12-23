# ADR 0001. Store task bodies and embedded images

## Status

Accepted for Ligare.

## Context

Users can edit task descriptions as rich text or Markdown. Other workspace members must be able to open the saved description and its images from a different browser.

## Decision

Store the description in `TaskItem.Body` and its format in `TaskItem.BodyFormatId`. The server sanitizes HTML before saving it and preserves Markdown source. The browser sanitizes rendered HTML.

Store embedded image bytes in `Images` with the owning task's ID. Use a URL relative to the site root so the same description works from another device or after a change of host.

```html
<img src="/api/images/42" alt="Example of a failed import">
```

The browser uploads images through the `image.create` command and loads them from `GET /api/images/{id}`. The server checks the task's workspace on both paths. The editor and server translate older `app://image/{id}` references to the web URL. The [data model](DATA_MODEL.md#legacy-issues) explains which older records remain outside workspace queries.

## Consequences

Embedded images stay in the database even when administrators store file attachments on disk. A workspace JSON export omits the image bytes. Follow the [backup procedure](DEPLOYMENT.md#backups-and-recovery) to preserve them.

The [test suite](testing/ui-tests.md) checks HTML sanitization and image access. Browser tests verify that images survive a save and reload.