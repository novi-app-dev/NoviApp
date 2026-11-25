# TaxiDispatch API

ASP.NET Core Web API (.NET 10) + EF Core Code First (PostgreSQL) for the taxi call center:
phone number directory, clients, companies, tariffs, payment types, drivers, vehicles, the call log and rides
(with self-hosted OSRM routing and Nominatim geocoding, and a separate history database for old rides), a live map of the cars
and the dispatcher screen (React, `src/TaxiDispatch.Web`, served at **/dispatch**).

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

Automated tests (Docker must run: the API tests start a PostgreSQL 18 container):
```bash
dotnet test tests/TaxiDispatch.Api.Tests
dotnet test tests/TaxiDispatch.PbxBridge.Tests
cd src/TaxiDispatch.Web && npm test
```
GitHub Actions (`.github/workflows/ci.yml`) runs these on every push and pull request to `main`.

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
request as `Authorization: Bearer <token>` (valid 15 min, `Jwt:AccessMinutes`). In Swagger UI use **Authorize**.
Login also sets an HttpOnly cookie `taxi_refresh` (path `/api/auth`): `POST /api/auth/refresh` exchanges it for a new
token (and a new cookie), so the screens stay logged in while used; after 12 h without use (`Jwt:RefreshIdleHours`)
the login ends. `POST /api/auth/logout` ends it at once. 5 wrong passwords in a row lock the account for 15 minutes
(an admin can unlock it in the Users form: `POST /api/users/{id}/unlock`).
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
| Cancel / no-show | `POST /api/rides/{id}/cancel {"reason":".."}`, `POST /api/rides/{id}/no-show` | Only before pickup (ordered / assigned); once the passenger is in the car the ride is completed, not cancelled |

- Price: `start_fee + max(km, min_distance) × price_km`; estimate = ± `price_estimation_percentage_margin` %; final adds
  `wait_minutes / 60 × wait_time_hour`; company discount applied last; rounded to 0.10.
- Status order is enforced (wrong step → **409**); two dispatchers changing one ride at once → the second gets **409**.
- `GET /api/rides/open` is the dispatcher board (pre-booked rides by `pickupAt`). `PUT /api/rides/{id}` changes an
  open ride, also while the passenger is in the car (e.g. a new destination; re-geocodes, re-routes, re-estimates).
  Rides are never deleted.
- Address helpers for the front end: `GET /api/geo/search?q=`, `/api/geo/reverse?lat=&lng=`, `/api/geo/route?...`
  (`&shape=true` adds the route line as `[lat, lng]` points).
- `POST /api/rides/estimate {"pickupLat":..,"pickupLng":..,"destinationLat":..,"destinationLng":..,"companyId":..}`:
  km, minutes, price range and route line for the order form, before saving; tariff and discount chosen as on create.
- `GET /api/rides/{id}/nearest-units?limit=5`: free cars (feed status 0) with an active, unblocked vehicle and no open ride,
  nearest first by driving time (OSRM table for the 15 nearest by straight line; straight-line km when OSRM is down,
  `byRoad: false`). Each has the vehicle's default driver (null = can't be assigned in one click) and `missingSpecialRequests`.
- `GET /api/units/nearest?lat=&lng=&categoryIds=2&categoryIds=1&limit=3`: the same for any point (order form, before the
  ride exists), but only cars that meet ALL the given special requests (driver categories on the driver, vehicle ones on
  the vehicle).
- **History:** finished rides older than `RideArchive:AfterDays` (90) move nightly to the `taxi_history` database
  (`ride_history`, partitioned by month, ids plus names such as driver, vehicle, company). `GET /api/rides/history?from=&to=`
  (Supervisor, max one year), `POST /api/rides/archive-now?afterDays=` (Admin).

## Dispatcher screen
Two windows, one per monitor, in the same browser:
- **Call center window** — **http://localhost:8080/dispatch** (log in with a staff user): the rides board over the full
  width. **F2** / **+ New order** and a click on a ride open a **dialog** over the board (an order being typed closes
  only with its own Cancel / × or by saving; ride details also close with Esc or a click beside the dialog). The order
  dialog is wide: the fields on the left, map, estimate and nearest cars on the right. After the phone lookup it shows
  when the number last called and its last ride with its status (an active ride first, with **Open ride**).
  Each board list (waiting, on the way, with passenger, pre-booked) scrolls on its own and has a search field (ride
  number, passenger, company, phone in any format, addresses, car, driver, special requests; Esc clears it).
  **🗺 Map window** opens the map (a green dot = the map window is connected); drag it to the other monitor.
