-- Test data set: one made-up driver and vehicle category each type needs, and one place loaded from a data file.
INSERT INTO categories (type_id, name) VALUES (1, 'Test driver request'), (2, 'Test vehicle request')
ON CONFLICT (type_id, name) DO NOTHING;
INSERT INTO pois (id, title, lat, lng) VALUES (900001, 'SEEDED TEST PLACE', 46.054367, 14.520321);
SELECT setval(pg_get_serial_sequence('pois', 'id'), (SELECT max(id) FROM pois));
