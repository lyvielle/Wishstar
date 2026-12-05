# Wishstar ⭐

![Wishlist Overview](wishlist-overview.png)

A private ASP.NET-powered wishlist application for tracking desired items with detailed information and flexible organization.

## Overview

Wishstar is a lightweight, personal wishlist management system designed for small-scale private use. Built with ASP.NET, it provides a simple yet comprehensive interface for cataloging items you'd like to purchase, complete with vendor tracking, categorization, and privacy controls.

## Features

### Creating a Wish

![Create Wish Form](create-wish-form.png)

Each wish entry includes:

- **Picture** - Visual representation of the desired item (required)
- **Name** - Title of the wish (required)
- **Rating** - How much the item is wished for, 1–5 stars (shown on every card, sortable)
- **Description** - Additional details about the item (optional)
- **Vendor** - Select an existing vendor or create a new one with the **+** button (what you typed so far is kept)
- **Product Link** - Direct URL to the item (required)
- **Price** - Item cost with multi-currency support: EUR, RSD, YEN, USD, GBP (required)
- **Category** - Organize wishes by selecting or creating categories
- **Private Item** - Checkbox to restrict visibility to logged-in users only

### Importing a Wish from a Screenshot

On the "New wish" form, **Import from screenshot** reads a screenshot of a shop page (app or browser) and
pre-fills the form:

- **Name** – the product title, shortened (the full title goes into the description)
- **Price & currency** – the current price; old/struck-through prices, shipping costs and monthly rates are ignored
- **Photo** – the product photo is cropped out of the screenshot

Everything is processed on your own server (local OCR, no external service), usually in under a second.
Nothing is saved automatically: check the suggestions, then add the product link, category and so on.

### Managing Vendors & Categories

![Vendor Management](vendor-creation.png)

![Category Management](category-creation.png)

Vendors and categories can be created on-the-fly through dedicated interfaces, allowing for flexible organization as your wishlist grows.

### Browsing & Filtering

- View all wishes in a clean list format
- Filter by search text (searches both title and description)
- Filter by user who created the wish
- Filter by specific vendors or categories
- Sort by date added, rating, price or name
- Filters and the scroll position are remembered when you open a wish and come back
- Click any wish to open its product link in a new tab
- Switch viewing currency in the upper right corner
- Changes made by the other user appear live, without reloading

### Privacy & Access Control

- Secure login with email and password
- Registration by invite only: the admin creates one-time 5-character invite codes in the admin panel
  (account menu in the header) and shares them; new users sign up at `/register`
- The first account registered on a fresh installation becomes the admin (no invite code needed)
- Optional: private server – visitors who are not signed in cannot see the wishlist at all and are sent to the
  login page (switch in the admin panel)
- Optional: turn off link previews (the card with title, description and banner that Discord, WhatsApp, social
  media etc. show when the link is shared)
- Optional: require admin approval of new accounts before they can sign in (switch in the admin panel)
- Stay signed in to up to 3 accounts in one browser and switch between them with one click in the account menu
  ("Add account"); logging out of one switches to the next
- Edit or delete wishes when logged in (indicated by icons near each item)
- Control wish visibility with the "Private Item" toggle

### Languages

The app is available in English and German. It follows the language of the device/browser; signed-in users can
override it in the account menu (click your name in the top bar), which also holds the admin panel and logout.

### Install as an app (PWA)

Wishstar can be installed from the browser ("Add to Home Screen" on iOS/Android, the install icon in desktop
Chrome/Edge). It then runs in its own window, loads faster on repeat visits and shows a friendly page when offline.

## Technical Details

- Built with ASP.NET Core / Blazor Server on **.NET 10**
- Data is stored in JSON files, no database required
- Designed for 2-user private deployment
- Uploaded photos are auto-rotated, downscaled and stored as WebP; 480px/960px thumbnails are generated
  and cached, so the list stays fast even with large phone photos
- If the connection to the server drops (phone locked, tab in background), the app reconnects on its own;
  if the server has discarded the session it reloads silently and keeps your place in the list

### Running with Docker

```sh
SERVER_URL=wishes.example.com HOST_PORT=8080 DATA_DIR=/srv/wishstar/data docker compose up -d --build
```

The variables can also go into a `.env` file next to `docker-compose.yml`. Everything the app stores lives in
`DATA_DIR` on the host (default `/srv/wishstar/data`, mounted to `/app/app` in the container).

To run several instances on one host, give each its own `CONTAINER_NAME` (default `wishstar`), `HOST_PORT`,
`DATA_DIR` and compose project name (`COMPOSE_PROJECT_NAME`, or a separate folder), e.g. in its `.env`:

```sh
COMPOSE_PROJECT_NAME=wishstar-family
CONTAINER_NAME=wishstar-family
HOST_PORT=8081
DATA_DIR=/srv/wishstar-family/data
SERVER_URL=family.example.com
```

What lives in `DATA_DIR`:

| Path | Content |
| --- | --- |
| `content/cfg/*.json` | users, wishes, vendors, categories |
| `content/img/` | photos (`.cache/` holds generated thumbnails and can be deleted at any time) |
| `content/keys/` | keys that protect the login cookies – keep them, or everyone gets logged out |

### Creating users

On a fresh installation, open `/register`: the first account needs no invite code and becomes the admin.
Everyone else signs up with an invite code from the admin panel. Accounts can also be edited in
`content/cfg/users.json` (stop the container first); generate a value for the `Token` (password) field with:

```sh
docker exec -it wishstar dotnet Wishstar.dll hash-password   # or your CONTAINER_NAME
```

Passwords are stored as salted PBKDF2 hashes. Older unsalted SHA-256 hashes still work and are upgraded
automatically on the next login.

---

*A simple, personal project for managing shared wishlists between partners.*
