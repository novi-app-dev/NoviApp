# TaxiDispatch API

ASP.NET Core Web API (.NET 10) + EF Core Code First (PostgreSQL) for the taxi call center:
phone number directory, clients, companies, tariffs, payment types, driver/vehicle categories and the call log.

## Run in Docker (PostgreSQL + API)
```bash
docker compose up -d --build
```
API on http://localhost:8080, PostgreSQL on host port 5433 (user `postgres`, dev password `taxi_dev`,
override with `POSTGRES_PASSWORD`). The API applies migrations on startup (`Database__MigrateOnStartup`).

End-to-end test (needs an empty database, so start fresh):
```bash
docker compose down -v && docker compose up -d --build && bash tests/e2e.sh
```

## First run (without Docker)

1. Set the connection string with your PostgreSQL password (kept out of source control):
   ```bash
   dotnet user-secrets set "ConnectionStrings:TaxiDb" "Host=localhost;Port=5432;Database=taxi_dispatch;Username=postgres;Password=YOUR_PASSWORD" --project src/TaxiDispatch.Api
   ```
2. Restore the EF tool and create the database:
   ```bash
   dotnet tool restore
   dotnet ef database update --project src/TaxiDispatch.Api
   ```
3. Run:
   ```bash
   dotnet run --project src/TaxiDispatch.Api
   ```
   OpenAPI document (Development): `/openapi/v1.json`.
4. Create the first administrator (allowed without a header only while there are no users):
   `POST /api/users {"username":"admin","fullName":"Admin","password":"...","roleId":1}`

## Changing the schema
Edit the classes in `Entities/` or `Data/TaxiDbContext.cs`, then:
```bash
dotnet ef migrations add <Name> --project src/TaxiDispatch.Api -o Data/Migrations
dotnet ef database update --project src/TaxiDispatch.Api
```
`schema.sql` is the generated SQL of the migrations (`dotnet ef migrations script`), for review or for a DBA.

## Who is the acting user (created_by / updated_by)
**Temporary:** write endpoints read the user id from the `X-User-Id` header (an active user is required).
Replace `ApiControllerBase.ActingUserIdAsync` with the id from a real login (JWT/cookie) before production.
`POST /api/users/verify-password` checks a username and password and can be the base for that login.

## Call flow (phone system → API)
| Step | Endpoint | Effect |
|---|---|---|
| Call rings | `POST /api/calls/incoming {"phone":"041 123 456"}` | Adds the number if new, `call_count + 1`, logs the call, returns caller info (client/company, special requests) |
| Dispatcher picks up | `POST /api/calls/{id}/answer` + `X-User-Id` | `answered_at`, `answered_by_id` |
| Call ends | `POST /api/calls/{id}/end {"isSuccessful":true}` | `ended_at`; successful → `success_count + 1` (once) |

Calls older than one month are deleted by `CallRetentionService` (at startup and every 24 h); counters on `phone_numbers` stay.

## Endpoints (all CRUD: GET list, GET {id}, POST, PUT {id}, DELETE {id})
`/api/roles`, `/api/users` (disable/enable instead of delete), `/api/paymenttypes`, `/api/tariffs` (+ `/default`),
`/api/categorytypes`, `/api/categories`, `/api/companies` (+ `/{id}/categories`), `/api/clients`,
`/api/phone-numbers` (+ `/lookup/{phone}`), `/api/calls`.

Phone numbers are normalized to E.164 (`+38641123456`); default country code is `Phone:DefaultCountryCode` in appsettings.
Constraint violations (duplicate number, record still in use) return **409**.