- **Map window** — **http://localhost:8080/dispatch/map**: live cars, open ride pickups as numbered pins, and what the
  call center window is working on: the selected ride with its route and dashed lines to the nearest free cars, the
  order being typed (A / B and route). Clicking a ride pin opens that ride in the call center window.

The windows talk over the browser's BroadcastChannel (same browser, same address; nothing goes through the server).
Logging in or out in one window does the same in the other; a map window opened by hand takes the login of the open call
center window. Each window reads the API itself, so the map also works alone (e.g. on a wall screen).

- **Board**: open rides in four columns: waiting for a car (minutes waiting, red after 5; pre-booked show their
  time), car on the way, with passenger, pre-booked. Changes appear at once (live push, SignalR; "Live" in the header);
  while the push connection is down the screens refresh every 5 s.
- **Incoming calls** (phone system, see [docs/asterisk.md](docs/asterisk.md)): a ringing card shows on the call center of
  the dispatcher whose extension rings (Admin → Users → Phone extension); when they pick up, the new order opens with the
  caller already looked up. A click on the card does the same by hand.
- **⚠ documents** in the header: driver and vehicle documents that expired or run out within the warning days
  (Admin → Commission & warnings, default 30).
- **New order** (button or **F2**): the phone number is looked up on leaving the field (client / company, VIP / blocked,
  company tariff, payment type, special requests and address filled in); pickup and destination with address search or
  📍 then a click on the form's own map (or on the map window, if open; Esc cancels); company type-ahead (external partners);
  live km / minutes / price estimate; a small map with the route and the 3 nearest free cars that meet the ticked special
  requests (★ = the car that would be assigned: fastest with a driver). The map window shows only A / B for the order.
- **Ride** (click a card, or a pin in the map window): details, Picked up / Complete / Edit / Unassign / No-show / Cancel, **nearest free
  cars** with one-click Assign (warns about missing special requests), and assigning any driver by name.

Source: `src/TaxiDispatch.Web` (Vite + React + TypeScript, react-leaflet, TanStack Query), in the solution as the
JavaScript project `TaxiDispatch.Web.esproj` (Visual Studio: build = `npm run build` into the API's wwwroot, start = the
Vite dev server; needs the "ASP.NET and web development" or "Node.js development" workload). The Dockerfile builds it into
the API's `wwwroot/dispatch`. Development with hot reload against the API in Docker:
```bash
cd src/TaxiDispatch.Web && npm install && npm run dev
```
then open http://localhost:5173/dispatch/ and http://localhost:5173/dispatch/map (`/api` is proxied to http://localhost:8080; set `API_URL` for another API).
Without Docker, `npm run build` writes the files into `src/TaxiDispatch.Api/wwwroot/dispatch` for `dotnet run`.


## Rides and statements
- **Rides** — **http://localhost:8080/dispatch/rides** (everyone): search rides by date, status, phone, company, driver,
  payment type and text (address, passenger, client, note, `#ride`). Supervisors also search the **Archive** (rides moved
  to the history database after 90 days). Click a ride for all its details.
- **Statements** — **http://localhost:8080/dispatch/statements** (supervisors, admins): completed rides per company for a
  month (live and archived), totals, and Excel files per company or for all companies (a summary sheet plus one sheet per
  company), to bill companies that pay at the end of the month. Invoices themselves are made in the accounting program.
## Dashboard (admins and supervisors)
Admins and supervisors land on **http://localhost:8080/dispatch/dashboard** after logging in (dispatchers land on the
call center and don't see it). The menu at the top of every page switches Dashboard / Call center / Rides / Statements / Admin / Map window;
from the call center the other pages open in their own tab so dispatching keeps running.

- **Period:** Today, Yesterday, Last 7 days (default), This month, Last month, or any dates (at most 366 days); kept in
  the address (`?from=&to=`), refreshed every minute. **Show as tables** turns every chart into a table.
- **Cards:** successful rides, total earnings, driver earnings, company earnings.
- **Trip activity:** rides per day by outcome: Successful (completed), Cancelled (cancelled after a car was assigned),
  Unhandled (cancelled with no car), No customer (no-show).
- **Total earnings:** final prices of completed rides, change against the previous period of the same length, per
  payment type.
- **Hours active:** time cars were online in the fleet feed (from the saved track, so only the last 30 days).
- **Booking channels** (call center / user app / web), **Special requests** per day, **Peak hours** (by hour of day),
  **Driver pickup radius** (assigned and completed rides by the car's straight-line distance to the pickup when it
  was assigned; success rate = completed of assigned).
- Live and archived rides count together (`taxi_history`). A ride counts on the day it was due (pickup time, else
  order time), in local time (`Stats:TimeZone`, default Europe/Ljubljana). Amounts use `Stats:Currency` (default EUR).
- API: `GET /api/stats/dashboard?from=2026-11-01&to=2026-11-30` (Supervisor).

