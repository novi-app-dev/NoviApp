-- Test data set (Seed:Dataset "test" in ApiFactory): a few made-up zones and stands, so the tests need no real
-- company's data. Ids 38 / 8 = an airport zone and stand (ZoneTests locates 46.235, 14.44 there).
INSERT INTO zones (id, title, order_value, lat_center, lon_center, polygon) VALUES
(1, 'BEŽIGRAD', 1, 46.0725, 14.515, '[[46.06,14.50],[46.085,14.50],[46.085,14.53],[46.06,14.53]]'),
(2, 'CENTER', 2, 46.05, 14.505, '[[46.04,14.49],[46.06,14.49],[46.06,14.52],[46.04,14.52]]'),
(38, 'AIRPORT', 38, 46.23, 14.455, '[[46.21,14.43],[46.25,14.43],[46.25,14.48],[46.21,14.48]]');
INSERT INTO stands (id, title, order_value, location_polygon, address_polygon) VALUES
(1, 'S - CENTER 1', 1, '[[46.051,14.505],[46.052,14.505],[46.052,14.507],[46.051,14.507]]', '[[46.050,14.504],[46.053,14.504],[46.053,14.508],[46.050,14.508]]'),
(2, 'S - BTC', 2, '[[46.064,14.544],[46.066,14.544],[46.066,14.546],[46.064,14.546]]', '[[46.063,14.543],[46.067,14.543],[46.067,14.547],[46.063,14.547]]'),
(8, 'S - AIRPORT', 8, '[[46.226,14.455],[46.228,14.455],[46.228,14.458],[46.226,14.458]]', '[[46.23,14.43],[46.24,14.43],[46.24,14.45],[46.23,14.45]]');
SELECT setval(pg_get_serial_sequence('zones', 'id'), (SELECT max(id) FROM zones));
SELECT setval(pg_get_serial_sequence('stands', 'id'), (SELECT max(id) FROM stands));
