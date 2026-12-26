# Sign-in, invitations and demo access

## Using the demo

**Any Google account can try the demo without an invitation.** Choose **Continue with Google** to start in your personal workspace.

**Have an invitation or a local account?** Choose **Sign in locally or accept an invitation** below Google. Microsoft Entra ID is unavailable in the demo.

- **New local account** — Open your invitation link. **Accept invitation** opens automatically. Verify your email if prompted, then enter your password twice and choose **Set password and join**. If you have a code instead, choose **Accept invitation** and paste the code.
- **Returning local account** — Choose **Sign in** and enter your email and password. You only need the invitation when creating the account or joining a new workspace.

## What changes on a regular installation?

- **Your work stays on that installation.** There is no automatic account expiry countdown. Ask your administrator about backups and retention.
- **Your sign-in options may change.** Administrators can enable local accounts, Google and Microsoft Entra ID. They can require invitations separately for local and external accounts.
- **Sharing depends on your installation.** A personal installation is for one user. Teams can share workspaces and assign roles. The demo invitation limit no longer applies.
- **Moving your work** — Export the workspace data you want to keep as JSON before your account expires. Sign in on the regular installation and use **Data → Import JSON**. Ask the owner for access to shared workspaces there.

[Read the regular installation guide](/account-help.html?guide=regular)

## How long your data lasts

The same rules apply to Google and local accounts.

**Demo data is temporary.** The sign-in screen shows the retention period. Your account and the workspaces you own can be deleted earlier. Avoid sensitive data and keep a copy of anything you need.

- At first sign-in, read the warning and type **UNDERSTOOD** to continue. Acknowledging the warning does not extend the deadline.
- The red bar shows deletion times in UTC. A shared workspace follows its owner's deadline, which may differ from yours. System administrators are exempt from automatic account deletion.
- Before the deadline, use **Data → Export JSON** to save workspace data or **Data → Export tasks** for a Markdown or HTML report.

## Join a shared workspace

Open the workspace invitation. Use the invited email address with Google, choose **Sign in** and enter your current local password or create one using the invitation. The link opens the workspace with the role the owner selected. An account-only invitation gives you your own workspace. It does not grant access to a shared workspace.

## Verify your email or reset a password

An invitation emailed directly by Ligare verifies your address when you use it. If someone shared a copied link or code instead, choose **Send verification email** when prompted. Open the email within one hour to set your password. If necessary, choose **Resend verification email**.

**Forgot your password?** Open local **Sign in**, choose **Forgot password?**, enter your email and choose **Send reset link**. Open the link within one hour, enter your new password twice and sign in again. The link works once. For an external account, use your provider’s recovery service.

If mail does not arrive, check your spam folder and the address, then retry or contact your administrator. When email is turned off, you can still register under the local account rules and use private invitation links. Verification and password recovery are unavailable.

## Change your display name

Select your name or email in the top bar and choose **Profile**. Edit **Display name** and choose **Save name**. People in all your workspaces will see the new name. Your sign-in email and workspace names stay the same.

For an invited local account, Ligare starts with the name on the invitation or your email address. If you use Google, Ligare uses the name your provider supplies until you save your own in **Profile**.

## If an invitation fails

- Check the workspace switcher first. If you already accepted the link, the workspace may be listed there.
- If you used Google, check which account you selected. If the email address differs from the one on the invitation, switch accounts and reopen the link.
- Ask the workspace owner for a new link if the old one expired. A new invitation cannot restore deleted demo data.

## Invite people

Select a workspace and choose **Invite**. If you have directory access, choose **Existing user** to search registered users by name or email. Select a person and role, then choose **Add to workspace**. They can select the workspace after refreshing Ligare. No link or password is needed. People who already belong to this workspace are excluded.

To share a private invitation link instead, choose **New user** or **Invite by email** when shown. Without directory access the link form opens directly. Enter the exact email address. For a new user you can suggest a display name. Choose a role, then **Send invitation** if available. Otherwise choose **Create invite link** and share the link privately. You can also copy a link if delivery fails. Invitations work once and expire after seven days by default.

By default, you can invite five people in total across all your workspaces. The invitation dialog shows your server's limit. Direct additions and links share the same limit. Each email address counts once. Unused links stop counting when they expire. Accepted invitations still count.

## Registration settings in the demo

Both registration settings are locked in **Settings → System admin**.

- **Local accounts** shows **Invited users only**. Creating a local account requires an unexpired, unused invitation matching the email address.
- **Google and Microsoft Entra ID** shows **Anyone**. Google is available to everyone. Microsoft Entra ID remains disabled.
- **Who can browse registered users?** defaults to **System admins only**. Selecting **All workspace owners** lets owners see registered names and email addresses and add people directly. Keep the default on a public demo.
- **Who can invite new users?** defaults to **System admins only**. A system administrator can select **All users**. Use **Invite to Ligare** in the account menu to invite someone without sharing a workspace. It does not restrict Google sign-in or give anyone access to a shared workspace.