**Commission (driver / company earnings):** Admin → Commission sets the company's default share of ride prices; a
driver's own **Commission %** (Admin → Drivers) overrides it. The % is frozen on the ride when it is completed
(`rides.commission_percent`), so later changes don't rewrite past earnings. API: `GET/PUT /api/settings/commission`
(read Supervisor, change Admin). Assigning a ride also stores the car's distance to the pickup (`assign_distance_m`).

## Admin page
**http://localhost:8080/dispatch/admin** (or **⚙ Admin** in the call center header, opens a new tab): master data,
with a searchable list on the left and the record on the right. Links work per record, e.g. `/dispatch/admin#drivers/12`.

| Section | What you can do | Who can change it |
|---|---|---|
| Companies | defaults (tariff, payment type, discount, signature, invoice, tax), special requests, phone numbers, its clients | Supervisor |
| Clients | name, company, address (used as pickup), notes, VIP / blocked, phone numbers | any staff |
| Phone numbers | label, owner (client **or** company), call counters; add by hand | any staff |
| Drivers | details, app password, company, default vehicle, blocked; categories; documents; payment info (Supervisor only); deactivate | Supervisor |
| Vehicles | details, car number (links the car on the map), company, blocked; categories; documents; deactivate | Supervisor |
| Tariffs | prices with a 10 km example (same formula as the API), default tariff | Admin |
| Payment types | code, name, call center / app | Admin |
| Categories | driver / vehicle categories (special requests) | Admin |
| Users | create, role, reset password, disable / enable (logged out at once); hidden for dispatchers | Admin (Supervisor reads) |

- Forms the role can't change are shown read-only; the API enforces the same rules (403).
- Documents: expired = red, expiring within 30 days = amber; old ones stay as history.
- "Add number" on a client or company links a number that has called before when nobody owns it yet, and says who owns
  it otherwise.
- Changes reach the call center at once (it reloads tariffs, payment types, categories and callers on its next refresh).

## Car map (live positions)
Open **http://localhost:8080/map** and log in with a staff user. The page shows every car from the fleet system's
position feed, refreshed every 5 s: an arrow in the driving direction with the car number, colored by status. Click a car
for its vehicle, driver and current ride, and **Track 1 h** for its route. The legend counts cars per status and hides a
status when unticked (offline is hidden by default). The search box finds a car by number.

| Feed status | Meaning | `statusName` | Color |
|---|---|---|---|
| < 0 | offline | `offline` | gray |
| 0 | free | `free` | green |
| 1 | assigning | `assigning` | yellow |
| 2 | on the way to the customer | `to_customer` | orange |
| 3 | with the customer | `with_customer` | red |

- Feed: `Units:FeedUrl` (XML `ArrayOfMapMarker`), read every `Units:PollSeconds` (5) by `UnitPollingService`.
  Empty URL = off. When the feed is down, the last positions stay and the page shows a red banner.
- Matching: the feed's `Title` = `vehicles.vehicle_number` (active vehicles). Driver = the driver of the car's open ride,
  otherwise the drivers with that car as default vehicle. A car without a matching vehicle has a dashed label.
- Track: `unit_positions`, partitioned by day (`unit_positions_yyyy_mm_dd`), a row when a car moved 20 m, changed status or
  after 60 s. Kept `Units:TrackKeepDays` (30) days; older daily partitions are dropped.
- API: `GET /api/units` (live list), `GET /api/units/{feedId}/track?from=&to=` (default last hour, max 24 h),
  `GET /api/units/map-config` (tiles, no login).
- Tiles: `Map:TileUrl` (default the public OpenStreetMap servers, fine for a few dispatchers under their usage policy;
  point it at a self-hosted tile server for heavier use) and `Map:Attribution`.
- Demo (dev only): `Units:DemoUnits` = number of simulated cars D1, D2, … driving circles around Ljubljana with status
  free (D1, D2, D6) / assigning / to customer / with customer / offline, added to the real feed (only while it is up). docker-compose sets 7; 0 or missing = off.
- The feed URL needs no login: anyone who knows it can see the cars. Worth raising with the feed's provider.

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
`/api/rides?phone=` (a caller's rides: from their calls or with it as passenger phone),
`/api/stats/dashboard`, `/api/settings/commission` (see Dashboard),
`/api/rides` (see Rides; no delete) with `/open`, `/estimate`, `/{id}/nearest-units`, `/{id}/categories`, `/history`,
`/api/geo` and `/api/units` (see Car map).

Phone numbers are normalized to E.164 (`+38641123456`); default country code is `Phone:DefaultCountryCode` in appsettings.
Constraint violations (duplicate number, record still in use) return **409**.
