#!/usr/bin/env bash
# Replaces ALL rides with generated test data (dev database only).
#   bash tools/seed-rides/load.sh [historyCount=20000] [liveCount=70]
# Deletes: every ride in taxi_dispatch (+ stops, special requests, offers, rides_audit) and every row of ride_history.
# Keeps: the real car track in unit_positions; adds a synthetic track for each generated ride.
set -euo pipefail
cd "$(dirname "$0")/../.."
OUT="${SEED_OUT:-$(mktemp -d)}"; mkdir -p "$OUT"
DB="docker compose exec -T db psql -U postgres -v ON_ERROR_STOP=1"

echo "1/4 reference data"
$DB -d taxi_dispatch -At -f - < tools/seed-rides/export.sql > "$OUT/ref.json"
echo "2/4 generating into $OUT"
node tools/seed-rides/seed.mjs "$OUT/ref.json" "$OUT" "${1:-20000}" "${2:-70}"

echo "3/4 copying files into the db container"
docker compose exec -T db rm -rf /tmp/seed
docker compose exec -T db mkdir -p /tmp/seed
for f in history rides offers categories positions; do
  docker compose cp "$OUT/$f.csv" "db:/tmp/seed/$f.csv" >/dev/null
done

PARTS=$(while read -r d; do
  [ -z "$d" ] && continue
  n=$(date -u -d "$d + 1 day" +%F)
  echo "CREATE TABLE IF NOT EXISTS unit_positions_${d//-/_} PARTITION OF unit_positions FOR VALUES FROM ('$d 00:00:00+00') TO ('$n 00:00:00+00');"
done < "$OUT/days.txt")

echo "4/4 loading"
$DB -d taxi_dispatch <<SQL
BEGIN;
DELETE FROM ride_offers;
DELETE FROM rides;            -- ride_stops / ride_categories cascade, messages + unit_states keep the row (SET NULL)
DELETE FROM rides_audit;
$PARTS
COPY rides (id, status, source, company_id, passenger_name, passenger_phone, passengers, pickup_address, pickup_lat,
  pickup_lng, destination_address, destination_lat, destination_lng, pickup_at, route_distance_km, route_duration_min,
  tariff_id, payment_type_id, discount_percent, signature_required, estimated_price_min, estimated_price_max, driver_id,
  vehicle_id, assigned_at, picked_up_at, note, created_by_id, created_at, assign_distance_m, stand_id, zone_id,
  prebook_alert_minutes, call_answered_at) FROM '/tmp/seed/rides.csv' CSV;
-- new rides get ids after the history ids, so archiving never meets an id that is already in ride_history
SELECT setval(pg_get_serial_sequence('rides', 'id'), (SELECT max(id) FROM rides));
COPY ride_offers (ride_id, driver_id, vehicle_id, offered_at, answered_at, answer) FROM '/tmp/seed/offers.csv' CSV;
COPY ride_categories (ride_id, category_id, created_by_id, created_at) FROM '/tmp/seed/categories.csv' CSV;
COPY unit_positions (recorded_at, feed_unit_id, unit_title, vehicle_id, lat, lng, heading, status) FROM '/tmp/seed/positions.csv' CSV;
COMMIT;
SQL

MONTHS=$($DB -d taxi_dispatch -At -c "select string_agg(format(
  'CREATE TABLE IF NOT EXISTS ride_history_%s PARTITION OF ride_history FOR VALUES FROM (%L) TO (%L);',
  to_char(m, 'YYYY_MM'), to_char(m, 'YYYY-MM-DD 00:00:00+00'), to_char(m + interval '1 month', 'YYYY-MM-DD 00:00:00+00')), ' ')
  from generate_series(date_trunc('month', now() - interval '40 days'), date_trunc('month', now()), interval '1 month') m")
$DB -d taxi_history <<SQL
BEGIN;
TRUNCATE ride_history;
$MONTHS
COPY ride_history (id, ride_at, status, source, call_id, phone_number_id, phone, client_id, client_name,
  company_id, company_name, passenger_name, passenger_phone, passengers,
  pickup_address, pickup_lat, pickup_lng, destination_address, destination_lat, destination_lng,
  pickup_at, route_distance_km, route_duration_min, tariff_id, tariff_name, payment_type_id, payment_type_name,
  discount_percent, signature_required, estimated_price_min, estimated_price_max, final_price, final_distance_km,
  wait_minutes, driver_id, driver_name, driver_number, vehicle_id, vehicle_registration,
  assigned_at, picked_up_at, completed_at, cancelled_at, cancelled_by_id, cancelled_by_name, cancel_reason,
  note, special_requests, created_by_id, created_by_name, created_at, updated_by_id, updated_by_name, updated_at,
  archived_at, assign_distance_m, commission_percent, stand_id, stand_name, zone_id, zone_name,
  stops, call_answered_at, commission_amount, discount_amount, driver_monthly_payment,
  full_price, net_price, vat_amount, vat_percent) FROM '/tmp/seed/history.csv' CSV;
COMMIT;
SQL
docker compose exec -T db rm -rf /tmp/seed
echo "done ($OUT)"
