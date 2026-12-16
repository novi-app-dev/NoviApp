# Installation data sets

One code base serves every taxi company; each installation gets its own data (zones, stands, places, categories,
companies, drivers, vehicles) from a folder here, chosen with the setting `Seed:Dataset`
(environment variable `Seed__Dataset`, docker compose `SEED_DATASET` in the local `.env`, not in git). Empty or `none` = no data: enter it in admin.

- `metro/` – Metro's data from the old system (the former Import* migrations).
- `novi/` – Novi (Vienna), **only in the NoviApp repository**: gitignored here, `tools/push-novi.sh` adds it to NoviApp.
  Built by `python tools/novi-seed.py <kassa-at-map-tables.sql>` from the kassa-at map tables dump:
  `01-zones-stands.sql` = Vienna's 23 districts as zones (outlines simplified to ~5 m) + 372 taxi stands (location =
  12 m strip around the curb line, address area = 150 m circle; a repeated address gets " (2)"), `02-pois.sql` = Vienna's
  150 681 addresses as places ("Opernring 17, 1010 Wien"). Licence CC BY 4.0: © Österreichisches Adressregister (BEV),
  Stadt Wien – data.wien.gv.at; the credit must be shown with the maps (`MAP_ATTRIBUTION`).
  Novi's `.env`:
  ```
  SEED_DATASET=novi
  MAP_NAME=austria            # Geofabrik europe/austria; create the volumes first:
  OSRM_VOLUME=taxi-osrm-at    #   docker volume create taxi-osrm-at && docker volume create taxi-nominatim-at
  NOMINATIM_VOLUME=taxi-nominatim-at
  NOMINATIM_COUNTRIES=at
  PHONE_COUNTRY_CODE=43
  TIME_ZONE=Europe/Vienna
  MAP_CENTER=48.2082,16.3738
  MAP_ATTRIBUTION=© OpenStreetMap contributors · Stadt Wien – data.wien.gv.at · © BEV Adressregister (CC BY 4.0)
  ```
  Changing or adding a Novi file: rerun the generator / add a new numbered file, then `bash tools/push-novi.sh --force`
  (the NoviApp history from the marker commit on is rewritten).
- A new company: create `SeedData/<name>/` with numbered `*.sql` files (`01-zones-stands.sql`, `02-…`), set
  `SEED_DATASET=<name>` on that server.

Rules (`Services/SeedData.cs`):
- Files run once each, in file-name order, at API startup; loaded files are listed in the `seed_files` table.
  Changing a file later does not run it again: add a new numbered file instead.
- Each file runs in its own transaction; a failing file is rolled back, logged and retried on the next start.
- A file whose first line is `-- needs-user` (rows with a required created_by: companies, drivers, vehicles, …) waits
  until a user exists. On a new installation: start the API, create the first admin, restart the API.
- Keep ids from the old system when it helps (e.g. vehicle numbers = car feed titles) and move the identity sequence
  past them (`SELECT setval(pg_get_serial_sequence('zones', 'id'), (SELECT max(id) FROM zones));`).

Other per-installation settings are configuration, not data: car feed `Units__FeedUrl` (`UNITS_FEED_URL` in the local `.env`; empty = off),
map region `MAP_NAME` (+ `OSRM_VOLUME` / `NOMINATIM_VOLUME`), `NOMINATIM_COUNTRIES`, `PHONE_COUNTRY_CODE`, `TIME_ZONE`, `MAP_ATTRIBUTION`, `MAP_CENTER`,
mail server, chat bots, map tiles, keys (environment variables / admin System settings).
