# UI guide (Medix Core)
Source: `Medix-Logo-Pack/Medix-Brand-Guidelines.pdf`. Tokens live in `packages/ui` (planned).

## Color tokens
| token | hex | use |
|---|---|---|
| primary | #0A8F7E | buttons, links, logo |
| primary-dark | #066B5F | pressed, small green text |
| primary-light (Core) | #19B39E | accents on navy |
| navy | #0F2A3D | text, Core sidebar & login background |
| mint | #E3F5F1 | cards, sections |
| mint-dark (Core) | #BFEAE2 | selected rows, chips on navy |
| orange | #FF7A45 | order/offer CTA only, always navy text |
| gray | #5B6B78 | secondary text |
| page-bg | #F6F9F9 | page background |
| success | #15803D | sold, stock OK |
| warning | #B45309 | near expiry (≤ 60 days) |
| danger | #B91C1C | out of stock / expired |
| info | #1D4ED8 | new online order |

## Typography
Readex Pro (Google Fonts), Arabic + Latin. Titles 600–700; body 400 / 16px; tables & POS 14–15px; notes 12px. Numbers: Western digits (0-9) in tables and money for scanning speed (confirm in Phase 0 interviews).

## Layout
- Bilingual **Arabic (default, RTL)** and **English (LTR)** via cookie `medix.lang` (`POST /language/set`, ignores browser `Accept-Language`).
  - Arabic: `<html lang="ar" dir="rtl" data-bs-theme="light">` + `adminlte.rtl.min.css`.
  - English: `<html lang="en" dir="ltr" data-bs-theme="light">` + `adminlte.min.css`.
  - Both AdminLTE CSS files (v4.10.5) are vendored locally in `Medix.Web/wwwroot/lib/admin-lte/css/` (no CDN).
  - Light theme forced (AdminLTE would otherwise follow the OS dark mode).
- Brand overrides live only in `Medix.Web/wwwroot/css/site.css` (CSS variables `--medix-*`, Bootstrap `--bs-*`).
- Login screens (`/account/login`, `/admin/login`): minimal flat split-card layout (solid navy brand rail with logo + short title, clean form panel, password show/hide toggle, inline AR/EN toggle).
- Icons: Bootstrap Icons. Forms: tag helpers + DataAnnotations with Arabic messages; client validation via jquery-validation-unobtrusive (`messages_ar` loaded only in Arabic).
- Culture `ar-EG` (default) or `en-US`, invariant number format (Western digits, `.` decimal) so typed prices parse the same everywhere. Arabic is written raw in HTML (encoder allows all Unicode).
- Latin values inside RTL text (codes, user names, barcodes): wrap in `<bdi>`.
- Core shell: navy sidebar with "Medix CORE" logo, white content on page-bg.
- Logos: `Medix-Logo-Pack/03-Medix-Core/SVG` (app), `05-App-Icon-and-Favicon` (favicon). Logo QR squares are decorative; a pharmacy's real QR is printed next to the logo.

## Forms shared by create and edit
Return `View("Form", model)` from both actions. Never wrap the form in `<partial>`: MVC drops `@section Scripts` inside a partial, so the buttons and validation silently stop working.

## POS UX rules
- Keyboard first; barcode input always focused after each action.
- Shortcuts: F2 search, ↑↓ pick line, +/- qty, Del remove, F3 qty, F4 unit, F6 discount, F7 customer, F8 hold, F9 return, F10 checkout, Esc close. `3*` before a name or barcode = quantity 3.
- Stock is always shown in packs ("4 علبة + 1 شريط"), in search results and on each line; amber when low or near expiry, red when out.
- Show per line: name, unit, batch/expiry (choosable), qty, price, total. When a quantity spans two prices, say so on the line.
- Search order: exact code, names starting with the text (even if out of stock), then what is in stock.
- Out of stock → offer alternatives and "add to shortage notebook" in the same message.
- Never lose a cart: autosaved draft, holding again replaces the held copy, clear can be undone.
- Returns: one search box (receipt barcode, short number, customer, phone, item) → pick quantities → done, with "exchange" as the next step.
- Manager approval: when the server refuses with an approval code, `Medix.askApproval` (`approval.js`) asks for a manager + PIN over the same screen and resends the same request. The cart is never lost, the PIN never stored.
- Dialogs: mark the field to focus with `autofocus`. AdminLTE focuses `[autofocus]`, else the first button, and overrides a `shown.bs.modal` handler.
- Delivery: a switch on the POS opens phone/address/courier/fee and preselects "on delivery"; the last address comes back with the phone or customer.
- Scripts: `wwwroot/js/pos.js`, `returns.js`, shared helpers in `site.js` (`window.Medix`); page data comes from a JSON config block in the view.
- Offline badge always visible in header: online / offline + pending sync count + last sync time.
- Scan → line visible < 150 ms; payment → print < 1 s.

## Receipt (80mm)
Pharmacy logo + name + branch + phone, number, date/time, cashier, lines (name, qty × unit, price, total), discount, total, paid, change, delivery block (address, fee, amount to collect), points earned and balance, footer text, Code 128 barcode of the invoice number (`Code128SvgGenerator`, shared with the Print Agent), "Powered by Medix". Arabic-first.
