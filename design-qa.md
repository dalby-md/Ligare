# Ligare account screens

The visual reference is the signed-in New shared workspace dialog (`Ligare.Web/obj/workspace-dialog.png`). The account pages use the same controls on a standalone page. They keep the existing Ligare icon and put server guides alongside the form when space allows.

## Comparisons

The source and sign-in screen (`Ligare.Web/obj/sign-in.png`) were captured in Edge at 1280 × 720 CSS pixels and 1280 × 720 image pixels, with a device scale factor of 1. Both show a focused input in the light theme. The captures are local files in the ignored build directory and can be removed by a clean build.

- **Full view** — The light panel, subtle header, borders, typography and teal action match the workspace. The signed-out view has a lighter shadow and no modal backdrop. The first administrator form (`Ligare.Web/obj/auth-setup.png`) uses the same layout without the account switch.
- **Focused controls** — The workspace name and sign-in email fields have the same height, inset, radius, border and focus ring. The password visibility button has space reserved inside the field.
- **Registration** — Compared light (`Ligare.Web/obj/create-account.png`) and dark (`Ligare.Web/obj/create-dark.png`) account creation at the same desktop size. Both keep the confirmation field and action visible. The dark view uses the workspace gold accent.
- **Small screens** — At 320 × 620 and 360 × 720 CSS pixels, expanded setup help (`Ligare.Web/obj/setup-small.png`) and dark registration (`Ligare.Web/obj/mobile-dark.png`) stack the guides below the form. Full-page captures measure 320 × 1230 and 360 × 801 pixels at 1×. Long commands scroll within their code blocks. Neither page scrolls horizontally.

## Review history

The original navy form ignored the workspace theme. The first implementation reused the workspace styles and restored the saved theme. The second pass clarified the setup guide heading, increased placeholder contrast and added visible keyboard focus to the form controls. The final captures show the revised heading, placeholder colors and field focus.

Registration, sign-out, rejected and successful sign-in, invitation handling, password visibility and mismatch feedback were exercised in Edge. The provider-only layout (`Ligare.Web/obj/sso-dark.png`) used a simulated configuration. Live Google and Entra ID sign-in were outside this check. No browser console errors appeared during the local account screen comparison.

No outstanding visual issues were found.

final result: passed
