# Sign-in, invitations and demo access

## Using the demo

**Any Google account can try the demo without an invitation.** Choose **Continue with Google** to start in your personal workspace. If you have a workspace invitation, open the link first and choose the Google account that matches the invited email address. Local accounts and Microsoft Entra ID are disabled, even with an invitation.

**Demo data is temporary.** The sign-in screen shows the retention period. Your account and the workspaces you own can be deleted earlier. Avoid sensitive data and keep a copy of anything you need.

- At first sign-in, read the warning and type **UNDERSTOOD** to continue. Acknowledging the warning does not extend the deadline.
- The red bar shows deletion times in UTC. A shared workspace follows its owner's deadline, which may differ from yours. System administrators are exempt from automatic account deletion.
- Before the deadline, use **Data → Export JSON** to save workspace data or **Data → Export tasks** for a Markdown or HTML report.

## Join a shared workspace

Open the workspace invitation and sign in with the invited Google account. The link opens the workspace with the role the owner selected. Without a matching invitation, you can still use the demo in your own workspace.

## If an invitation fails

- Check the workspace switcher first. If you already accepted the link, the workspace may be listed there.
- Check which Google account you used. If the email address differs from the one on the invitation, switch accounts and reopen the link.
- Ask the workspace owner for a new link if the old one expired. A new invitation cannot restore deleted demo data.

## Invite people

If you own the workspace, select it and choose **Invite** beside the workspace switcher. Enter the person's Google email address and choose Viewer, Editor or Owner. Select **Create invite link** and share the link privately. Ligare sends no email. The link works once and expires after seven days by default.

## Registration settings in the demo

Both registration settings are locked in **Settings → System admin**.

- **Local accounts** shows **Invited users only**. Local registration and password sign-in remain disabled.
- **Google and Microsoft Entra ID** shows **Anyone**. Only Google sign-in is available.
- **Who can invite new users?** remains configurable. It does not restrict Google sign-in or give anyone access to a shared workspace.
