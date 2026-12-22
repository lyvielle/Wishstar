# Wishstar – notes for Claude

Blazor Server wishlist app (.NET), deployed with `docker compose up -d --build`. Build check: `dotnet build Wishstar`.

## Layout
- Pages: `Wishstar/Components/Pages/*.razor` + code-behind `*.razor.cs`; shared UI in `Components/Shared` (`ConfirmDialog`, `FormPage`, …).
- All client JS lives in `Wishstar/wwwroot/js/app.js`, exposed as `window.wishstar.{storage,scroll,nav,upload,paste,picker,auth}`. `theme.js` handles Light/Auto/Dark.
- Styles: single `Wishstar/wwwroot/app.css` with theme tokens (dark × pink theme).
  Spacing sits on a 4px grid (rem in steps of 0.25), font sizes on a fixed scale (0.75–1.5rem), weights ≤ 600, no pink glows.
  Phones (≤ 600px): wishlist and form pages go edge to edge; check 320px width (header is tight there).
- Logo ("Gift Star"): masters + usage notes in `design/logo/` (`build.py` regenerates them, the `resources/logo-mark.svg` sprite and the banner).
  Headers show it via `<svg class="logo-mark"><use href="/resources/logo-mark.svg#mark">`; the bow takes `--logo-bow` (= `--primary-ink`).
- Image uploads go through hidden `<input type="file">` + `wishstar.upload.*` (client downscale → `/api/icon/upload` or `/api/import/screenshot`).
- Wishes for others: new-wish form has a "Wish for" select; `WishService.AddWish` sets `WishItem.AddedByUserId` (shown on the edit page).
- Vendors have `CategoryIds` (empty = all categories); the wish form filters vendor/category selects by each other, with a
  "Show all" option that re-opens the list (`wishstar.picker.open`). Type-ahead is the browser's native select behaviour.
- Price on the wish form is a text field (keeps "23.10", accepts "," and "."), parsed by `Wish.TryParsePrice`.
- Delete buttons: Shift+click skips the `ConfirmDialog` (`Show(..., skip: e.ShiftKey)`).
- Wish card edit/delete overlays show on hover/focus; on touch screens the first tap adds `.is-active` (app.js), the second opens the link.
- Pasting an image (Ctrl+V) on the wish form: `wishstar.paste` holds the file, the page asks "product photo" vs "import", then `paste.attach` puts it into the matching input and the existing handler runs.
- Accounts: `User.IsAdmin` / `IsApproved` in `users.json`; invite codes + "require approval", "private server", "link previews" and "wishes for others" flags in `registration.json`
  (`RegistrationService`). `/register` and `/login` are static pages posting via the `data-auth-form` handler in app.js;
  `/admin` is the admin panel. Unapproved users are rejected in `AuthTokens.TryValidate`.
- Multiple accounts: `wishstar_auth` is the active account; `wishstar_accounts` holds up to 2 other tokens ('.'-separated,
  `AuthTokens.ReadOthers/WriteOthers`). `LoginController.SignIn` keeps the previous account, `/api/account/switch` swaps,
  logout promotes the next one. `/login?add=true` (and `/register?add=true`) skip the "already signed in" redirect.
- Languages: English/German via `Text.T("English text")` (`Services/Text.cs`, English is the key, German dictionary;
  `@using static` in razor). Culture = `User.Language` or Accept-Language (`UseRequestLocalization` in Program.cs); JS uses
  `t(en, de)` keyed on `<html lang>`. Keep German about as long as the English. Account menu (language, admin, logout) is in Home.razor.
- Logging: user actions go through `ActivityLog.Log` (category `Wishstar.Activity`) or the controller's logger; every
  `WishService` mutation takes the acting `User`. Users log as "name (id)" (`User.ToString`), IPs via `Request.ClientIp()`.
  Don't use `NavigateTo(forceLoad: true)` from interactive pages (it logs a circuit failure 2 min later); links to static
  pages get `data-full-load`, reloads go through JS (`FullReloadAsync` in Home).
- Data lives in `$DATA_DIR` on the host (compose volume, default `/srv/wishstar/data`) (`content/cfg/*.json`). Config is cached in memory and rewritten on
  save, so manual JSON edits must be done with the container stopped.

## Git
- Commit and push as the user (git user `lyvielle`), directly to `main`, using `git`/`gh`. Do it right after finishing a change, without asking, unless told otherwise.
- **No `Co-Authored-By` or other Claude attribution** in commits or PRs.
- Commit style: `feat: …` / `fix: …`.
