# TaxiDispatch – notes for Claude

Taxi call center backend: dispatchers take ~5,000 calls/day; every calling number is looked up
(client / company such as a hotel), counted and logged. ASP.NET Core Web API (.NET 10),
EF Core 10 Code First + Npgsql, PostgreSQL 18. Repo: https://github.com/JustPoki/TaxiDispatch (branch `main`).

## Run
- Docker (normal way): `docker compose up -d --build` → http://localhost:8080 (redirects to Swagger UI).
  DB on host port 5433, user `postgres`, dev password `taxi_dev`. Migrations apply on API startup.
- Maps: external volumes `taxi-osrm` / `taxi-nominatim` must exist (`docker volume create`, already done on this machine);
  first start downloads + imports Slovenia (OSRM ~1 min, Nominatim ~5 min here). Host ports: OSRM 127.0.0.1:5000, Nominatim 127.0.0.1:8081.
- Test (needs empty DB): `docker compose down -v && docker compose up -d --build && bash tests/e2e.sh` → expect 241 passed (feed + nearest-car checks are skipped if the outside position feed is down).
- Unit / integration tests: `tests/TaxiDispatch.Api.Tests` (xUnit + Testcontainers postgres:18 + SignalR client, `ApiFactory`
  = WebApplicationFactory with maps / feed / daily jobs off, one shared DB per run → tests use unique data via `Data.cs`;
  archive-now archives ALL finished rides, so search tests only use open rides) and `tests/TaxiDispatch.PbxBridge.Tests`
  (fake AMI socket + fake API). Front end: `npm test` (vitest). CI: `.github/workflows/ci.yml` (tests the csproj files,
  not the slnx, because of the esproj). Locally Application Control blocks the test DLLs → run in the SDK container:
  copy `src/TaxiDispatch.Api`, `src/TaxiDispatch.PbxBridge`, `tests/*` (without bin/obj) + `dotnet-tools.json` to the
  scratchpad, then `docker run -v <copy>:/repo -v //var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal --add-host host.docker.internal:host-gateway -w /repo mcr.microsoft.com/dotnet/sdk:10.0 dotnet test tests/...`
  (`MSYS_NO_PATHCONV=1` in Git Bash). Invoice PDF tests need a font: run `bash -c "apt-get update && apt-get install -y fonts-dejavu-core && dotnet test ..."` in that container (CI installs it too). The test project pins EF Core Relational 10.0.16 (else an older one from Npgsql wins there).
  `down -v` keeps the map volumes (external). e2e sends bodies via stdin because Windows argv mangles UTF-8 (š, č, ž).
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
  `dotnet restore`) and copy back `Data/Migrations/*` and `schema.sql`. Copy only `src`, `dotnet-tools.json`, `TaxiDispatch.slnx`
  into the container: Visual Studio's `.vs` folder is locked and breaks `cp -r` of the whole repo.
- Two DbContexts → every `dotnet ef` command needs `--context TaxiDbContext` or `--context HistoryDbContext`
  (`-o Data/HistoryMigrations`, script → `schema-history.sql`). `ride_history` is `PARTITION BY RANGE (ride_at)` via raw SQL in
  `InitialHistory`; later history table changes must also be hand-written SQL (ALTER on the parent propagates to partitions).
- `Controllers/` CRUD per table, request/response records at the bottom of each controller file.
  Audit fields (created_by/updated_by) are set explicitly in controllers from `ActingUserId` (JWT `sub` claim).
