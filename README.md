# TaxiDispatch API

ASP.NET Core Web API (.NET 10) + EF Core Code First (PostgreSQL) for the taxi call center:
phone number directory, clients, companies, tariffs, payment types, drivers, vehicles, the call log and rides
(with self-hosted OSRM routing and Nominatim geocoding, and a separate history database for old rides).

## Run in Docker (PostgreSQL + API + maps)
Once, before the first start (map data lives in external volumes so `docker compose down -v` keeps it):
```bash
docker volume create taxi-osrm
docker volume create taxi-nominatim
```
Then:
```bash
docker compose up -d --build
```
API on http://localhost:8080, PostgreSQL on host port 5433 (user `postgres`, dev password `taxi_dev`,
override with `POSTGRES_PASSWORD`). The API applies migrations on startup (`Database__MigrateOnStartup`) for both
databases: `taxi_dispatch` (live data) and `taxi_history` (archived rides).

The first start downloads the Slovenia map from Geofabrik (~315 MB) and imports it: OSRM (routing, http://127.0.0.1:5000)
takes a few minutes, Nominatim (address search, http://127.0.0.1:8081, ready when `/status` says `OK`) a few minutes up to
an hour depending on the machine. Later starts are quick. To refresh the map, delete the two volumes and create them again.

End-to-end test (needs an empty database, so start fresh; it waits for the map services):
```bash
docker compose down -v && docker compose up -d --build && bash tests/e2e.sh
```

## First run (without Docker)

1. Set the connection string with your PostgreSQL password (kept out of source control):
   ```bash
   dotnet user-secrets set "ConnectionStrings:TaxiDb" "Host=localhost;Port=5432;Database=taxi_dispatch;Username=postgres;Password=YOUR_PASSWORD" --project src/TaxiDispatch.Api
   dotnet user-secrets set "ConnectionStrings:TaxiHistoryDb" "Host=localhost;Port=5432;Database=taxi_history;Username=postgres;Password=YOUR_PASSWORD" --project src/TaxiDispatch.Api
   ```
   Optional map services (otherwise rides work without distance and price estimate):
   `Osrm:BaseUrl` (e.g. `http://localhost:5000`) and `Nominatim:BaseUrl` (e.g. `http://localhost:8081`).
   and the signing key for login tokens (at least 32 characters) and the phone system's API key:
   ```bash
   dotnet user-secrets set "Jwt:Key" "<random string, 32+ characters>" --project src/TaxiDispatch.Api
   dotnet user-secrets set "Pbx:ApiKey" "<random string>" --project src/TaxiDispatch.Api
   ```
   The API refuses to start without `Jwt:Key`.
2. Restore the EF tool and create the database:
   ```bash
   dotnet tool restore
   dotnet ef database update --context TaxiDbContext --project src/TaxiDispatch.Api
   dotnet ef database update --context HistoryDbContext --project src/TaxiDispatch.Api
   ```
3. Run:
   ```bash
   dotnet run --project src/TaxiDispatch.Api
   ```
   OpenAPI document (Development): `/openapi/v1.json`.
4. Create the first administrator (allowed without login only while there are no users):
   `POST /api/users {"username":"admin","fullName":"Admin","password":"...","roleId":1}`

## Changing the schema
Edit the classes in `Entities/` or `Data/TaxiDbContext.cs`, then:
```bash
dotnet ef migrations add <Name> --context TaxiDbContext --project src/TaxiDispatch.Api -o Data/Migrations
dotnet ef database update --context TaxiDbContext --project src/TaxiDispatch.Api
```
History database (`Data/HistoryDbContext.cs`): same with `--context HistoryDbContext -o Data/HistoryMigrations`.
`ride_history` is partitioned by month, so its table changes are raw SQL in the migration (EF can't declare partitions).
`schema.sql` / `schema-history.sql` are the generated SQL of the migrations (`dotnet ef migrations script --context ...`),
for review or for a DBA.

## Login and permissions
`POST /api/auth/login {"username":"...","password":"..."}` returns `{ token, expiresAt, user }`. Send the token on every
request as `Authorization: Bearer <token>` (valid 12 h, `Jwt:LifetimeHours`). In Swagger UI use **Authorize**.
`GET /api/auth/me` returns the logged-in user, `POST /api/auth/change-password` changes their own password.
Disabling a user rejects their token immediately. The token's user is the one written to created_by / updated_by / answered_by.

| Who | Can |
|---|---|
| Every logged-in user | read everything (except the user list, driver payment info and ride history); add and edit clients and phone numbers; answer calls; take, assign, complete and cancel rides |
| Supervisor | + companies and their categories, drivers (incl. categories, documents, payment info), vehicles (incl. categories, documents), list users, delete calls, correct final ride prices, ride history |
| Administrator | + users, roles, tariffs, payment types, categories, run ride archiving now |
| Phone system (`X-Api-Key` header = `Pbx:ApiKey`) | `POST /api/calls/incoming`, `POST /api/calls/{id}/end` |

No token → **401**, wrong role → **403**. Docker uses dev keys from `docker-compose.yml`
(`JWT_KEY`, `PBX_API_KEY` override them; the dev PBX key is `dev-pbx-key`).

## Call flow (phone system → API)
| Step | Endpoint | Effect |
|---|---|---|
| Call rings | `POST /api/calls/incoming {"phone":"041 123 456"}` + `X-Api-Key` | Adds the number if new, `call_count + 1`, logs the call, returns caller info (client/company, special requests) |
| Dispatcher picks up | `POST /api/calls/{id}/answer` (dispatcher's token) | `answered_at`, `answered_by_id` |
| Call ends | `POST /api/calls/{id}/end {"isSuccessful":true}` + `X-Api-Key` or a token | `ended_at`; successful → `success_count + 1` (once) |

Calls older than one month are deleted by `CallRetentionService` (at startup and every 24 h); counters on `phone_numbers` stay.

## Rides
| Step | Endpoint | Effect |
|---|---|---|
| Order | `POST /api/rides {"callId":..,"pickupAddress":"..","destinationAddress":".."}` | From a call: phone, client/company filled in. Company defaults copied (tariff, payment type, discount, signature, special requests). Addresses → coordinates (Nominatim, unless lat/lng sent; unknown address → 400), route km/min (OSRM), price estimate |
| Assign | `POST /api/rides/{id}/assign {"driverId":..,"vehicleId":..}` | Vehicle defaults to the driver's default vehicle. Returns `missingSpecialRequests` the driver/vehicle don't meet (warning only). `driverId: null` unassigns |
| Picked up | `POST /api/rides/{id}/pickup` | |
| Done | `POST /api/rides/{id}/complete {"waitMinutes":6}` | Final km = route km unless sent; final price from the tariff unless sent |
| Cancel / no-show | `POST /api/rides/{id}/cancel {"reason":".."}`, `POST /api/rides/{id}/no-show` | |

- Price: `start_fee + max(km, min_distance) × price_km`; estimate = ± `price_estimation_percentage_margin` %; final adds
  `wait_minutes / 60 × wait_time_hour`; company discount applied last; rounded to 0.10.
- Status order is enforced (wrong step → **409**); two dispatchers changing one ride at once → the second gets **409**.
- `GET /api/rides/open` is the dispatcher board (pre-booked rides by `pickupAt`). `PUT /api/rides/{id}` changes an
  ordered/assigned ride (re-geocodes and re-estimates). Rides are never deleted.
- Address helpers for the front end: `GET /api/geo/search?q=`, `/api/geo/reverse?lat=&lng=`, `/api/geo/route?...`.
- **History:** finished rides older than `RideArchive:AfterDays` (90) move nightly to the `taxi_history` database
  (`ride_history`, partitioned by month, ids plus names such as driver, vehicle, company). `GET /api/rides/history?from=&to=`
  (Supervisor, max one year), `POST /api/rides/archive-now?afterDays=` (Admin).

## Endpoints (all CRUD: GET list, GET {id}, POST, PUT {id}, DELETE {id})
`/api/auth` (login, me, change-password), `/api/roles`, `/api/users` (disable/enable instead of delete), `/api/paymenttypes`, `/api/tariffs` (+ `/default`),
`/api/categorytypes`, `/api/categories`, `/api/companies` (+ `/{id}/categories`), `/api/clients`,
`/api/phone-numbers` (+ `/lookup/{phone}`), `/api/calls`,
`/api/drivers` (deactivate/activate instead of delete; filters `search` (name, phone or driver number), `companyId`, `categoryId`,
`includeInactive`) with `/{id}/categories` (PUT replaces the list), `/{id}/payment-info` (GET/PUT/DELETE) and
`/{id}/documents` (driving licences and taxi permits; `?type=TaxiPermit&validOnly=true`); a driver's `defaultVehicleId`
must be an active vehicle and may be shared,
`/api/vehicles` (deactivate/activate, which also clears it as drivers' default; filters `search` (registration in any format,
make, model or vehicle number), `companyId`, `categoryId`, `minSeats`, `includeInactive`) with `/{id}/categories` and
`/{id}/documents` (registration, insurance, technical inspection, taxi licence),
`/api/rides` (see Rides; no delete) with `/open`, `/{id}/categories`, `/history`, and `/api/geo`.

Phone numbers are normalized to E.164 (`+38641123456`); default country code is `Phone:DefaultCountryCode` in appsettings.
Constraint violations (duplicate number, record still in use) return **409**.
