# Sign-in and invitations

## Sign in or create an account

**Already have an account?** Choose **Sign in** or use your usual provider. Switching registration to invitation only does not block existing accounts.

**New to Ligare?** Use a sign-in method shown on your server. For a local account, choose **Create account**. Check the sign-in page to see which methods require an invitation. Local accounts and Google or Microsoft accounts can have different rules. If your method requires an invitation, open the link first.

## If an invitation fails

1. Check that you opened the latest link and selected the invited email address. If your browser chose a different Google or Microsoft account, switch accounts and reopen the link.
2. If you already used the link, sign in and check the workspace switcher. An account-only invitation gives you a personal workspace. Ask the workspace owner for access to a shared workspace.
3. For an expired link or a changed invitation policy, ask the sender or a system administrator for a new link.

## Invite people

- To share a workspace, select it and choose **Invite** beside the workspace switcher. Enter the person's email and choose a role. Owners and system admins who belong to the workspace can do this.
- To invite someone to create an account without sharing a workspace, open your account menu and choose **Invite to Ligare**. This option appears when you can invite new users.
- Choose **Create invite link** and share the link privately. Ligare sends no email. The link works once, expires after seven days by default and requires the invited email address.
- When you receive a link, open it and choose **Sign in** if you already have an account. Otherwise create an account with the invited address. A workspace link opens the shared workspace.

## Registration and invitations

As a system administrator on a multi-user server, open **Settings → System admin** and choose who can create an account and who can invite new users. Each choice takes effect when selected.

| Setting | Options |
| --- | --- |
| Local accounts | **Anyone** or **Invited users only** for email and password registration. |
| Google and Microsoft Entra ID | **Anyone** or **Invited users only** for first sign-in through either enabled provider. |
| Who can invite new users? | **All users** or **System admins only**. Workspace owners can still invite people with existing accounts. |

For example, choose **Invited users only** for local accounts and **Anyone** for Google and Microsoft Entra ID. Someone signing in with Google can create an account immediately. Someone registering with a password needs an invitation. These choices do not enable a disabled sign-in method.

For a private team, choose **Invited users only** for both methods. If only administrators should issue invitations to new users, also choose **System admins only**. A new user with a pending link from a non-admin will then need a new link from an administrator. Selecting **Anyone** allows self-registration even when only admins can issue invitations.
