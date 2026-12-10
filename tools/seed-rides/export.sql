-- Reference data for seed.mjs, one JSON document on stdout.
-- Run: docker compose exec -T db psql -U postgres -d taxi_dispatch -At -f - < tools/seed-rides/export.sql > ref.json
select json_build_object(
  'now', now(),
  'users', (select json_agg(json_build_object('id', id, 'name', full_name)) from users where role_id in (1, 2, 3) and disabled_at is null),
  'drivers', (select json_agg(json_build_object(
      'id', d.id, 'name', d.name || ' ' || d.surname, 'number', d.driver_number,
      'commission', d.commission_percent, 'monthly', d.monthly_payment, 'phone', d.phone,
      'vehicleId', v.id, 'registration', v.registration, 'title', v.vehicle_number))
    from drivers d join vehicles v on v.id = d.default_vehicle_id
    where d.active and not d.blocked and v.active and v.vehicle_number is not null),
  'feedIds', (select json_object_agg(unit_title, feed_unit_id) from
    (select distinct on (unit_title) unit_title, feed_unit_id from unit_positions
     where recorded_at > now() - interval '3 days' order by unit_title, recorded_at desc) f),
  -- 15-minute slots in which the real feed recorded a car: synthetic tracks stay out of them
  'busy', (select json_object_agg(unit_title, slots) from
    (select unit_title, array_agg(distinct (extract(epoch from recorded_at)::bigint / 900)) slots
     from unit_positions where recorded_at > now() - interval '23 days' group by unit_title) b),
  -- cars online in the live feed right now (latest row per car in the last 3 minutes)
  'online', (select json_agg(o) from
    (select distinct on (unit_title) unit_title title, lat, lng, status from unit_positions
     where recorded_at > now() - interval '3 minutes' order by unit_title, recorded_at desc) o),
  'pois', (select json_agg(json_build_object('t', title, 'lat', lat, 'lng', lng)) from pois
    where lat between 45.95 and 46.25 and lng between 14.30 and 14.75),
  'zones', (select json_agg(json_build_object('id', id, 't', title, 'p', polygon)) from zones),
  'stands', (select json_agg(json_build_object('id', id, 't', title, 'p', address_polygon)) from stands),
  'tariffs', (select json_agg(t) from tariffs t),
  'paymentTypes', (select json_agg(json_build_object('id', id, 'name', name, 'code', code)) from payment_types),
  'companies', (select json_agg(c) from
    (select id, name, default_payment_type_id, default_tariff_id, discount_percent, signature_required,
            taxable_entity, default_tax_rate, delayed_payment
     from companies where company_type = 'external' order by id) c),
  'categories', (select json_agg(json_build_object('id', id, 'name', name)) from categories),
  'commission', (select value from app_settings where key = 'CommissionPercent'),
  'vat', (select vat_percent from invoice_settings limit 1)
);
