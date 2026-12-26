# Sign-in and invitations

## What to expect on a regular installation

Your account and workspaces stay on the server where you created them. Ligare does not automatically delete them after a trial period. Your administrator controls backups, retention and available sign-in options.

- **Personal installation** — You work in your own workspace. Once the first account is set up, registration closes.
- **Team installation** — You start with a personal workspace. Use the workspace switcher to open shared workspaces. Viewers can read tasks, editors can change them and owners can also manage access.
- **Moving between installations** — Accounts and memberships do not transfer automatically. Use **Data → Export JSON** on the original server and **Data → Import JSON** on the new server to bring over selected workspace data. Ask workspace owners to grant access on the new server.

## Sign in or create an account

**Already have an account?** Choose **Sign in** or use your usual provider. Switching registration to invitation only does not block existing accounts.

**New to Ligare?** Use a sign-in method shown on your server. For a local account, choose **Create account**. If prompted, enter your email and choose **Send verification email**. Open the link within one hour to choose your display name and password. Check the sign-in page to see which methods require an invitation. Local accounts and Google or Microsoft accounts can have different rules. If your method requires an invitation, open the link first.

## Accept an invitation

The link contains an encrypted code with your email address and any suggested name. Keep the link private.

- **New local account** — Open the link, verify your address if prompted, enter your password twice and choose **Set password and join**.
- **Existing local account** — Open the link, choose **Sign in** and enter your current password. Your existing display name stays the same.
- **Google or Microsoft** — Choose the account with the invited email address.

A workspace invitation opens the shared workspace. An account-only invitation gives you a personal workspace.

## Verify your email or reset a password

An invitation emailed directly by Ligare verifies your address when you use it. If someone shared a copied link or code instead, choose **Send verification email** when prompted. Open the email within one hour to set your password. If necessary, choose **Resend verification email**.

**Forgot your password?** Open local **Sign in**, choose **Forgot password?**, enter your email and choose **Send reset link**. Open the link within one hour, enter your new password twice and sign in again. The link works once. For an external account, use your provider’s recovery service.

If mail does not arrive, check your spam folder and the address, then retry or contact your administrator. When email is turned off, you can still register under the local account rules and use private invitation links. Verification and password recovery are unavailable.

## Change your display name

Select your name or email in the top bar and choose **Profile**. Edit **Display name** and choose **Save name**. People in all your workspaces will see the new name. Your sign-in email and workspace names stay the same.

For an invited local account, Ligare starts with the name on the invitation or your email address. If you use Google or Microsoft Entra ID, Ligare uses the name your provider supplies until you save your own in **Profile**.

## If an invitation fails

1. Check that you opened the latest link and selected the invited email address. If your browser chose a different Google or Microsoft account, switch accounts and reopen the link.
2. If you already used the link, sign in and check the workspace switcher. An account-only invitation gives you a personal workspace. Ask the workspace owner for access to a shared workspace.
3. For an expired link or a changed invitation policy, ask the sender or a system administrator for a new link.

## Invite people

Select a workspace and choose **Invite**. If you have directory access, choose **Existing user** to search registered users by name or email. Select a person and role, then choose **Add to workspace**. They can select the workspace after refreshing Ligare. No link or password is needed. People who already belong to this workspace are excluded.

To share a private invitation link instead, choose **New user** or **Invite by email** when shown. Without directory access the link form opens directly. Enter the exact email address. For a new user you can suggest a display name. Choose a role, then **Send invitation** if available. Otherwise choose **Create invite link** and share the link privately. You can also copy a link if delivery fails. Invitations work once and expire after seven days by default.

To invite someone without sharing a workspace, choose **Invite to Ligare** in your account menu. This option appears when you can invite new users.

## Registration and invitations

As a system administrator on a multi-user server, open **Settings → System admin** and choose who can create an account and who can invite new users. Each choice takes effect when selected.

| Setting | Options |
| --- | --- |
| Local accounts | **Anyone** or **Invited users only** for email and password registration. |
| Google and Microsoft Entra ID | **Anyone** or **Invited users only** for first sign-in through either enabled provider. |
| Who can browse registered users? | **System admins only** by default. **All workspace owners** lets owners search registered names and email addresses and add existing users directly to workspaces they own. |
| Who can invite new users? | **All users** or **System admins only**. Workspace owners can still invite people with existing accounts. |

For example, choose **Invited users only** for local accounts and **Anyone** for Google and Microsoft Entra ID. Someone signing in with Google can create an account immediately. Someone registering with a password needs an invitation. These choices do not enable a disabled sign-in method.

For a private team, choose **Invited users only** for both methods. If only administrators should issue invitations to new users, also choose **System admins only**. A new user with a pending link from a non-admin will then need a new link from an administrator. Selecting **Anyone** allows self-registration even when only admins can issue invitations.
