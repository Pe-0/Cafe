# Café

برنامج كاشير حقيقي للويندوز لكافيه صغير — C# / .NET 8 (WinForms), قاعدة بيانات محلية SQLite.

A real Windows desktop point-of-sale for a small café — C# / .NET 8 (WinForms) with a local SQLite database.

## Download

Grab **Cafe.exe** from the [latest release](../../releases/tag/latest). It is a single self-contained file: no install, no .NET needed. Double-click and sign in.

## Default sign-ins

| User | Password | Role |
|---|---|---|
| `admin` | `admin123` | Manager (everything) |
| `cashier` | `cashier123` | Cashier (register, stock, own sales) |

Change both passwords from **Settings → Change password** on first run.

## Features

- **Register (POS):** product buttons by category, cart, discount, cash/card/wallet, dine-in/takeaway/delivery. Stock is checked before every sale; a manager can force a sale when stock is short.
- **Recipes and stock:** each product has a recipe (ingredient quantities per cup); every sale deducts ingredients automatically. Stock shows what's left, how many days it lasts, and how many cups of each product it can make. Low stock is highlighted.
- **Manager dashboard:** revenue, cost of goods, gross and net profit, expenses, waste, top products, daily numbers, per-method and per-staff breakdowns, low-stock list, CSV export.
- **Expenses, waste, stock purchases** with weighted-average costing.
- **Staff and roles:** manager vs cashier. Cost, profit and supplier prices are hidden from cashiers in the business logic itself, not just in the UI. Login locks for a minute after 5 wrong tries.
- **Shifts and drawer:** sign-in sessions with hours, actions, sales totals, and drawer open/close reconciliation.
- **Audit log:** every login, sale, void, refund, stock move and settings change, with who and when.
- **Backup:** one click saves a full copy of the database; the app also backs up before any schema migration.
- **Phone sync:** the app pushes sales, stock and products to the manager's phone dashboard (Supabase) every 30 seconds, plus a full daily cloud backup. Enter the device password once in Settings → Phone sync. The phone dashboard is the same one used by the old cafe-manager app.
- **Arabic and English UI**, Arabic (right-to-left) by default; switch in Settings.

## Phone app (manager)

The manager can follow the café from a phone browser: **https://pe-0.github.io/Cafe/** — live sales, today's profit, stock levels with low-stock alerts, shifts and the audit log. Sign in with the sync account (the same email + device password entered in Settings → Phone sync on the PC). It works even offline with the last synced data.

## Data

Everything lives in `%LocalAppData%\Cafe\cafe.db`. The schema is compatible with the old cafe-manager app, so the phone dashboard works with either.

## Build from source

```
dotnet test tests/Cafe.Tests/Cafe.Tests.csproj
dotnet publish src/Cafe.App/Cafe.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out
```

GitHub Actions builds, tests and publishes `Cafe.exe` to the `latest` release on every push, and renders UI screenshots as a build artifact.
