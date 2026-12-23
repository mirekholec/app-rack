---
paths:
  - "src/AppRack/wwwroot/**"
---

# Mini apps (`src/AppRack/wwwroot`)

## Structure

- One app = one folder `wwwroot/{app}/` served at `/{app}/`. Lowercase name with dashes; it is also the `app` in storage.
- Reserved names, never used for an app: `launcher` (the launcher saves its tile layout as data of the app `launcher`),
  `login` (the login page and `login/password/`, the required new password) and the server paths `api`, `mcp`, `docs`, `health`, `authorize`, `token`, `register`,
  `logout`.
- Inside: `index.html`, `app.css`, `app.js`, `favicon.svg`, `apple-touch-icon.png`, more files as needed. Optional
  `AGENTS.md` with notes for agents about that app (the server never serves `.md` files).
- `apple-touch-icon.png` is the icon on the iPhone home screen (180 x 180 px, no transparency, square corners; iOS
  ignores SVG icons). Never draw it by hand: `scripts/touch-icons.sh` makes it from `favicon.svg`. Run the script after
  every new or changed favicon. It needs `rsvg-convert`; without it, render the same PNG with any other SVG tool.
- Shared files sit in the `wwwroot` root: `theme.css`, `app-storage.js`, `launcher.js`, `favicon.svg`,
  `apple-touch-icon.png`.
- Add a tile for the app to `wwwroot/index.html` (`<a class="tile" href="/{app}/" style="--accent: ...">`) with an
  inline SVG icon. `RepositoryRulesTests` fails when a folder has no tile, no `favicon.svg`, no
  `apple-touch-icon.png` or no `theme.css`.
- `login/` is the only folder in `wwwroot` that is not an app.

## Page template

- `<html lang="en" class="login-pending">`; `theme.css` hides the page until the app has checked the login.
- `<link rel="stylesheet" href="../theme.css">` is the first stylesheet, the app's `app.css` after it.
- `<link rel="icon" href="favicon.svg" type="image/svg+xml">` right after `<title>`, then
  `<link rel="apple-touch-icon" href="apple-touch-icon.png">`.
- Layout: `<main class="app-page">`, one centered column (max 880 px) for the header and the content.
- Header: always the same `app-bar` as the first child of `main`; only `{app}` and `{Name}` change:

  ```html
  <header class="app-bar">
      <a href="/" aria-label="App Rack, all apps"><img src="../favicon.svg" alt=""></a>
      <span class="app-bar-separator" aria-hidden="true">/</span>
      <h1><a href="/{app}/"><img src="favicon.svg" alt="">{Name}</a></h1>
  </header>
  ```

  The first icon leads to the launcher, the second icon with the name to the home of the app. Subpages of the app use
  the same header. Do not add other navigation into it. `RepositoryRulesTests` checks it.
- Scripts at the end of `body`: `../app-storage.js`, then `app.js`.
- No build step, no npm packages, no CDN scripts or fonts. Plain JavaScript in an IIFE with `"use strict"`.

## Data

- Persist data only through `app-storage.js` (`AppRackStorage.create("{app}")`), never `localStorage`.
- Test mode: `<script src="../app-storage.js" data-test-mode></script>` makes the same API keep the documents in this
  browser's localStorage and shows a note on the page. Types and schemas are still required. Switching to the database
  means removing the attribute; test data is not moved.
- The first successful read is the login check; then remove `login-pending`. A page without data calls
  `AppRackStorage.requireLogin()`.
- Never show a read error (including 401) as empty data: the next save would overwrite the real data.
- A save can fail with `error.conflict` (412, another window changed the document). Show the message and ask the user
  to reload; never retry blindly.
- A save fails with 400 when the document does not match its schema; show the message. It means the app and the schema
  disagree: fix the one that is wrong, never loosen the schema just to make a save pass.
- Await or chain every save and handle its error. `error.loginRequired` means the page is already redirecting.
- Static files are public. Never put data or secrets into HTML, JS or CSS.
- Every type the app uses must be registered with a schema first, see `.claude/rules/app-data.md`.
  Keep type names in constants named `*_TYPE` (checked by `AppDataSchemaTests`).

## Look (`theme.css`)

- Colors, tokens and the blue of the app's favicon and tile: skill `color-schema`
  (`.claude/skills/color-schema/SKILL.md`). It applies to every page and icon in the solution.
- Shared components in `theme.css`: `.app-page`, `.app-bar`, `.btn`, `.btn-secondary`, `.btn-danger`,
  `.btn-small`, form fields, `.error`. Reuse them before writing new styles.
- Fonts are the system stack (`--font-sans`, `--font-mono`).
