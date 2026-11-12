# TaxiDispatch – notes for Claude

Taxi call center backend: dispatchers take ~5,000 calls/day; every calling number is looked up
(client / company such as a hotel), counted and logged. ASP.NET Core Web API (.NET 10),
EF Core 10 Code First + Npgsql, PostgreSQL 18. Repo: https://github.com/JustPoki/TaxiDispatch (branch `main`).

## Run
- Docker (normal way): `docker compose up -d --build` → http://localhost:8080 (redirects to Swagger UI).
  DB on host port 5433, user `postgres`, dev password `taxi_dev`. Migrations apply on API startup.
- Test (needs empty DB): `docker compose down -v && docker compose up -d --build && bash tests/e2e.sh` → expect 97 passed.
  If Docker isn't running: start `C:\Users\bostj\AppData\Local\Programs\DockerDesktop\Docker Desktop.exe`.
- In Git Bash, prefix curl loops with `MSYS_NO_PATHCONV=1` or paths like `/api/roles` get mangled.
- Without Docker: see README (user-secrets connection string; local PostgreSQL 18 on 5432, password not known to Claude).

## Layout (src/TaxiDispatch.Api)
- `Entities/` one class per table; `Data/TaxiDbContext.cs` all constraints, indexes, seed data (snake_case names via EFCore.NamingConventions).
- `Data/Migrations/` – after model changes: `dotnet ef migrations add <Name> --project src/TaxiDispatch.Api -o Data/Migrations`,
  then regenerate `schema.sql` with `dotnet ef migrations script -o schema.sql --project src/TaxiDispatch.Api`.
  `EF.IsDesignTime` in Program.cs skips the JWT key check so `dotnet ef` needs no secrets.
  Windows Application Control sometimes blocks the freshly built DLL ("An Application Control policy has blocked this file").
  Then run the ef commands in `mcr.microsoft.com/dotnet/sdk:10.0` on a copy of the repo (rm bin/obj, `dotnet tool restore`,
  `dotnet restore`) and copy back `Data/Migrations/*` and `schema.sql`.
- `Controllers/` CRUD per table, request/response records at the bottom of each controller file.
  Audit fields (created_by/updated_by) are set explicitly in controllers from `ActingUserId` (JWT `sub` claim).
- Auth: `POST /api/auth/login` → JWT (12 h, HMAC key `Jwt:Key`, ≥32 bytes, required at startup). Disabled users' tokens are
  rejected in `OnTokenValidated` (Program.cs). Phone system uses `X-Api-Key` (`Pbx:ApiKey`, `Infrastructure/ApiKeyAuthenticationHandler.cs`).
  Policies in `Infrastructure/Policies.cs`: fallback = any staff; `Supervisor`, `Admin`, `PhoneSystem` (calls incoming/end).
  Writes on roles/tariffs/payment types/categories/users = Admin; companies + call delete = Supervisor; clients/phone numbers = any staff.
  Don't put a class-level `[Authorize]` together with action-level ones — they AND together.
  `POST /api/users` is anonymous only while there are no users (first admin). Docker dev keys are in docker-compose.yml.
- `Services/`: `PhoneNormalizer` (E.164, default +386), `CallerInfoService` (dispatcher screen data),
  `CallRetentionService` (deletes calls older than 1 month, daily).
- Call flow: `POST /api/calls/incoming` (raw SQL upsert on `uq_phone`, counters) → `/{id}/answer` → `/{id}/end`.
- Drivers (`Entities/Driver.cs`): `drivers` (deactivate/activate, never deleted; `blocked` is separate; password hashed,
  DTO only shows `hasPassword`; phone, email, driver_number unique), `driver_categories` (only Driver-type categories, else 400),
  `driver_payment_info` (1 per driver, IBAN normalized), `driver_documents` (driving_licence / taxi_permit, history kept, `valid_until` indexed).
  Read drivers/documents = any staff, write = Supervisor; payment info read + write = Supervisor.
- Vehicles (`Entities/Vehicle.cs`): `vehicles` (registration stored upper case without spaces/dashes via `Registration.Normalize`,
  unique registration / vehicle_number / vin; deactivate instead of delete, which also clears `drivers.default_vehicle_id`),
  `vehicle_categories` (Vehicle-type only), `vehicle_documents` (registration / insurance / technical_inspection / taxi_licence).
  `drivers.default_vehicle_id` is shared (not unique) and must point to an active vehicle (400). Same permissions as drivers.

## Decisions already made by the user (don't re-ask)
- Phone numbers may have no owner; owner is client OR company (never both). Counters live on `phone_numbers`.
- `updated_by/updated_at` = manual edits only; counter updates must not touch them.
- Only one month of calls kept. Users are disabled (disabled_by/at), never deleted.
- `roles` = id, role, description. `categories` = one table for driver + vehicle categories, `type_id` → `category_types`;
  no audit columns on `categories`. Companies get categories via `company_categories`.
- Tariff and payment type fields exactly as in the entities (payment_types has `code`, `call_center`, `user`).
- Driver fields as listed by the user + `driver_number` (they picked it); payment info and documents tables were designed by Claude
  and accepted. Driver ↔ vehicle link = `drivers.default_vehicle_id` (nullable, several drivers may share a car).
- Vehicle columns were Claude's proposal, approved in the plan; `vehicle_documents` was the user's choice.

## Open items / possible next steps
1. ~~Real login~~ done (JWT + roles + PBX API key). Possible later: refresh tokens, login attempt lockout, HTTPS-only in production.
2. ~~Drivers and vehicles~~ done. Possible later: expiry warnings for driver/vehicle documents (`valid_until` is indexed),
   matching company special requests against driver + vehicle categories when assigning a ride.
3. Rides/orders (pickup, destination, tariff, payment type, price estimate using `price_estimation_percentage_margin`).
4. Phone system (PBX) integration calling `/api/calls/incoming`; real-time push to the dispatcher screen (SignalR).
5. Automated test project (xUnit + Testcontainers) and CI; `tests/e2e.sh` is the current end-to-end check.
6. Dispatcher front end.
