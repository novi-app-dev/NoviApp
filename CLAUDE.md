# TaxiDispatch – notes for Claude

Taxi call center backend: dispatchers take ~5,000 calls/day; every calling number is looked up
(client / company such as a hotel), counted and logged. ASP.NET Core Web API (.NET 10),
EF Core 10 Code First + Npgsql, PostgreSQL 18. Repo: https://github.com/JustPoki/TaxiDispatch (branch `main`).

## Run
- Docker (normal way): `docker compose up -d --build` → http://localhost:8080 (redirects to Swagger UI).
  DB on host port 5433, user `postgres`, dev password `taxi_dev`. Migrations apply on API startup.
- Test (needs empty DB): `docker compose down -v && docker compose up -d --build && bash tests/e2e.sh` → expect 35 passed.
- In Git Bash, prefix curl loops with `MSYS_NO_PATHCONV=1` or paths like `/api/roles` get mangled.
- Without Docker: see README (user-secrets connection string; local PostgreSQL 18 on 5432, password not known to Claude).

## Layout (src/TaxiDispatch.Api)
- `Entities/` one class per table; `Data/TaxiDbContext.cs` all constraints, indexes, seed data (snake_case names via EFCore.NamingConventions).
- `Data/Migrations/` – after model changes: `dotnet ef migrations add <Name> --project src/TaxiDispatch.Api -o Data/Migrations`,
  then regenerate `schema.sql` with `dotnet ef migrations script -o schema.sql --project src/TaxiDispatch.Api`.
- `Controllers/` CRUD per table, request/response records at the bottom of each controller file.
  Audit fields (created_by/updated_by) are set explicitly in controllers from `ActingUserIdAsync()`.
- `Services/`: `PhoneNormalizer` (E.164, default +386), `CallerInfoService` (dispatcher screen data),
  `CallRetentionService` (deletes calls older than 1 month, daily).
- Call flow: `POST /api/calls/incoming` (raw SQL upsert on `uq_phone`, counters) → `/{id}/answer` → `/{id}/end`.

## Decisions already made by the user (don't re-ask)
- Phone numbers may have no owner; owner is client OR company (never both). Counters live on `phone_numbers`.
- `updated_by/updated_at` = manual edits only; counter updates must not touch them.
- Only one month of calls kept. Users are disabled (disabled_by/at), never deleted.
- `roles` = id, role, description. `categories` = one table for driver + vehicle categories, `type_id` → `category_types`;
  no audit columns on `categories`. Companies get categories via `company_categories`.
- Tariff and payment type fields exactly as in the entities (payment_types has `code`, `call_center`, `user`).

## Open items / possible next steps
1. **Real login** – `X-User-Id` header in `Infrastructure/ApiControllerBase.cs` is a TEMPORARY placeholder; replace with JWT/cookie auth
   (`POST /api/users/verify-password` already checks passwords) and role-based authorization.
2. Drivers and vehicles tables, linked to `categories` (driver_categories / vehicle_categories) to match company special requests.
3. Rides/orders (pickup, destination, tariff, payment type, price estimate using `price_estimation_percentage_margin`).
4. Phone system (PBX) integration calling `/api/calls/incoming`; real-time push to the dispatcher screen (SignalR).
5. Automated test project (xUnit + Testcontainers) and CI; `tests/e2e.sh` is the current end-to-end check.
6. Dispatcher front end.
