# Installation data sets

One code base serves every taxi company; each installation gets its own data (zones, stands, places, categories,
companies, drivers, vehicles) from a folder here, chosen with the setting `Seed:Dataset`
(environment variable `Seed__Dataset`, docker compose `SEED_DATASET` in the local `.env`, not in git). Empty or `none` = no data: enter it in admin.

- `metro/` – Metro's data from the old system (the former Import* migrations).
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
mail server, chat bots, map tiles, keys (environment variables / admin System settings).