- Auth: `POST /api/auth/login` → JWT (15 min `Jwt:AccessMinutes`, HMAC key `Jwt:Key`, ≥32 bytes, required at startup) +
  HttpOnly cookie `taxi_refresh` (path /api/auth, SameSite Strict). User's choices: 15 min access + logged out after 12 h
  without use (`Jwt:RefreshIdleHours`); 5 wrong passwords → locked 15 min, admin can unlock; history of users = Admin.
  `refresh_tokens` (`Entities/RefreshToken.cs`, `Services/RefreshTokens.cs`, migration `LoginSessions`): SHA-256 only,
  rotation per refresh (family_id), a replaced token still works 30 s (`Grace`: call center + map window refresh at once),
  later reuse ends the family; `POST /api/auth/refresh` / `logout` (anonymous, cookie); admin password reset + disable
  revoke all of the user's; expired rows deleted on login. Lockout: `users.failed_logins` / `locked_until`
  (`LoginLockout`), login answers 401 "Too many wrong passwords. The account is locked for {0} min." (also for the right
  password), failures logged (ILogger, user + IP), `POST /api/users/{id}/unlock` (Admin), `UserDto.lockedUntil`.
  Front end `api/client.ts`: `authedFetch` retries once after `refreshToken()` (single flight) on a 401, renewal timer
  ~1 min before exp (random 0–20 s), `auth.logout()` (every Log out button), `auth.restore()` in main.tsx (new tab /
  reload logs in from the cookie), `auth.fresh()` = SignalR accessTokenFactory; `wwwroot/map.html` renews too. Tests set
  `Jwt:AccessMinutes` 600 (shared admin token). Disabled users' tokens are
  rejected in `OnTokenValidated` (Program.cs). Phone system uses `X-Api-Key` (`Pbx:ApiKey`, `Infrastructure/ApiKeyAuthenticationHandler.cs`).
  Policies in `Infrastructure/Policies.cs`: fallback = any staff; `Supervisor`, `Admin`, `PhoneSystem` (calls incoming/end); partner policies see "Partner roles".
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
- Rides (`Entities/Ride.cs`, `Controllers/RidesController.cs`): status ordered → assigning → assigned → picked_up → completed, or
  cancelled / no_show, later deleted (user's choices: Assign = car OFFERED (assigning) until `POST {id}/confirm` ("Driver
  confirmed" button) → assigned; pickup / no-show / unassign / re-assign also from assigning; `POST {id}/delete` =
  Supervisor, completed / cancelled / no_show only → deleted (row kept, who/when in rides_audit, "Delete ride…" in the Ride
  search window); deleted rides drop out of dashboard / statements / counts by their status filters, archive like finished;
  board shows assigning in "Car on the way"; `Ride.CarStatuses`, `UnitMatcher.DrivingStatuses` include assigning) (enums stored snake_case via `Infrastructure/SnakeCaseEnumConverter`; check constraints keep status and
  timestamps consistent). `Version` = xmin concurrency token → `DbUpdateConcurrencyException` → 409 in DbConflictExceptionHandler.
  Create copies company defaults (tariff → else default tariff, payment type, discount, signature, `company_categories` → `ride_categories`).
  Payment types with `call_center = false` are rejected for source=phone. Assign returns missing special requests (warning, not blocking).
  Any staff runs the flow; Supervisor `PUT {id}/final`. Prices (user rule, whole app): only successful rides have a ride
  price (`final_price`, set by Complete; DB `chk_rides_final_price` = NULL unless completed / deleted); every other ride
  shows only the info price (`estimated_price_min/max`, saved with the order, never overwritten by the ride price).
  Front end always via `components/RidePrice.tsx` (`hasRidePrice`; info price muted with an "info" tag) — ride search,
  ride details, partner portal; dashboard / statements sum final_price only. `call_id` SetNull because calls are deleted after a month.
  `rides.call_answered_at` = the call's answered_at copied when a ride is created with callId (stays after the call is
  deleted; `RideCallAnsweredAt` backfilled from existing calls; also in ride_history). Ride search window shows the steps
  (call accepted → ordered → assigned → picked up → completed / cancelled / no-show) with seconds and "+m:ss" since the
  step before plus a total (`timeline()` in RideSearch.tsx, `duration()` in format.ts; user's choice).
  Edit (`PUT {id}`) is allowed for every open status incl. picked_up; cancel only for ordered / assigned (user rule:
  no cancelling with the passenger in the car).
  Extra stops (user's choices: max 3 = `RideStop.Max`, price = tariff on the longer route only, no per-stop fee):
  `ride_stops` (ride_id, position 1–3, address, lat, lng; cascade; `AddRideStops`). `RideRequest.Stops` replaces the list
  (null on an edit = unchanged; rows updated in place per position, not delete + insert), stops need a destination (400),
  geocoded like the pickup; route / estimate = OSRM through pickup → stops → destination (`OsrmClient.RouteAsync(points)`,
  `RoutePoints`); `EstimateRequest.Stops`; `GET /api/geo/route?via=lat,lng;lat,lng`; ride search matches stop addresses.
  `RideDto.Stops`; `ride_history.stops` text[] (addresses, `HistoryStops`). Front end: order form "+ Add stop" at the right of
  the Destination label → numbered compact `AddressInput` rows (`stopNumber`, `onRemove`) inside the destination tab stop
  (Tab 1 → 2 → destination); purple numbered markers (`stopIcon` in DispatchMap, also OrderMap / draft); board chip
  "n extra stops", ride details list, ride search details.
- Maps (`Services/Geo/GeoClients.cs`): `NominatimClient` / `OsrmClient` typed HttpClients, 5 s timeout, errors → null/empty
  (an order is never blocked by maps being down). Empty `Osrm:BaseUrl` / `Nominatim:BaseUrl` = off. `PriceCalculator` = tariff math.
- History DB `taxi_history` (`Data/HistoryDbContext.cs`, `Entities/History/RideHistory.cs`): flattened copy with ids + names.
  `Services/RideArchiver.cs` moves finished rides older than `RideArchive:AfterDays` (90), batches of 1000, creates
  `ride_history_yyyy_mm` partitions, skips ids already copied, then deletes from the main DB. `RideArchiveService` runs it daily.
  `GET /api/rides/history` Supervisor (max 1 year range), `POST /api/rides/archive-now` Admin.
- Car map (`Services/Units/`, `Controllers/UnitsController.cs`, `wwwroot/map.html` at `/map`): `UnitFeedClient` reads the
  fleet feed `Units:FeedUrl` (XML `ArrayOfMapMarker`, no auth, no timestamp), `UnitPollingService` every 5 s → `UnitTracker`
  (in-memory snapshot) + `unit_positions` track (row when moved ≥ 20 m / status changed / 60 s). `unit_positions` is
  `PARTITION BY RANGE (recorded_at)` via raw SQL in `AddUnitPositions`; daily partitions created/dropped by the poller
  (`Units:TrackKeepDays` 30). `GET /api/units` matches feed `Title` to `vehicles.vehicle_number` live (no cache).
  Static files are served before auth (page anonymous, data needs the JWT). Leaflet 1.9.4 from cdnjs, OSM tiles (`Map:TileUrl`).
  `Services/Units/UnitMatcher.cs` = unit → vehicle → ride/driver matching, shared by `/api/units` and nearest-units.
  Demo cars D1, D2, D6 are free (status 0); demo cars are only added while the real feed is up.
- Dispatcher screen (`src/TaxiDispatch.Web`, Vite + React 18 + TS, react-leaflet 4, TanStack Query 5; no UI kit, plain CSS;
  in `TaxiDispatch.slnx` as `TaxiDispatch.Web.esproj`, Microsoft.VisualStudio.JavaScript.Sdk, built with the solution):
  served at `/dispatch` via `MapFallbackToFile("/dispatch/{*path:nonfile}")` (no separate `/dispatch` redirect: routing
  ignores the trailing slash, it looped). Build output `src/TaxiDispatch.Api/wwwroot/dispatch` is gitignored; the Dockerfile
  has a `node:22-alpine` stage that builds it. Dev: `.claude/launch.json` "dispatch-web" = Vite on 5173, `/api` proxied to 8080,
  open `/dispatch/`. The container serves the build baked into the image, so UI changes need `docker compose up -d --build`.
  Refreshed by live push (SignalR, see below); polls `/api/rides/open` + `/api/units` as fallback.
  Two windows (two monitors): `/dispatch/` = call center (full-width board; new order / edit / ride details in `components/Dialog.tsx` over it, driven by the same `drawer` state; no side panel any more; order form = dialog filling almost the whole window (user's choice; `.dialog-box.wide` 100% × 100vh − 24 px) that must never scroll (user rule): main fields left (`.order-fields`: phone row, pickup time, pickup, stand/zone, destination, note, company, tariff + payment, buttons) + right column (`.order-side`, CSS order 2: map that takes the column's free height (flex, `SizeWatcher` → invalidateSize), nearest cars, then `.order-extra` = special requests; below 860 px window height (`COMPACT_ORDER_FORM`, `useMediaQuery.ts`) pickup time + tariff / payment go back into `.order-extra`; Esc twice within 1 s closes the form like Cancel (App.tsx); special requests: one tinted box per category type, `.request-group.driver` blue / `.vehicle` green, checkboxes in a grid with equal column widths so they align across boxes — same classes in admin `CategoryChecks`), `CallerSummary` (`components/CallerHistory.tsx`) = one line in the dialog title row (form never grows): caller name + VIP / BLOCKED chips + Not this caller, calls · completed rides (`CallerInfo.completedRides`: main rides by phone_number_id or passenger phone + ride_history by phone) · last call, last ride status from `GET /api/rides?phone=` (active first, "Open ride"); board lists scroll separately (`.board .group` overflow, sticky `.group-head` with a per-list search, `matches()` in RideBoard.tsx); `CallCenter` in App.tsx),
  `/dispatch/map` = map (`components/MapWindow.tsx`, chosen by `isMapWindow()` from the path; no router).
  Map category filter (user's request): drop-down in the map tools bar (`DispatchMap`, Driver / Vehicle groups, saved in
  localStorage `taxi.dispatch.mapCategory`, "n of N cars") shows only cars whose vehicle or driver(s) have that category;
  `GET /api/units` returns `categoryIds` per unit (vehicle + its drivers). Nearest cars of the current ride stay visible.
  Closest cars popup (user's request): click a waiting (Ordered) customer pin on the map window → `components/ClosestCars.tsx`
  popup with the 3 closest cars, free AND with a customer on board (feed status 3), ordered by road km (user's choice:
  distance): a busy car counts car → its picked_up ride's destination → this pickup (`NearestUnitFinder.ClosestAsync`,
  `GET /api/rides/{id}/closest-cars?limit=3`, Ordered only, 10 best by straight line of each kind asked from OSRM;
  status 1 / 2 cars and busy cars whose ride has no destination are left out; missing special requests = warning).
  Dashed lines car → pickup (green) / car → drop-off B → pickup (amber) while the popup is open; car number = find on map.
  "Pošlji" / Send per car with a driver = the normal assign (`rideApi.assign`, same toasts as ride details; busy cars
  allowed), closes the popup. Waiting pins (user's choice, variant A): Ordered rides show the waiting time inside the pin
  instead of the id (`waitingSince` = created_at, or a later pickup_at; `waitLabel` "45s" / "4'" / "2h" / "6d";
  `waitLevel` green < 3 min, amber < 8 min, red; format.ts, tested), ticking every 1 s under a minute else 15 s; the id
  stays in the tooltip ("waiting 4'") and popup.
  Tests `ClosestCarsTests`.
  Map route view (user's choices: one car, line + time slider, max 24 h): "Route" button in the map tools / "Show route" in a
  car popup → `components/RouteView.tsx` (`RoutePanel`: car number, Last hour / 4 h / Today / Yesterday / Custom, summary
  km + stops, slider + Play 1–300×; `RouteLayer`: line coloured by feed status, A/B, stops ⏸, moving car). Pure helpers in
  `src/route.ts` (stop = ≥ 5 min within 50 m; tested). API `GET /api/units/route?car&from&to` (any staff; by `unit_title`,
  index `(unit_title, recorded_at)`; 400 for > 24 h or older than Units:TrackKeepDays).
  `src/sync.ts` BroadcastChannel "taxi-dispatch": call center sends `state` (selected ride id, nearest list, order draft,
  picking); map sends `select` / `pick` / `cancelPick`; `hello` / `bye` / `mapBye` for linking; `token` keeps login/logout
  in step (`auth.set(token, fromOtherWindow)`). Each window polls the API itself.
  Pre-bookings (user's rules): each ride has `rides.prebook_alert_minutes` ("send ahead", set only with a pickup time;
  order form drop-down right of the date/time, choices + preselected from app_settings `PrebookAlertOptions` "15,30,45,60" /
  `PrebookAlertDefault` 15, `GET/PUT /api/settings/prebook`, System settings "Pre-booked rides"; API fills the default when
  none is sent). format.ts: `inPrebookList` = Ordered with pickup ahead → board "Pre-booked" group (by day) until a car is
  assigned (or pickup passes → Waiting for a car); `isPrebookDue` = within its minutes → red `.card.due` "· send now";
  `isUpcomingPrebooking` = Ordered/Assigned further away than its minutes → off the map, no nearest cars / suggestion,
  no pickup / no-show buttons. Status comparisons use raw enum values (never t("Ordered")). Rides are cancelled, never deleted.
  Order form company = type-ahead `components/CompanyInput.tsx` over External companies (`usePartnerCompanies` via `allCompanies()` = every page of `/api/companies` (max 500 per page; ~700 companies), filtered
  client-side); picking one applies its tariff / payment / special requests / address like the phone lookup does.
  Order form map (`components/OrderMap.tsx`): route from the estimate + `GET /api/units/nearest` (`useNearestToPoint`,
  every 10 s) = nearest free cars meeting ALL ticked requests (`NearestUnitFinder` in `Services/Units`, also behind
  `rides/{id}/nearest-units`, which lists all cars with missing requests instead). ★ likely = first with a driver.
  The map window no longer draws the order route (only A / B). 📍 picks on the form map (`OrderMap` `picking`/`onPick`;
  styled on `.order-map-wrap` because MapContainer ignores className changes) or the map window; no longer opens it.
  Dashboard `/dispatch/dashboard` (`components/Dashboard.tsx`, lazy-loaded so recharts 2.13 stays out of the call center
  bundle; `isDashboardWindow()`): Admin + Supervisor land there after logging in on `/dispatch/` (`Login.tsx`); top menu
  `components/TopNav.tsx` on call center / dashboard / admin (from the call center it opens pages in named tabs).
  API `GET /api/stats/dashboard?from&to` (Supervisor, ≤ 366 local days) = `Services/DashboardStats.cs`: one raw-SQL
  `GROUPING SETS` query per database (rides: `COALESCE(pickup_at, created_at)`; ride_history: `ride_at`) via ADO
  (`GetDbConnection`, not EF SqlQuery), plus categories, previous-period earnings and hours active (`unit_positions`,
  `lead()` gaps capped at 120 s, so only the 30 kept days). Outcome: completed / cancelled with driver = cancelled /
  cancelled without driver = unhandled / no_show. Charts: reference palette from the dataviz skill; trip outcome colours
  (#1baf7a, #e34948, #eda100, #6250d6) validated in that stack order; `isAnimationActive={false}` (animations never finish
  in a hidden browser pane); line dots need an explicit fill.
  Commission: `app_settings` key/value (`CommissionPercent`, `Controllers/SettingsController.cs`), `drivers.commission_percent`
  (null = default), `rides.commission_percent` frozen in `Complete`; `rides.assign_distance_m` set in `Assign` from the
  live feed (vehicle_number = feed title). Both copied to ride_history (`HistoryCommission` migration).
  Admin page `/dispatch/admin` (`src/admin/`, `isAdminWindow()`): hash routing `#section/id|new` in `Admin.tsx`; shared
  `fields.tsx` (inputs, `EntityPicker`), `ListPane.tsx`, `useCrud.ts` (`can(level)` from the JWT role, `useWrite` →
  invalidates all queries), `DocumentsTable`, `CategoryChecks`, `OwnedNumbers`; one file per section in `admin/sections/`.
- System settings (admin menu, `admin/sections/Settings.tsx`) = the `app_settings` key/value table: CommissionPercent,
  DocumentWarnDays, OrderFormTabOrder. Order form keyboard: `GET/PUT /api/settings/order-form` (`{tabOrder: string[]|null}`,
  read any staff, write Admin, null = every field as laid out); seeded `pickup,destination,note,company,submit` (user's
  choice, `OrderFormTabOrder` migration). Keys + labels + built-in order in `src/tabOrder.ts` (`nextStop`, tested);
  stops are `data-field="key"` elements (`.tab-stop` = display: contents wrappers); `components/formKeys.ts`
  `handleFormKeys` on the form: Tab / Shift+Tab / Enter follow the order (Enter on a button clicks it, Shift+Enter in the
  note = new line, Enter in an address / company suggestion list chooses and moves on); multi-input stops (pickup time,
  special requests) step through their inputs; the form opens on the first stop (`focusFirstStop`); phone lookup on blur.
- Languages (user's choices: per user, Serbian = Latin, everything translated): en (default, source text), sl, de, sr.
  `users.language` (check constraint, `AddUserLanguage`), JWT claim `lang`, login returns it; `PUT /api/auth/language` (own),
  admin Users form field. Server: `Infrastructure/Languages.FromRequest` (Accept-Language) + `Infrastructure/Messages.T`
  (catalog keyed by the English text, `{0}` templates as regexes, per-template word maps for ride status/action and
  polygon names) applied to EVERY ProblemDetails in `AddProblemDetails(CustomizeProblemDetails)` (title, detail,
  validation errors incl. ASP.NET defaults) and to the Excel statements (`CompanyStatements.Excel(..., lang)`).
  Controllers keep writing English — a new message needs a catalog entry (LocalizationTests).
  Front end `src/i18n/`: `t("English text", { vars })` (fallback = the key), plural forms via Intl.PluralRules
  (`{ one, two, few, other }`, var `n`), dictionaries `sl.ts` / `de.ts` / `sr.ts` (same keys, checked by
  i18n.test.ts) + `en.ts` (only English plurals); `locale()` for dates/numbers (no more "sl-SI"). main.tsx awaits
  `loadLanguage()` (dynamic import, one chunk per language; vite build target es2022 for the top-level await) BEFORE
  importing the app, so module-level labels (format.ts, tabOrder.ts, GROUPS…) are translated. Language in localStorage
  `taxi.lang` (+ token claim fallback), header `components/LanguagePicker.tsx` saves it on the account and reloads; the
  other window follows via the storage event. `api/client.ts` sends Accept-Language. Data (zone/stand/category names)
  is not translated; category TYPE names and ride sources are (t(type)). German is the longest: check the no-scroll
  order form in German. New UI text: wrap in t() and add it to all three dictionaries.
- Live push (SignalR): `Hubs/DispatchHub.cs` at `/api/hubs/dispatch` (under /api so the Vite proxy covers it, `ws: true`;
  token via `?access_token=` in `OnMessageReceived`), groups `user:{id}`. `Services/DispatchNotifier.cs` (singleton, a failed
  push only logs): `rideChanged` after every ride save in RidesController, `unitsChanged` after each feed poll,
  `incomingCall` / `callTaken` / `callAnswered` / `callEnded`. Front end `api/live.ts` (one connection per window,
  invalidates `["rides"]`, `["nearest"]`, `["units"]`); polling stays as fallback: 5 s while down, 30 s while live
  (`usePollMs` in hooks.ts); "Live / Polling" dot in the Header. `wwwroot/map.html` still polls.
- Phone system: `users.extension` (unique, admin Users form). `POST calls/incoming {phone, extensions[]}` pops up on the
  users with those extensions (none / unknown → everyone); `POST calls/{id}/ringing {extensions}`, `POST calls/{id}/answered
  {extension}` (PhoneSystem key; sets answered_by from the extension, pushes `callAnswered` → that call center opens the
  order form prefilled, `OrderForm` prop `call`, ride saved with `callId`). `components/IncomingCalls.tsx` = ringing cards
  (click = `/answer` + open); an order being typed is never replaced. Bridge `src/TaxiDispatch.PbxBridge` (worker, hand-written
  AMI client, `CallTracker` groups by Linkedid: Newchannel in `Ami:InboundContexts` → debounce → incoming, DialBegin →
  ringing, BridgeEnter / AgentConnect → answered, Hangup of the caller → end). docker-compose service `pbx-bridge` under
  `profiles: [pbx]`; setup in `docs/asterisk.md`. `dotnet sln add` drops the esproj's Type GUID: edit the slnx by hand.
- Mobile app customers (user's choices: basic columns, linked to phone_numbers + optional client, favourite addresses;
  table + admin screen now, the app's own sign-up / login / order API later): `mobile_users` (`Entities/MobileUser.cs`, `AddMobileUsers`:
  phone E.164 unique = login, name, surname, email unique (lower case), password_hash (PasswordHasher, DTO hasPassword),
  phone_verified_at, blocked, active (deactivate, never delete), last_login_at, phone_number_id (SET NULL; saving links /
  creates the phone_numbers row so callers and app users are one customer), client_id (SET NULL), created_at, updated_at)
  + `mobile_user_addresses` (label, address, lat, lng, cascade). `Controllers/MobileUsersController.cs` `/api/mobile-users`
  (+ `/{id}/addresses`, `/{id}/deactivate|activate`): read any staff, write Supervisor. Admin Customers → "App users"
  (`admin/sections/MobileUsers.tsx`; addresses with `AddressInput`, whose 📍 is now optional).
- Invoices (user's choices: numbered invoice per completed ride, buttons for staff (Ride search, call center) and external
  partners, VAT included in the ride price, issuer data in admin): `invoices` (`Entities/Invoice.cs`, `AddInvoices`; number =
  prefix + local year + "-" + 5-digit seq, unique (year, seq) and ride_id (no FK: rides get archived); `data` jsonb =
  issuer + customer + ride frozen at issue; net + vat = gross) + one-row `invoice_settings` (issuer, IBAN, footer text,
  VatPercent 9.5, NumberPrefix, DueDays 15, logo bytea). `Services/Invoicing/InvoiceService` (issue once, advisory lock
  numbering, live or archived ride, completed with a final price only; VAT = taxable company's DefaultTaxRate else
  settings; due date for DelayedPayment companies else "Paid (payment type)"), `InvoicePdf` (MigraDoc 6.2, MIT; labels via
  Messages catalog; fonts `InvoiceFonts` = DejaVu Sans from fonts-dejavu-core in the Docker image / Arial on Windows; bad
  logo → printed without). `InvoicesController`: POST/GET `/api/invoices/ride/{rideId}`, GET `{id}/pdf` (any staff),
  `settings` (+ `/logo` PNG/JPEG ≤ 500 KB; read Supervisor, write Admin); partner POST `rides/{id}/invoice`, GET
  `invoices/{id}/pdf` (own company). PDFsharp pulls System.Security.Cryptography.Pkcs 8.0.1 (vulnerable) → pinned 10.0.16; Microsoft.Bcl.Cryptography pinned 10.0.16 (10.0.2 has a DoS advisory).
  Front end `components/InvoiceButton.tsx` (issue + download) in Ride search (completed), call center `Gone` panel (ride
  just completed), partner ride card + Invoices tab lines; admin Settings → "Invoices" (`admin/sections/InvoiceSettings.tsx`).
  No FURS fiscal verification (ZOI / EOR) yet.
- Ride-end email to the company (user's choices: recipient = `companies.email` only, content = summary + map of the
  driven route + invoice PDF, SMTP, language per ride): `rides.mail_language` (en / sl / de / sr, NULL = sl; check
  constraint; `RideEmails` migration; copied to `ride_history.mail_language`, `HistoryMailLanguage`); outbox `ride_emails`
  (`Entities/RideEmail.cs`: ride_id no FK, to_address, language, status pending / sent / failed, attempts,
  next_attempt_at, last_error, invoice_id, created_by_id NULL = automatic). `Complete` calls `RideEmailService.QueueAsync`
  (setting on + company has an email) in the same SaveChanges. `Services/Mail/`: `SmtpSender` (MailKit 4.18; config
  `Smtp:Host/Port/User/Password/From/FromName/Security`, empty Host = off; From name / Reply-To = invoice settings issuer
  + email), `RideEmailService` (live or archived ride; issues the invoice via `InvoiceService.IssueAsync` (user = the
  sender, else first active admin) and attaches `Rechnung-/Račun-<number>.pdf`; retries after 1 / 5 / 15 / 60 min, failed
  after 5; `PermanentMailException` (bad address) fails at once; map or invoice problems never stop the mail),
  `RideEmailWorker` (every 15 s; `RideEmail:Worker` false in tests), `RouteMap` (SkiaSharp 3.119 +
  NativeAssets.Linux.NoDependencies; OSM tiles from `Map:TileUrl`, in-memory cache, User-Agent; car track = unit_positions
  of vehicle_number between picked_up_at and completed_at ± 30 s, else the OSRM route through the stops drawn dashed
  ("Planned route"); labels in DejaVu Sans Bold via `InvoiceFonts.BoldFile`), `RideEmailTemplate` (inline-styled HTML +
  text, labels via the Messages catalog, map as cid:route). API: `GET /api/rides/{id}/emails`, `POST /api/rides/{id}/email`
  (any staff, also archived ids; 400 not a completed company ride / no company email, 409 SMTP off),
  `GET/PUT /api/settings/ride-email` (`RideEmailEnabled`, default on; `RideEmailLanguage` = language when the order chose none, default sl (user's choice), admin "Default email language", preselected in the order / partner forms via `useRideEmailSetting` / `PartnerMe.MailLanguage`; NULL rides.mail_language = that setting at queue time). Front end: order form "Email" SL/EN/DE/SR drop-down
  in the tariff / payment row only when the company has an email (`.mail-language`), partner form the same
  (`PartnerMe.companyHasEmail`), `components/RideEmail.tsx` (`RideEmailLine`: status + Send again) in the call center
  `Gone` panel and the Ride search window (`hasCompany`), admin System settings "Ride email to the company".
  Docker: `mailpit` service (UI http://localhost:8025, SMTP 1025) catches every mail; `SMTP_*` env vars override.
  Tests: `FakeSmtp` replaces ISmtpSender in ApiFactory (`api.Smtp.To(address)`, `FailFor`), `Map:TileUrl` empty.
  Mail server in admin System settings (user's request; storage / priority = Claude's defaults): one-row `mail_settings`
  (host, port, security auto / none / start_tls / ssl_on_connect, user_name, password, from_address; `MailSettings`
  migration + `mail_settings_audit` via audit_row('', '!password')). Password encrypted with ASP.NET Data Protection,
  keys in `data_protection_keys` (TaxiDbContext = IDataProtectionKeyContext; keys themselves unencrypted there).
  `Services/Mail/MailSettingsStore` (singleton, cached, `Invalidate()` on save) = this row when host is set, else
  `Smtp:*`; `ISmtpSender.EnabledAsync()`. `GET/PUT /api/settings/mail` (Admin; password null = unchanged, "" = removed,
  never returned: hasPassword, source settings / server), `POST /api/settings/mail/test {to}` → {ok, error}. UI
  `MailServerForm` in admin Settings (admins only).
  SendGrid (user's choice: Web API, not the SMTP relay; Gmail SMTP was dropped): `mail_settings.provider` smtp / sendgrid
  + `api_key` (encrypted like the password, `!api_key` in the audit trigger; migration `MailSendGrid`). `SmtpSender`
  (name kept) routes to `SendGridClient` (POST /v3/mail/send, named HttpClient "SendGrid", `SendGrid:BaseUrl` default
  https://api.sendgrid.com, EU accounts api.eu.sendgrid.com; 400 / 413 = PermanentMailException, 401 / 403 / 429 / 5xx
  retried; map inline cid:route, PDF attachment). PUT `/api/settings/mail` takes `provider`, `apiKey` (null = unchanged,
  "" = removed), SendGrid needs fromAddress ("Enter the sender address"); DTO `provider`, `hasApiKey`. Form "Service"
  drop-down. Dev DB: provider sendgrid, sender = the Single Sender verified in SendGrid; the
  user pastes the API key in the form.
  Receipt layout (user's picks after comparing with Uber / Bolt; driver card NOT picked): `RideEmailTemplate` = logo
  (invoice_settings.logo as cid:logo) → greeting + big total + date → map → timeline A time pickup / stops / B time
  destination + "km · min" → rating stars → Ride details → fare block (full price, discount, net, VAT, Total, Paid: x,
  invoice attached) → buttons Lost something? / Help with this ride (mailto issuer email + ride no.) / Book a taxi (tel)
  → legal footer (tax number, VAT ID, registration number). Subject "Your ride on {day} at {time} – {price}" (company
  mail: "Ride #{id} on …"), hidden preheader (from → to). `Infrastructure/TextCase.Nice` = all-capitals text → title
  case (addresses, names; plates untouched).
  Ride rating (user's choices: stars + comment, driver average, dashboard, alert on 1–2 stars): `ride_ratings`
  (`Entities/RideRating.cs`, migration `RideRatings`; Claude's columns: ride_id no FK, ride_email_id unique SET NULL =
  one per mail, driver_id SET NULL, stars 1–5, comment ≤ 1000, created_at, updated_at). `Services/RideRatings.cs`:
  link `{App:PublicUrl}/rate?t=&stars=&lang=` (empty App:PublicUrl = no stars in the mail; docker-compose
  http://localhost:8080, tests http://rate.test), token = time-limited Data Protection over the ride_emails id, 7 days.
  `/rate` → `wwwroot/rate.html` (anonymous, own sl/en/de/sr texts; stars preselected, saves only on Send because mail
  scanners open links). `RatingsController`: anonymous `GET /api/ratings/form?t=` / `POST /api/ratings {t, stars,
  comment}` (410 "This rating link is no longer valid") / `GET logo`; Supervisor `GET driver/{id}` (average, count,
  latest 10) and `GET stats?from&to` (local days; byStars, low = 1–2 stars). Push `rideRated` (new or turned low) →
  `components/RatingAlerts.tsx` warning toast for supervisors in the call center; admin `admin/DriverRatings.tsx` in
  Drivers; Dashboard card "Customer ratings".
  App users get it too (user's choices: same mail incl. invoice, company + app user = both, link found from the phone):
  `rides.mobile_user_id` (SET NULL, `RideMobileUser`; `ride_history.mobile_user_id`, `HistoryMobileUser`) set in
  `RideEditor` from `RideRequest.MobileUserId` (active + unblocked, else 400 "App user not found") or, on create / phone
  change, the active unblocked app user with the ride's phone_number_id, else passenger phone. `ride_emails.mobile_user_id`
  marks the app-user row (`RideEmailDto.Recipient` Company / AppUser); `QueueAsync` adds one row per recipient (same address
  = one); `POST /api/rides/{id}/email?to=company|appUser`; intro "Your ride has been completed."; `CallerInfo.AppUserHasEmail`
  shows the order form's email language; `RideEmailLine company appUser` = one line per recipient; "App user" fact.
- Chat bots (user's choices: Telegram, WhatsApp, Viber now, Signal later (no official bot API, only signal-cli);
  flow = phone → pickup → optional destination with info price → Order taxi / Change / Cancel; immediate rides only, no
  pre-booking; updates: car assigned, arrived, picked up, finished + rating, Cancel button; customer known by phone):
  migration `ChatBots`: `RideSource` + telegram / whatsapp / viber / signal; `chat_bots` (PK channel, enabled, token +
  app_secret encrypted with Data Protection "TaxiDispatch.ChatBots", webhook_secret, phone_number_id (WhatsApp), bot_name,
  last_error; rows seeded for the 3 channels; not audited); `chat_sessions` (channel + chat_id unique, phone, phone_number_id
  SET NULL, language, state need_phone / need_pickup / pick_pickup / need_destination / pick_destination / confirm / ride /
  rate_comment, draft jsonb = `ChatDraft`, ride_id SET NULL, last_status_sent, arrived_sent_at); `ride_ratings.chat_session_id`
  (unique with ride_id). `Services/Bots/`: `TelegramChannel` / `WhatsAppChannel` / `ViberChannel` (`IChatChannel`, named
  HttpClients, base URLs `Bots:TelegramUrl|WhatsAppUrl|ViberUrl`), `ChatBotEngine` (conversation; phone → phone_numbers
  row like a call (created_by NULL), blocked = client blocked or blocked app user; last 3 pickups as buttons; typed address
  = `GeoController.SearchPlacesAsync` (3 matches + "None of these"), `Short()` makes Nominatim names "street no, town";
  ride via `RideEditor.ApplyAsync` (created_by = first active admin, note "Ordered via X", mail_language = chat language)),
  `ChatRideWatcher` (every 5 s, `Bots:Watcher` false in tests: compares ride status with last_status_sent; assigning =
  still looking; arrived = feed position ≤ 100 m), `TelegramPoller` (getUpdates when App:PublicUrl is not https;
  `Bots:TelegramPolling` false in tests), `BotTexts` (own en/sl/de/sr catalog, prices in €). `RideCancel` = shared cancel
  rule (RidesController + chat). `RideRatings.SaveChatAsync`. `BotsController`: anonymous webhooks
  `POST /api/bots/telegram/{secret}` (+ X-Telegram-Bot-Api-Secret-Token), `GET/POST /api/bots/whatsapp` (verify token =
  webhook_secret, X-Hub-Signature-256 with the app secret), `POST /api/bots/viber/{secret}` (X-Viber-Content-Signature with
  the token; conversation_started answered in the body); Admin `GET /api/settings/bots`, `PUT /{channel}` (token / appSecret
  null = unchanged, "" = removed), `POST /{channel}/connect` (setWebhook / set_webhook, WhatsApp checks the number).
  UI: admin System settings "Chat bots" (`admin/ChatBots.tsx`), board chip `.chip.chat`, `sourceLabel` / `CHAT_SOURCES`
  (format.ts) in ride details + ride search, dashboard channel names. Tests: `FakeChat` handler in ApiFactory, `ChatBotTests`.
  WhatsApp / Viber need a public HTTPS App:PublicUrl + Meta Business / Viber commercial accounts (not tested live yet).
  Tested live on Telegram (@JustPokiBot, polling). Bot HttpClients have `RemoveAllLoggers()` (Telegram's token is in
  the URL); the poller logs one line per update (type only).
  "Where is my car" (user's request): the car-assigned message (and the status reply while assigned / picked up) adds
  "See where your car is: {App:PublicUrl}/track?t=&lang=" (`Services/Bots/RideTracking.cs`, Data Protection token over
  the ride id, 12 h). `/track` → `wwwroot/track.html` (anonymous, Leaflet, own sl/en/de/sr texts, refresh 15 s), data
  `GET /api/track?t=` (`TrackController`, 410 = bad / expired): stage Searching / Coming / Arrived (≤ 100 m) /
  OnBoard / Finished / Cancelled, car (plate, make, model, colour, driver first name, feed position; only while
  Coming / OnBoard), legs with OSRM line + minutes: if the car has another picked_up ride with a destination →
  leg Other (amber, to that destination, shown as a plain dot without address) then Pickup (blue); on board →
  Destination (green); routing down = straight dashed line without a time. Header text "arrives in n min (at hh:mm)".
- Driver messages (user's choices: our own driver API (driver app later), one driver at a time, messages panel, send
  from the map car popup / ride details, predefined messages for dispatcher AND driver; no read receipts in the UI):
  `driver_messages` (`Entities/DriverMessage.cs`, migration `DriverMessages`: driver_id cascade, direction
  to_driver / from_driver, text ≤ 500, sent_by_id (dispatcher), read_at + read_by_id (dispatcher who read a driver's
  message; any dispatcher opening the conversation marks it read), ride_id SET NULL) + `canned_messages` (audience
  dispatcher / driver, text, position). Staff `Controllers/MessagesController.cs` `/api/messages`: `conversations`,
  `unread`, `driver/{id}` (thread, `before`/`limit`), POST `driver/{id}` {text, rideId}, POST `driver/{id}/read`,
  `canned/{dispatcher|driver}` (read any staff, PUT Admin = replace the list). Driver app
  `Controllers/DriverAppController.cs` `/api/driver`: anonymous `login` {phone, password} (driver's password from
  admin Drivers; 5 wrong → 15 min lock in `drivers.failed_logins / locked_until`, ignored by the drivers audit trigger,
  a new password unlocks) → JWT role `Driver` (`Roles.Driver`, not a DB role, "sub" = DRIVER id, `Jwt:DriverHours` 14,
  no refresh cookie; `OnTokenValidated` checks drivers.active; `AuditUserInterceptor` records driver requests as
  System), `me`, `messages?after=`, POST `messages`, POST `messages/read {upToId}`, `canned` (driver list). Push:
  `messagesChanged(driverId, message|null)` to staff, `DriverHub` `/api/hubs/driver` event `message` (group driver:{id}).
  Front end `components/Messages.tsx`: `MessagesButton` in the Header (both windows; unread badge, toast for a driver
  message unless its conversation is open) → portal Dialog (conversation list + "Find a driver…", thread, predefined
  buttons fill the box, Enter sends); `openMessages({driverId, rideId})` from `UnitPopup` (✉ per driver) and RideDetails
  (✉ Message next to the car). Admin System settings: "Predefined messages – dispatcher / – driver" (one per line).
  Message to many drivers (user's request: all drivers or only working ones; any staff): `message_broadcasts`
  (audience all / working, text, sent_by_id, recipients; migration `MessageBroadcasts`) + one driver_messages copy
  per driver (`broadcast_id`, cascade; left out of `conversations`). `GET /api/messages/broadcasts` (with read
  count), `GET broadcasts/recipients` ({all, working|null, feedOk}), POST `broadcasts {text, audience}` (audience
  required). Working = drivers of the cars online in the live feed (status ≥ 0) via `UnitMatcher` (driver on the
  car's ride, else its default drivers); feed down → 409. UI: "📢 Message to many drivers" at the top of the
  conversation list → `BroadcastView` (Working / All radio with counts, "Send to n drivers").
- Driver shifts + current unit state (user's choice: tables only for now, columns as Claude proposed; the driver app's
  car login fills them; `UnitMatcher` prefers the logged-in driver):
  `Entities/DriverShift.cs`, migration `DriverShiftsAndUnitStates`. `driver_shifts` (id, driver_id, vehicle_id
  (both RESTRICT), device_id, started_at, ended_at (NULL = running), end_reason logout / timeout / admin, set iff
  ended_at; partial unique `uq_driver_shifts_running_driver` / `_vehicle` = one running shift per driver and per
  car). `unit_states` (PK vehicle_id cascade, shift_id / driver_id / ride_id SET NULL, device_id, lat, lng (both or
  none), heading, status = feed values, position_at, updated_at, position bool (default false), taximeter smallint,
  last_task timestamptz (user's columns, `UnitStateTaximeter`); driver_id unique when set). No API / UI yet;
  `ShiftTests` check the rules. Car positions still come from the NetCab feed (in memory + unit_positions).
  Shift totals (user's list, migration `ShiftTotals`, NULL while running): rides_offered (rides_audit: status
  assigning with his driver_id), rides_accepted (became assigned with him), rides_completed, street_pickups (his rides
  with the new `RideSource.Street`, created in the shift), pause_seconds (running total, NOT NULL 0; Pause button in
  the driver app = user's choice, not built yet), earned (sum of completed final prices) / cash / card / invoice
  (payment type code CASH / CARD / INV). `Services/ShiftService.cs`: `StartAsync` (same driver + car = keeps the
  shift; otherwise the car's and the driver's running shifts end with the new reason `takeover` = user's choice, then
  unit_states row upserted), `EndAsync` (fills totals, clears the car's driver), `EndSilentAsync` + `ShiftTimeoutService`
  (every minute; app silent > app_settings `ShiftTimeoutMinutes` (default 30, `GET/PUT /api/settings/shifts`, admin
  System settings "Driver shifts") → reason timeout at the last seen time = unit_states.updated_at; tests set
  `Shifts:TimeoutCheck` false).
  Pause (user's choice: `driver_shifts.pause_started_at`, migration `ShiftPause`; check: none on an ended shift):
  driver API `GET /api/driver/shift` (204 = no car login), `POST pause` (again while paused = unchanged), `POST resume`
  (adds the pause to pause_seconds); 409 "No running shift" without a shift; ending a shift closes a running pause.
  Car login: `POST /api/driver/shift/start {vehicle (car number or registration), deviceId}` (active, unblocked car;
  takeover rules of StartAsync), `POST shift/end` (reason logout; answer = DriverShiftDto with the totals), `POST
  heartbeat {lat, lng, heading, taximeter}` (every few s: fills unit_states, position = sent a point, keeps the shift
  alive; 409 without a shift). Start / end push `unitsChanged`. Dispatcher's "End shift": `GET /api/units` has `shift` per car (running
  shift: id, driver, startedAt, pauseStartedAt); car popup `ShiftLine` in DispatchMap ("On shift: … since …", pause
  chip, End shift with a confirm) → `POST /api/shifts/{id}/end` (`ShiftsController`, any staff; reason admin, 409 if
  ended) → driver hub `shiftEnded(shiftId)` + `unitsChanged`.
  `UnitMatcher` drivers of a car = the logged-in driver (running shift) first, then the ride's driver, then the
  default drivers (guess) → map, nearest cars, car suggestion, partner map and "working drivers" use the real driver.
- Ride offers / driver accept + decline (user's choices: timeout setting, decline = back to Ordered + alert, offer log
  table; the later driver app also does Arrived / Start / End, see "Driver app"): `ride_offers` (`Entities/RideOffer.cs`,
  migration `RideOffers`: ride_id (no FK, kept after archiving), driver_id RESTRICT, vehicle_id SET NULL, offered_at,
  answered_at, answer accepted / declined / timeout / withdrawn (NULL = waiting; both set together), partial unique
  `uq_ride_offers_waiting` = one waiting offer per ride). `Services/RideOfferService.cs`: Assign closes the old offer
  (withdrawn) and opens a new one in a transaction; unassign / cancel (staff + partner) = withdrawn; Confirm / pickup /
  no-show from assigning = accepted; `BackToOrdered(r)` shared. Driver API `GET /api/driver/offers` (waiting, with
  `expiresAt`), `POST offers/{id}/accept` (→ assigned) / `decline` (→ Ordered); 404 not his, 409 "This offer is no
  longer open". Timeout (Claude's rule, told to the user): only for drivers with a running shift (radio
  drivers keep waiting for "Driver confirmed"); app_settings `RideOfferTimeoutSeconds` (default 30, 0 = off, 10–600,
  `GET/PUT /api/settings/offers`, admin System settings "Ride offers"); `RideOfferTimeoutService` every 5 s
  (`RideOffers:TimeoutCheck` false in tests → `ExpireAsync(at)`). Push: driver hub `offer(DriverOfferDto)` /
  `offerClosed(offerId, rideId, answer)`; dispatch hub `rideOfferAnswered {rideId, driverId, driver, answer}` (not for
  withdrawn). `RideDto.DeclinedOffer` (Ordered rides whose last offer was declined / timed out) → red board chip +
  "Last offer" in ride details; `components/OfferAlerts.tsx` = warning toast in the call center; `GET /api/rides/{id}/offers`.
  Shift totals still count offered / accepted from rides_audit (unchanged).
- Driver app (user's choices: React Native / Expo, the driver moves the ride on in the app (Arrived → Start → End;
  dispatchers can still do every step for radio drivers), driver types the taximeter price at End (info price = hint),
  scope = online + offers + ride flow, street pickup, messages, earnings + history; reference Uber / Bolt / DiDi):
  `Services/RideSteps.cs` (scoped; Arrived / Pickup / Complete / NoShow shared by RidesController + driver API, returns
  null or an error title → 409). `rides.arrived_at` (`RideArrived`, `chk_rides_arrived` = not while ordered / assigning;
  cleared by Assign + `BackToOrdered`; `ride_history.arrived_at` `HistoryArrived`): board chip "At pickup", ride details
  fact, chat bot "taxi is here" + track page Arrived use it (else the 100 m rule). No-show from the app only 5 min after
  Arrived (`RideSteps.NoShowWait`). `Controllers/DriverRidesController.cs` (`/api/driver`, Driver policy, only his rides,
  404 otherwise): `rides/current`, `rides/{id}`, POST `rides/{id}/arrived|start|finish {finalPrice}|no-show`, POST
  `rides/street` (needs a running shift, no other picked_up ride; position from the body or unit_states, pickup =
  reverse geocode else "lat, lng"; source Street, CASH, created_by = first admin, status picked_up), `earnings?from&to`
  + `rides?from&to` (local days, main + history DB), `rating`, `stand` (204 = not in a queue), `route?points=lat,lng;…`
  (2–6 points, OSRM with the line; 503 when routing is off). `POST rides/{id}/destination` (picked_up only; app "+ Add destination" via `GET places?q=`), `finish {finalPrice, paymentTypeId?}` (driver confirms Cash / Card from `GET payment-types` = payment_types.user; locked for DelayedPayment companies), `GET stands` (every stand + its queue: car, driver name / number, waiting min, `mine`; no phones) + `GET zones` (`ZoneQueue` = StandQueue over zone polygons, updated by the poller; user's choices: arrival order, stand cars count too and carry `stand`) → app screen `stands` with a Stands | Zones switch (🅿 button on home, stand chip, menu; tap = queue). Each item has `center` (middle of the polygon, `Polygons.Center`); the screen shows the air distance and a "Nearest first" checkbox (user's request; kept while the app runs) sorts by it (`byDistance` / `airKm` / `kmText` in format.ts). Admin page "Driver app" (`admin/sections/DriverApp.tsx`, Settings group; user's request = the place for driver application settings): switches `DriverAppShowStands` / `DriverAppShowZones` (app_settings "true"/"false", missing = on; `GET/PUT /api/settings/driver-app`, read staff / write Admin; `DriverAppSettings.LoadAsync`), driver API `GET /api/driver/settings` (app `useAppSettings`, every 60 s; hides menu entries / 🅿 button / tabs), `stands` / `zones` answer 403 when off. Zones list content (user's choice: two switches): `DriverAppZoneFreeCars` (default on = free cars in line) / `DriverAppZoneBusyCars` (default off = cars with feed status 2 to the customer / 3 customer in the car, located by their position, listed after the free cars without a number; `DriverStandQueueDto.Busy`, app amber count bubble). The ride offer + shift timeouts and the driver's predefined messages moved there from System settings. Heat map of busy areas (user's choices: demand vs free cars, hexagons, admin switch `DriverAppHeatMap` (default off) + driver 🔥 toggle): `Services/Units/HexGrid.cs` (pointy-top axial hexagons, 500 m across, flat projection around RefLat 46; the app's `hexCorners` in format.ts uses the same numbers) + `DemandMap` (singleton, cache `HeatMap:CacheSeconds` 120, 0 in tests): demand = pickups of rides + ride_history on the same local weekday, now −30 … +60 min, over `HeatMap:Weeks` (8) weeks ÷ weeks (cancelled count, deleted not) + 2 per order waiting now (ordered, immediate or due in 30 min); heat = demand ÷ (1 + free cars in the hexagon); shown only with ≥ 3 past orders or a waiting one; level 1 (< 1) / 2 (< 2) / 3. `GET /api/driver/heatmap` → {cellMeters, refLat, cells [{lat, lng, level}], at} (403 when off). App: 🔥 round button next to 🅿 (remembered while the app runs), hexagons in their own Leaflet pane under the route (`window.heat`), legend chip "Busy areas · updated", refetch 2 min. Admin "Driver app" page: "Heat map of busy areas" checkbox. Tests `HeatMapTests`. Dispatcher map too (user's request): `GET /api/units/heatmap` (any staff, same DemandMap, not tied to the driver app switch), "🔥 Busy areas" button in the map tools bar (`DispatchMap`, saved in localStorage `taxi.dispatch.heatMap`, legend + updated time in the button), `components/HeatLayer.tsx` (own Leaflet pane under the cars, refetch 2 min), shared math in `src/heat.ts` (`hexCorners`, tested). Test builds pre-fill the server address from app.json `expo.extra.defaultServer`. Install on a USB phone: platform-tools adb (scratchpad) `adb install -r`. Push: `DispatchNotifier.RideChanged` also sends `ride(id)` on
  the driver hub. App GPS = car position source (`Services/Units/AppUnits.cs`): unit_states fresher than 60 s with a
  running shift replace the feed unit of the same vehicle_number (or are added; status paused -1, picked_up 3, assigned 2,
  assigning 1, else 0; `Units:AppPositions`, default true, false in tests); `UnitDto.FromApp` → "Driver app" badge in the
  car popup. Tests `DriverRideTests`.
  App `src/TaxiDispatch.Driver` (Expo SDK 58, RN 0.88, React 19.3, expo-router with screens in `src/app`; not in the
  slnx / CI yet): `index` (session → login / car / home), `login` (phone + password + server address, language),
  `car` (car login = `shift/start`, asks location (background) + notification permissions), `home` (full-screen map,
  online pill = pause / resume, today's earnings chip, stand chip, ☰ with unread badge; bottom = offer card → current ride
  → Go online / offline + Street ride), `messages` (thread + predefined replies, marks read), `earnings` (today / week /
  month, bars per day, ride list, rating), `menu` (language, End shift, Log out). `src/api.ts` (fetch + expo-secure-store
  session: server, token, lang, nav app; 401 → login), `src/live.ts` (SignalR `/api/hubs/driver` → TanStack Query
  invalidation; polling fallback), `src/location.ts` (expo-location background task every 5 s with an Android
  foreground service = the heartbeat; in the background it also polls offers and shows a notification on channel
  "offers" with `assets/offer.wav`), `components/Map.tsx` (Leaflet 1.9.4 in react-native-webview, tiles from
  `/api/units/map-config`; chosen over MapLibre: no native map setup), `OfferCard` (countdown bar, looping sound +
  vibration), `RidePanel` (Navigate = Google Maps / Waze https link chosen once, Call, ✉, swipe buttons, waiting timer,
  No-show after 5 min), `FinishSheet` (price keypad). Texts `src/i18n.ts` (English keys, sl / de / sr; default sl).
  Checks: `npm run typecheck`, `npm test` (node --test: `format.test.ts` helpers + `i18n.test.ts` = same keys and every
  t("…") in the screens translated). APK without accounts: `reactnativecommunity/react-native-android` image, copy the
  project without node_modules into the container, `npm ci`, `npx expo prebuild --platform android`, `./gradlew
  assembleRelease -PreactNativeArchitectures=arm64-v8a` (release signed with the debug key; cleartext http allowed via
  expo-build-properties for LAN testing; gradle cache volume `taxi-gradle`). Not yet: real push (FCM / APNs), iPhone
  build, a release keystore, HTTPS-only server address.
- Partner roles (user's choices: per-user "may see rides", separate portal, company defaults on orders, edit only while
  Ordered): roles 4 "Internal partner" (driver firm) / 5 "External partner" (hotel…), `users.company_id` +
  `users.partner_can_see_rides` (`AddPartnerRoles`, also moves the roles identity past the seeded ids). `UsersController`
  validates: partner role ⇔ company, Internal partner → Internal company, External → External; the flag only for internal.
  `Roles.Partners` are NOT in `Roles.Staff`, so every staff endpoint stays closed to them; `Policies.AnyUser` (own account
  /api/auth/me|change-password|language, GET ride-statuses, GET settings/prebook, geo search/reverse/route),
  `Partner` / `InternalPartner` / `ExternalPartner`. `OnTokenValidated` also rejects a token whose role changed.
  `Controllers/PartnerController.cs` `/api/partner/*` reads the user's company + flag from the DB on every request:
  `me`; internal: `drivers`, `vehicles` (company's + its drivers' default vehicles; migration `VehicleCompanyFromDrivers` set vehicles.company_id from the drivers' firm where all its drivers share one — 216 cars, LJ74HIK shared by two firms left empty),
  `units` (UnitMatcher, cars whose vehicle or driver belongs to the firm; ride only when allowed); `rides` (internal =
  driver.company_id / history driver ids, 403 unless allowed, passenger phone hidden; external = company_id; `open=true`
  or from/to (default last 30 days … +60) merged with ride_history); external: `categories`, `rides/{id}`, POST `rides`
  (source Web, tariff / payment / discount from the company via `PartnerRideRequest.ToRideRequest`), PUT (Ordered only,
  else 409), `rides/{id}/cancel` (ordered / assigning / assigned), `estimate`, `statements` (last 24 months + the running one via `CompanyStatements.MonthsAsync`, one range query) / `statements/{yyyy-MM}` / `.../xlsx` = the "Invoices" tab (`partner/PartnerStatements.tsx`; user's choice: monthly statements, external partners only). Ride create / edit rules live in
  `Services/RideEditor.cs` (shared with RidesController; errors = 400 titles). Partners get no SignalR (hub = staff).
  Front end: `src/partnerRoles.ts` (`isPartner`, `PARTNER_PATH`), App sends partners to `/dispatch/partner` (and staff
  away from it), `can("staff")` = staff roles only; portal `src/partner/` (lazy): `Partner.tsx` tabs (internal: Map /
  Drivers / Vehicles / Rides; external: Rides), `PartnerRides.tsx` (open list polled 15 s + search, ride card, cancel),
  `PartnerRideForm.tsx` (AddressInput, stops, pickup time + send ahead, special requests preticked from the company,
  estimate; `RideMap` beside the fields, also in the ride card), `PartnerFleet.tsx` (map reuses `unitIcon`, fitBounds without animation). Admin Users form: company picker +
  "May see the rides of the company's drivers". Dev DB has test logins test-partner-internal (a driver firm) and
  test-partner-hotel (Hotel Union d.o.o.), inserted by hand.
- Ride status names + colours (user's list from the old system; columns exactly id, name, colour): `ride_statuses`
  (`Entities/RideStatusInfo.cs`, seeded in `AddRideStatuses`: 0 New customer FFFFFF … 8 Deleted 000000, colour = hex
  without '#', check constraint). Mapping (user's choice) `RideStatusInfo.IdFor` = front end `rideStatusId`
  (`components/StatusBadge.tsx`): Ordered 0, Assigning 1, Assigned 2, PickedUp 3, Completed 4, NoShow 5, Cancelled 6 with a
  driver (assigned_at / driver) else 7 Unprocessed, Deleted 8. Dev DB has 9 test rides "TEST status N" (inserted by hand, not a migration). The rides table keeps its enum.
  `GET /api/ride-statuses` (+ `/{id}`, any staff), `PUT /{id}` (Admin, name + colour). Names are data (not translated).
  UI: `StatusBadge` (table colour, readable text via `statusColors`) in ride details, ride search, caller line; map ride
  pins coloured by the table; `useRideStatuses` (5 min cache); admin Settings → "Ride statuses" (`admin/sections/RideStatuses.tsx`).
- Change history / shadow tables (user's choices: drivers, vehicles, rides + driver/vehicle documents; full row as jsonb;
  History list on each record, supervisors): migration `AddAuditTables` = trigger function `audit_row()` + tables
  `drivers_audit`, `vehicles_audit`, `rides_audit`, `driver_documents_audit`, `vehicle_documents_audit` (id, record_id,
  owner_id = driver/vehicle of a document, operation insert/update/delete, changed_at, changed_by_id, changed_fields text[],
  data jsonb). Rides log insert/update only (deletes = archiving). Driver `photo` / `password_hash` never copied (only listed
  in changed_fields). No-op updates skipped. Who = session setting `taxi.user_id`, set on every EF connection open by
  `Infrastructure/AuditUserInterceptor.cs` from the JWT sub ('' = phone system / background jobs → "System").
  New columns on these tables need nothing (jsonb). `Services/AuditLog.cs` diffs each version against the previous one,
  hides bookkeeping columns (created/updated *); `GET /api/audit/{drivers|vehicles|rides}/{id}` (Supervisor, newest
  first, max 500). Front end `components/AuditHistory.tsx` (collapsed "History of changes", field labels by column name)
  in admin Drivers / Vehicles, call center ride details and the Ride search window. rides_audit rows are kept after archiving.
  Migration `AuditCompaniesTariffsUsers` adds `companies_audit`, `tariffs_audit`, `users_audit` (admin Companies / Tariffs =
  supervisors, Users = Admin only, `AuditController` checks) and extends `audit_row()`: argument `'!col'` = ignored
  completely (not copied, not a change) — users ignore `failed_logins` / `locked_until`, hide `password_hash`.
  Migration `AuditPaymentTypesSettings`: `payment_types_audit` + `invoice_settings_audit` (audit_row, logo hidden);
  `company_categories_audit` (own trigger `audit_company_category()`: record_id = company_id, owner_id = category_id,
  data = category name + type, insert = added / delete = removed; shown in the company's history, kind `company_category`);
  `app_settings_audit` (own trigger: key, old_value, new_value; no line when the value stays; delete = back to the
  built-in value). `GET /api/audit/paymenttypes/{id}`, `GET /api/audit/settings` (app_settings + invoice settings,
  kind `setting` / `invoice_settings`), both Supervisor. UI: admin Payment types, System settings and Invoices pages
  (`<AuditHistory entity="settings" />`, no id). canned_messages / ride_statuses are not audited.
- Document warnings: `Services/DocumentExpiry.cs` = current document per (owner, type) (latest valid_until, active owners),
  local days (Stats:TimeZone). `GET /api/documents/expiring?days=` (any staff), setting `DocumentWarnDays` (default 30,
  `GET/PUT /api/settings/documents`, read any staff / write Admin, admin "Commission & warnings" page). Header badge
  `components/DocumentWarnings.tsx`; `Assign` also returns `expiredDocuments` (warning toast, not blocking);
  `DocumentsTable` uses the setting.
  "Hide 5 days" per row / "Hide all for 5 days" in the badge list (user's request): `POST /api/documents/snooze {items[]}`
  (any staff) → `document_snoozes` (per user, per owner + document type, keeps the document number: a renewed
  document with a new number warns again; `DocumentExpiry.SnoozeDays` = 5); `expiring` leaves out the caller's snoozed ones.
- Payment breakdown + monthly drivers (user's choices: flag + amount on the driver, commission = paid price (with VAT) × %,
  VAT rate = the invoice rule): `drivers.monthly_payment` / `monthly_fee` (fee only with the flag, 400 otherwise; admin
  Drivers form hides Commission % while ticked). `Services/RidePayment.cs` (`RidePayment.ApplyAsync`, `VatRate.ForAsync` /
  `Split`, also used by InvoiceService) fills on `Complete` (freeze) and `PUT final` (keeps the frozen %, flag, VAT rate):
  `rides.full_price` (tariff price before the discount; typed price → final / (1 − d%)), `discount_amount`, `vat_percent`,
  `vat_amount`, `net_price`, `commission_percent` (monthly = 0, else driver's, else app_settings), `commission_amount`,
  `driver_monthly_payment`; check `chk_rides_payment` (only completed / deleted). Migration `RidePaymentBreakdown` backfilled
  older completed rides (triggers off); `ride_history` got the columns (`HistoryRidePayment`, not backfilled).
  `RideDto` / `PartnerRideDto` init props (partner commission cleared for external partners in `Hide`).
- Rides list totals + export (user's choices: extend Ride search + partner Rides tab, filtered list + totals, PDF landscape;
  commission for Admin, Supervisor, driver firms only): `Services/Reports/RideReport.cs` (totals over completed rides,
  Excel ClosedXML, PDF MigraDoc with `InvoiceFonts`, max 20 000 rows → 400). `GET /api/rides/report/{totals|xlsx|pdf}`
  (same filters as GET /api/rides, `Filter()`), `/api/rides/history/report/...` (Supervisor), `/api/partner/rides/report/...`.
  Front end `components/RidePayment.tsx` (`ReportBar`, `paymentFacts`, `commissionText`) in RideSearch, RideDetails,
  PartnerRides (Internal only). Note: `GET /api/rides` still returns commission fields to dispatchers (UI hides them).
- Ride search page `/dispatch/rides` (`components/RideSearch.tsx`, lazy, all staff; Archive tab = supervisors):
  `GET /api/rides` got `search` (ILIKE via `Infrastructure/SearchText.Like`, "#id" = ride id), `paymentTypeId`, `byPickup`;
  `GET /api/rides/history` got `status`, `paymentTypeId`, `search`. `components/PageShell.tsx` = header + TopNav for pages.
- Company statements page `/dispatch/statements` (`components/Statements.tsx`, Supervisor): `Services/CompanyStatements.cs`
  = completed rides with a company in a local month (pickup else order time), rides + ride_history, amount = final_price;
  `GET /api/statements?month=yyyy-MM&delayedOnly`, `/{companyId}`, `/{companyId}/xlsx`, `/xlsx` (summary + sheet per
  company, ClosedXML 0.105). `download()` in `api/client.ts` = authenticated file download. Not invoices (user's choice).
  Write levels mirror `Policies.cs` (UI read-only otherwise). No backend changes were needed for it. Backend for it: `GET /api/rides/{id}/nearest-units`
  (free units, 15 nearest by air → `OsrmClient.TableAsync`), `POST /api/rides/estimate` (same tariff choice as create via
  `TariffAsync`), `GET /api/geo/route?shape=true`. Payment types URL is `/api/paymenttypes` (no dash).
- Zones + stands (`Entities/Zone.cs`, `Controllers/ZonesController.cs` / `StandsController.cs`; read any staff, write
  Supervisor): columns follow the old system's Metro.xlsx. Polygons = jsonb `[[lat, lon], ...]`, not closed
  (`Infrastructure/PolygonColumn.cs`: `HasPolygon()` converter, `Polygons.Clean` (≥ 3 corners, drops repeats / closing
  corner, 7 decimals), `Center`, `Contains` = point-in-polygon in C#, no PostGIS). Zone: title, autodispatch distance (m),
  driver pickup max minutes, `backup_zone_1..5_id` (API takes `backupZoneIds[]`, SET NULL on delete), order_value,
  lat/lon_center (average of corners, set on save); `id_internal_department` left out (no departments). Stand: title,
  backup_stand_id, order_value, `location_polygon` (car inside = registered to the stand), `address_polygon` (pickups that
  belong to it). `GET /api/zones/locate?lat&lon` → zone + stand (by address polygon). Migration `AddZonesAndStands` seeds
  the 38 zones / 10 stands from Metro.xlsx (`*.Seed.cs`, ids kept, identity moved past them).
  Admin "Map areas" group (`admin/sections/Zones.tsx`, `Stands.tsx`) on `admin/PolygonEditor.tsx` (own editor, no draw
  plugin: click to add corners, click first corner / Finish to close, drag corners, click mid-points to add, right-click
  to remove, Redraw, Undo; other areas drawn dashed; `AreasOverview` when nothing is selected).
  `Services/MapAreas.cs` (singleton) = zones + stands in memory, `Invalidate()` after every zone/stand write;
  `/api/zones/locate` uses it. Rides: `rides.zone_id` / `stand_id` (SET NULL) set in RidesController whenever the pickup
  is (re)located (stand = address polygon); no backfill of older rides. `RideDto` has `zoneId, zone, standId, stand`;
  `ride_history` got `zone_id, zone_name, stand_id, stand_name` (`HistoryZones`, plain AddColumn on the parent works).
  `RideRequest.StandId`: null = stand from the pickup (re-checked when the pickup changes), 0 = no stand, id = that
  stand (400 if unknown); `RideRequest.ZoneId` works the same way for the zone.
  UI: zone chip on board cards (+ in the board search), Zone fact in ride details, zone in ride search. Order form:
  `AreaFields` (`components/PickupArea.tsx`) = Stand + Zone drop-downs side by side under the pickup (zones from
  `useZoneList`), each filled from `useLocate` whenever the pickup point changes until the dispatcher picks one ("use the
  address" resets both); editing keeps the ride's values until the pickup moves; sends the shown id (0 = none) or null when
  nothing was found yet (API decides after geocoding).
  Stand queues: `Services/Units/StandQueue.cs` (singleton, in memory, updated by `UnitPollingService` after each poll):
  free feed unit (status 0) inside a stand's location polygon joins FIFO by arrival; leaving / not free keeps the place
  for 30 s (`Grace`), then it drops; moving to another stand = back of that line; restart = re-join in feed order.
  `GET /api/stands/queues` (any staff) = every stand + cars (skips cars on a ride / blocked vehicle; cars whose title
  matches no vehicle are listed as unknown). Front end `useStandQueues` (key `["units","stand-queues"]` → refreshed by
  the `unitsChanged` push), `components/StandStrip.tsx` (call center row under the header, click = queue list),
  Call center strips (user's choices): `components/StandStrip.tsx` `AreaStrips` = Stands strip + Zones strip (`GET
  /api/zones/queues` = `ZoneQueue` via `StandsController.ListAsync`, free cars per zone, `useZoneQueues`), each at most 2
  lines of chips (`.area-chips` max-height, scrolls) with a search box (`areaMatches` in standLabels.ts, case / accent
  free, tested); admin switches app_settings `CallCenterShowStands` / `CallCenterShowZones` (missing = on;
  `GET/PUT /api/settings/call-center`, read staff / write Admin; System settings "Call center").
  Plus each dispatcher's own "Stands" / "Zones" checkboxes in the call center header (`AreaStripToggles`, only for
  strips the admin allows; localStorage `taxi.dispatch.hideStands` / `hideZones`).
  `components/StandLayer.tsx` (map window: purple stand outlines with "NAME · n" labels, click = queue popup; not
  clickable while picking). Labels by view (`src/standLabels.ts`, tested): ≤ 30 stands in view = all labelled, else only
  those with cars (if ≤ 30), else none (Vienna has 372 stands).
  Car suggestion (`Services/Units/CarSuggester.cs`, scoped): free car with an unblocked vehicle, a driver, no ride and ALL
  requests, in this order: 1. first such car in the pickup stand's queue (`QueuePosition` = its place), 2. backup stand
  chain, 3. fastest in the pickup zone, 4. backup zones 1–5 in order — zone steps only within the PICKUP zone's limits
  (distance ≤ autodispatch_distance_limit m, ETA ≤ driver_pickup_maximum_minutes; minutes only checked when OSRM routes),
  5. nearest anywhere (no limits), else None. `MapAreas.Snapshot` carries `Rules` (limits + backups) and `BackupStand`.
  `NearestUnitFinder` split into `FreeCarsAsync` / `RankAsync` / `ToDto` for it. `GET /api/units/suggest?lat&lng&standId&zoneId&categoryIds`
  (null = from polygons, 0 = none) for the order form (★ line + ★ car first in the list/map, `useSuggestionForPoint`),
  `GET /api/rides/{id}/suggestion` (Ordered only; ride's stand/zone/requests) for ride details (★ Suggested row first,
  `useRideSuggestion`). Reason text `suggestionReason` (format.ts). Cars whose feed title matches no vehicle never qualify.

- Installation data (user's choice: one shared code base for both repos, the data per installation): Metro's data is no
  longer in the migrations (AddZonesAndStands, SeedCategories, Import*, Link*, VehicleCompanyFromDrivers are empty now)
  but in `src/TaxiDispatch.Api/SeedData/metro/*.sql` (README there), loaded by `Services/SeedData.cs` at startup
  (after the migrations) for `Seed:Dataset` (docker compose `SEED_DATASET` from the local `.env` (gitignored; this
  machine: metro + the feed URL `UNITS_FEED_URL`), default none), once per file, recorded in `seed_files` (migration `SeedFiles`, raw SQL, no entity; it marks all metro files as
  loaded in databases that already had zones / places). `-- needs-user` files wait until a user exists (new install:
  first admin, then restart). Tests: their own made-up data set `tests/TaxiDispatch.Api.Tests/SeedData/test` (3 zones,
  3 stands; ids 38 / 8 = airport). New company = new folder + `SEED_DATASET`; `Units:FeedUrl` is empty in appsettings.
  schema.sql no longer has data.
  NoviApp repo (user's request: no Metro data there): `origin` pushes only to JustPoki/TaxiDispatch; `bash
  tools/push-novi.sh` pushes a filtered copy of main to novi-app-dev/NoviApp (history rewritten the same way every run,
  so it stays a fast-forward): without SeedData/metro, Metro's data in the old *.Seed.cs / schema.sql versions,
  driver names and the feed URL. After a commit: `git push origin main` then `bash tools/push-novi.sh`.
  Novi = Vienna (user's choice: its data only in NoviApp): `SeedData/novi/` is gitignored here, built by
  `python tools/novi-seed.py <kassa-at-map-tables.sql>` (Downloads; districts → zones, taxi stands → stands with a 12 m
  strip + 150 m circle, Vienna addresses → 150 681 POIs; CC BY 4.0 credit via `Map:Attribution`); `tools/novi-filter.py`
  adds the local folder to every commit whose `.gitignore` has the marker line (and drops that line in NoviApp), so a
  change of the Novi files needs `push-novi.sh --force`. Per-installation settings (compose / .env): `MAP_NAME`
  (Geofabrik europe/<name>, default slovenia) + `OSRM_VOLUME` / `NOMINATIM_VOLUME`, `NOMINATIM_COUNTRIES`
  (`Nominatim:CountryCodes`, default si), `PHONE_COUNTRY_CODE`, `TIME_ZONE`, `MAP_ATTRIBUTION`, `MAP_CENTER` (`Map:Center` "lat,lng" in
  `/api/units/map-config` → every empty map opens there: web `components/MapStart.tsx`, map.html, driver app; default
  Ljubljana); Novi's values in SeedData/README.
- Colour themes + logo (user's choices: each user picks a theme, admin sets the installation default; themes Light /
  Dark / Taxi yellow / High contrast; built-in logo that the admin can replace; dispatcher screens, partner portal,
  driver app and the customer pages): `users.theme` (NULL = default, `chk_users_theme`) + app_settings `DefaultTheme`
  + one-row `branding` (logo bytea, logo_type, updated_by/at; migration `ThemesAndLogo`), names in
  `Infrastructure/Themes.cs`. API: anonymous `GET /api/branding` {defaultTheme, themes, hasLogo, logoVersion} and
  `GET /api/branding/logo` (own logo, else `wwwroot/logo.svg`); Admin `PUT /api/branding/theme`, `PUT|DELETE
  /api/branding/logo` (PNG / JPEG / WebP ≤ 500 KB); own `PUT /api/auth/theme {theme|null}`; `UserDto.Theme` (login /
  refresh apply it); `GET /api/driver/settings` has `theme` (default). Web: CSS variables in styles.css with
  `:root[data-theme=dark|taxi|contrast]` blocks (new colours = a variable, never a hard-coded tint), `src/theme.ts`
  (`initTheme` in main.tsx, localStorage taxi.theme / taxi.theme.default, `effectiveTheme`, tested),
  `components/Brand.tsx` (logo + title in every header), `ThemePicker` next to the language picker, admin Settings →
  "Appearance" (`admin/sections/Appearance.tsx`: theme cards, logo upload / built-in). Customer pages `rate.html` /
  `track.html`: `wwwroot/branding.js` sets the default theme (`--page-*` variables); the invoice logo wins, else the
  branding logo + issuer name. Driver app: `PALETTES` + mutable `colours` + `setPalette` in `components/ui.tsx`
  (`surface` for sheets / cards, `onPrimary` for text on the primary colour, `textOn()`; `styles` rebuilt), themed
  `Text` from ui.tsx (RN default text is black), `src/theme.ts` (own pick in secure-store, menu "Theme"; installation
  default remembered from the settings), `_layout` re-mounts the screens on a change; login shows the uploaded logo
  (the built-in SVG can't be shown in RN → app icon); dark map tiles dimmed. Tests `BrandingTests`, `theme.test.ts`.
  Installation name (user's request, e.g. "Novi"): app_settings `AppName` (missing = "TaxiDispatch"), `GET /api/branding`
  `name`, Admin `PUT /api/branding/name {name}` (≤ 40, empty = default), Appearance "Name" field; web `appName()` in
  theme.ts → headers (`Brand`), login, admin title, document.title. User's rule: an uploaded logo stands alone
  (no name next to it; `hasOwnLogo()`, admin shows "Admin" after it); the built-in logo gets the name.
  Logo for dark backgrounds (user's request): `branding.logo_dark` / `logo_dark_type` (`BrandingDarkLogo`),
  `PUT|DELETE /api/branding/logo/dark` (Admin), `GET /api/branding/logo?dark=true` (dark one, else the normal logo),
  `BrandingDto.HasDarkLogo`. Web `logoUrl("header" | "page")` / `isDarkBackground` (theme.ts, tested): headers are dark in
  dark + taxi, pages only in dark; customer pages' heads are always dark (`?dark=true`); driver app login in dark.
  Novi has both logos cut to transparent PNGs from the user's picture (only in its database). Set per installation in its database, not in code.

## Decisions already made by the user (don't re-ask)
- Phone numbers may have no owner; owner is client OR company (never both). Counters live on `phone_numbers`.
- `updated_by/updated_at` = manual edits only; counter updates must not touch them.
- Only one month of calls kept. Users are disabled (disabled_by/at), never deleted.
- `roles` = id, role, description. `categories` = one table for driver + vehicle categories, `type_id` → `category_types`;
  no audit columns on `categories`. Companies get categories via `company_categories`.
- Companies imported from the old system (Companys.xlsx, 701 rows, old ids kept) by migration `ImportCompanies`
  (`*.Seed.cs`, generated). User's choices: one-time migration; new columns `tax_id` + `post_code` (admin form, list search
  matches tax id); old payment type 1 = Cash, 2 = Card, -1 = none; tariff ids kept; internal_company → internal;
  `inserted` → created_at; e-invoice / contract number / coupon etc. dropped. Special requests (`default_type1..20`,
  `default_vehicle_type1..20`): driver types linked later by `LinkCompanyCategories` with the user's list
  (2 Žival, 4 Nekadilec, 5 WhatsApp, 6 Otroci, 7 BT, 8 VIP → new Driver category "VIP", 10 Dostava, 12 Angleško, 13 Nemško,
  14 Markun, 15 Hotel; 129 links) and vehicle types by `LinkCompanyVehicleCategories` (1 Karavan, 2 Boljši avto, 4 VIP,
  5 Višji avto, 6 Enoprostorec, 7 Kombi; only POROKA has one: Boljši avto); driver types 1, 3, 11 = Kartica by
  `LinkCompanyKartica` (177 companies); type 20 (4 companies) skipped by the user's choice. Inserted only when a
  user exists (created_by = first active admin), so empty DBs (tests, e2e, fresh install) get none.
- Drivers imported from the old system (Drivers.xlsx) by migration `ImportDrivers` (`*.Seed.cs`, generated by a node script:
  391 drivers, old ids kept, same created_by rule). User's choices: the old `company` text = the driver's firm → created as
  Internal companies (notes "Driver firm (imported from the old system)", reused by tax number; old `id_company` is
  meaningless); `license` = taxi permit document only where the expiry is a real Excel date (most are expired → document
  warnings badge); photos → new `drivers.photo` bytea (the old "no photo" placeholder image skipped); phone-less test
  accounts + deleted rows skipped; a duplicate phone → the later driver inactive with phone `+000<old id>` + a note
  (two drivers; one probably a double of another). PINs stored as PasswordHasher v3 hashes.
  `id_unit` → driver_number. `imported_car_id` → `default_vehicle_id`, set by ImportVehicles.
- Vehicles imported from the old system (vehicles.xlsx) by migration `ImportVehicles` (`*.Seed.cs`, generated from
  vehicles.xlsx + Drivers.xlsx; 435 vehicles, old ids kept, same created_by rule). vehicle_number = feed title, so the map's
  cars now match. User's choices: duplicates keep the current one (same registration → one vehicle, the row a driver uses,
  else the newest; same number → the car whose driver has that unit number, else the newest; the others lose the number
  and are inactive when no driver uses them, note says so); colour skipped (ids only); 4 passenger seats; registration +
  technical inspection documents where the old date is real (number = plate). Make typos unified (PEUGOT, DACCIA, Skoda…),
  models kept as typed. Imported drivers get their old car as default vehicle.
- Places / POIs (user's request, poi.xlsx = old system's custom locations): `pois` (id, title, lat, lng, nullable audit),
  migration `ImportPois` (data now in SeedData/metro/06-pois.sql) seeds all 48 526 (old ids kept, exact spot from the SQL Server geography WKB, places abroad kept)
  on EVERY database (no created_by needed). `GET /api/geo/search` = up to 4 POIs first (exact title, then starts with,
  then shorter; every word ILIKE, `PoisController.Search`), category "poi", then Nominatim (at least 2) — user's choice
  "POI first, then map". Order form `AddressInput` marks them ★ and keeps their full title (`placeLabel`).
  📍 map click (user's choices: every address field, 5 places within 300 m, street address stays when none is chosen):
  `GET /api/geo/nearby?lat&lng&limit=5&radius=300` (any user; box filter on index `ix_pois_lat_lng` (`PoiPointIndex`)
  + flat distance, `NearbyPlace` with `distanceM`); `pickFor` in OrderForm sets `Addr.fromMap` → AddressInput opens
  the ★ list with "· 120 m" (`metres()` in format.ts) and focuses the field — only after a click on the map window; a click on the form's own map shows the list in a Leaflet popup at the click (`NearbyPopup` in OrderMap, `MapPlaces`, user's request); choosing sets title + the place's point. CRUD
  `/api/pois` (read any staff, write Supervisor), admin "Places (POI)" under Map areas (`admin/sections/Pois.tsx`, map
  with a draggable ★ pin). Company / client address geocoding (limit 1) also prefers a POI.
  Driver photo API: `GET/PUT/DELETE /api/drivers/{id}/photo` (read any staff, write Supervisor, multipart "file",
  JPEG/PNG/WebP ≤ 1 MB by magic bytes), DTO `hasPhoto`; admin `admin/DriverPhoto.tsx` (blob URL via `fetchBlob`,
  `uploadFile` in api/client.ts).
- Tariff and payment type fields exactly as in the entities (payment_types has `code`, `call_center`, `user`).
- Driver fields as listed by the user + `driver_number` (they picked it); payment info and documents tables were designed by Claude
  and accepted. Driver ↔ vehicle link = `drivers.default_vehicle_id` (nullable, several drivers may share a car).
- Vehicle columns were Claude's proposal, approved in the plan; `vehicle_documents` was the user's choice.
- Rides: routing = self-hosted OSRM, geocoding = self-hosted Nominatim (Slovenia), ride columns = Claude's list (user may add),
  rides kept forever; old rides go to a separate PostgreSQL database `taxi_history` (Claude's recommendation, accepted).
- Car map: positions from the user's fleet system feed (URL only in the local `.env`, `UNITS_FEED_URL`);
  feed `Title` = `vehicles.vehicle_number`; simple map page in the API; full track kept 30 days; public OSM tiles.
  Feed status: < 0 offline, 0 free, 1 assigning, 2 on the way to the customer, 3 with the customer.

## Open items / possible next steps
1. ~~Real login~~ done (JWT + roles + PBX API key). ~~Refresh tokens, login lockout~~ done. ~~HTTPS-only~~ done:
   `Infrastructure/HttpsOnly.cs`, config section `Https` (`Required` unset = on outside Development: 308 redirect to
   `Port` (443) + HSTS `HstsDays` + refresh cookie always Secure; `BehindProxy` = trust X-Forwarded-Proto/For from a
   TLS-ending reverse proxy). Docker compose runs Development → off; tests set `Https:Required` false (`HttpsTests` turn
   it on). In production the PBX bridge must call the API's https URL (or the API needs `Https:Required` false behind an
   internal-only proxy).
2. ~~Drivers and vehicles~~ done. Possible later: expiry warnings for driver/vehicle documents (`valid_until` is indexed),
   matching company special requests against driver + vehicle categories when assigning a ride.
3. ~~Rides/orders~~ done. ~~Extra stops~~ done. Possible later: auto-suggest nearest free driver (needs driver GPS),
   invoicing companies with delayed payment from completed rides + history.
4. ~~Phone system + SignalR~~ done (Asterisk AMI bridge, extensions, live push). Not tested against a real FreePBX yet.
   Possible later: SignalR backplane if the API ever runs on more than one instance, map.html on the hub.
5. ~~Automated tests + CI~~ done (xUnit + Testcontainers, vitest, GitHub Actions). `tests/e2e.sh` stays local (needs maps).
6. ~~Dispatcher front end~~ first version done (board, order form, rides on the map, nearest free car + assign).
   Possible later: admin screens (clients, companies, drivers, vehicles, tariffs), ride search / history view,
   SignalR push instead of polling (with item 4), front-end tests.
8. ~~Dashboard~~ done (admin + supervisor). Possible later: street pickup / kiosk / Viber channels and driver accept /
   decline (real acceptance rate), auction dispatch, invoicing per company, export to Excel.
7. ~~Admin screens~~ done (`/dispatch/admin`). ~~Document warnings, ride search / history view, company statements~~ done.
   ~~Audit log~~ done for drivers / vehicles / rides / documents / companies / tariffs / users (shadow tables).
   ~~Audit of company special requests, payment types, settings~~ done.

## Decisions (dispatcher screen)
- First version scope: board + new order form + rides on the map + nearest free car (user picked all four).
- React + Vite (user's choice over plain HTML/JS), UI in English (user's choice). Phone system integration is the last step.
- Map and call center are separate windows: map on one monitor, call center on the other (user's request).
- Admin screens on their own page `/dispatch/admin` (user's choice), first version with companies, clients, phone numbers,
  drivers, vehicles, tariffs, payment types, categories and users (user picked all).
- Dashboard (user's screenshots): Admin + Supervisor land on it, dispatchers don't see it; driver / company split via a
  commission % (global default + per-driver override, frozen on completion); trip outcomes as above, no "Deleted";
  hours active from the car track; booking channels = our ride sources; pickup radius uses success rate (no driver
  accept / decline yet), no Direct dispatch / Auction toggle.
- Call center: no side panel; F2 / New order and ride details open in a dialog over the full-width board (user's
  choice: in-page dialog, not a browser window). Incoming calls open it (phone system connected via the AMI bridge).
- Phone system (user's choices): Asterisk / FreePBX; a call pops up for the dispatcher whose extension rings (extension per
  user). Invoicing = monthly ride statement + Excel only (invoices stay in the accounting program). CI = GitHub Actions.
