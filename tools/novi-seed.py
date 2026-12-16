"""Builds the Novi (Vienna) installation data set from the kassa-at map tables dump.

    python tools/novi-seed.py <kassa-at-map-tables.sql> [output folder]

Default output: src/TaxiDispatch.Api/SeedData/novi/ (gitignored here; tools/novi-filter.py puts it into NoviApp only).
The dump is a pg_dump with COPY blocks (districts, taxi_stands, addresses); it is streamed, no psql needed.
Coordinates there are (longitude, latitude); ours are [lat, lon].

Sources (CC BY 4.0, the credit must be shown with the data: Map:Attribution):
  addresses © Österreichisches Adressregister (BEV); districts, taxi_stands Stadt Wien – data.wien.gv.at

User's choices: Vienna's districts = zones, Vienna's taxi stands = stands (location = 12 m strip around the curb line,
address area = 150 m circle), Vienna's addresses = places (POIs). Deterministic: same dump = same files.
"""
import json
import math
import os
import sys

R = 6371008.8
SIMPLIFY_M = 5.0      # zone outline tolerance (Douglas–Peucker)
STRIP_HALF_M = 6.0    # stand location: 6 m each side of the curb line
CIRCLE_M = 150.0      # stand address area radius
CIRCLE_CORNERS = 24
CHUNK = 1000


def read_copy_blocks(path):
    """{table: [list of field lists]} for every COPY ... FROM stdin block."""
    tables, current = {}, None
    with open(path, encoding="utf-8") as f:
        for line in f:
            if current is None:
                if line.startswith("COPY public."):
                    current = line[len("COPY public."):].split(" ", 1)[0]
                    tables[current] = []
                continue
            if line.startswith("\\."):
                current = None
                continue
            tables[current].append([None if v == "\\N" else unescape(v) for v in line.rstrip("\n").split("\t")])
    return tables


def unescape(v):
    if "\\" not in v:
        return v
    out, i = [], 0
    while i < len(v):
        c = v[i]
        if c == "\\" and i + 1 < len(v):
            n = v[i + 1]
            out.append({"t": "\t", "n": "\n", "r": "\r", "\\": "\\"}.get(n, n))
            i += 2
        else:
            out.append(c)
            i += 1
    return "".join(out)


def parse_points(text):
    """'((x,y),(x,y))' or '(x,y)' → [(lon, lat), ...]."""
    nums = text.replace("(", " ").replace(")", " ").replace(",", " ").split()
    vals = [float(n) for n in nums]
    return list(zip(vals[0::2], vals[1::2]))


class Flat:
    """Flat projection in metres around a reference point (fine for a city)."""

    def __init__(self, lat0, lon0):
        self.lat0, self.lon0 = lat0, lon0
        self.kx = math.cos(math.radians(lat0)) * math.pi * R / 180
        self.ky = math.pi * R / 180

    def to_xy(self, lat, lon):
        return ((lon - self.lon0) * self.kx, (lat - self.lat0) * self.ky)

    def to_latlon(self, x, y):
        return (self.lat0 + y / self.ky, self.lon0 + x / self.kx)


def seg_dist(p, a, b):
    dx, dy = b[0] - a[0], b[1] - a[1]
    if dx == 0 and dy == 0:
        return math.hypot(p[0] - a[0], p[1] - a[1])
    t = max(0, min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / (dx * dx + dy * dy)))
    return math.hypot(p[0] - a[0] - t * dx, p[1] - a[1] - t * dy)


def simplify(pts, tol):
    """Douglas–Peucker (iterative) on [(x, y)], keeps first and last."""
    keep = [False] * len(pts)
    keep[0] = keep[-1] = True
    stack = [(0, len(pts) - 1)]
    while stack:
        s, e = stack.pop()
        best, idx = 0.0, -1
        for i in range(s + 1, e):
            d = seg_dist(pts[i], pts[s], pts[e])
            if d > best:
                best, idx = d, i
        if idx >= 0 and best > tol:
            keep[idx] = True
            stack += [(s, idx), (idx, e)]
    return [p for p, k in zip(pts, keep) if k]


def ring_latlon(lonlat, tol):
    """Polygon ring (lon, lat) → simplified [[lat, lon]] not closed, 7 decimals, no repeats."""
    lat0 = sum(p[1] for p in lonlat) / len(lonlat)
    lon0 = sum(p[0] for p in lonlat) / len(lonlat)
    flat = Flat(lat0, lon0)
    xy = [flat.to_xy(lat, lon) for lon, lat in lonlat]
    if len(xy) > 1 and xy[0] == xy[-1]:
        xy = xy[:-1]
    # split the closed ring at the point farthest from the first one, simplify both halves
    far = max(range(len(xy)), key=lambda i: math.hypot(xy[i][0] - xy[0][0], xy[i][1] - xy[0][1]))
    half1 = simplify(xy[: far + 1], tol)
    half2 = simplify(xy[far:] + [xy[0]], tol)
    xy = half1 + half2[1:-1]
    return clean([flat.to_latlon(x, y) for x, y in xy])


def clean(latlon):
    out = []
    for lat, lon in latlon:
        p = [round(lat, 7), round(lon, 7)]
        if not out or out[-1] != p:
            out.append(p)
    if len(out) > 1 and out[0] == out[-1]:
        out.pop()
    return out


def strip(lonlat, half):
    """Polygon around a polyline: each vertex offset left / right by `half` m along the averaged normal."""
    lat0, lon0 = lonlat[0][1], lonlat[0][0]
    flat = Flat(lat0, lon0)
    xy = [flat.to_xy(lat, lon) for lon, lat in lonlat]
    xy = [p for i, p in enumerate(xy) if i == 0 or math.hypot(p[0] - xy[i - 1][0], p[1] - xy[i - 1][1]) > 0.01]
    if len(xy) == 1:  # a point: small square
        x, y = xy[0]
        xy = [(x - half, y), (x + half, y)]
    normals = []
    for i in range(len(xy) - 1):
        dx, dy = xy[i + 1][0] - xy[i][0], xy[i + 1][1] - xy[i][1]
        L = math.hypot(dx, dy)
        normals.append((-dy / L, dx / L))
    left, right = [], []
    for i, (x, y) in enumerate(xy):
        ns = [normals[j] for j in (i - 1, i) if 0 <= j < len(normals)]
        nx, ny = sum(n[0] for n in ns), sum(n[1] for n in ns)
        L = math.hypot(nx, ny) or 1
        nx, ny = nx / L, ny / L
        # keep the width at corners (miter), capped
        cos = max(0.5, ns[0][0] * nx + ns[0][1] * ny)
        d = half / cos
        left.append((x + nx * d, y + ny * d))
        right.append((x - nx * d, y - ny * d))
    # extend the ends a little so a car parked at the very end is still inside
    def extend(a, b, by):
        dx, dy = a[0] - b[0], a[1] - b[1]
        L = math.hypot(dx, dy) or 1
        return (a[0] + dx / L * by, a[1] + dy / L * by)
    left[0], right[0] = extend(left[0], left[1], 3), extend(right[0], right[1], 3)
    left[-1], right[-1] = extend(left[-1], left[-2], 3), extend(right[-1], right[-2], 3)
    return clean([flat.to_latlon(x, y) for x, y in left + right[::-1]])


def circle(lat, lon, radius, corners):
    flat = Flat(lat, lon)
    return clean([flat.to_latlon(radius * math.cos(2 * math.pi * i / corners), radius * math.sin(2 * math.pi * i / corners))
                  for i in range(corners)])


def sql_str(s):
    return "'" + s.replace("'", "''") + "'"


def poly_json(p):
    return sql_str("[" + ",".join(f"[{fmt(a)},{fmt(b)}]" for a, b in p) + "]")


def fmt(x):
    s = f"{x:.7f}".rstrip("0").rstrip(".")
    return s if s not in ("-0", "") else "0"


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(root, "src", "TaxiDispatch.Api", "SeedData", "novi")
    t = read_copy_blocks(sys.argv[1])
    os.makedirs(out, exist_ok=True)

    # districts (number, name, roman, code, area_km2, outline, label) → zones
    zones = []
    for number, name, roman, code, area, outline, label in t["districts"]:
        poly = ring_latlon(parse_points(outline), SIMPLIFY_M)
        lat_c = sum(p[0] for p in poly) / len(poly)
        lon_c = sum(p[1] for p in poly) / len(poly)
        zones.append((int(number), f"{number}. {name}", poly, lat_c, lon_c))
    zones.sort()

    # taxi_stands (id, source_id, address, district, spaces, hours, latitude, longitude, path, created, removed) → stands
    rows = [r for r in t["taxi_stands"] if r[10] is None]
    rows.sort(key=lambda r: int(r[0]))
    seen, stands = {}, []
    for r in rows:
        sid, address, district = int(r[0]), r[2].strip(), r[3]
        seen[address] = seen.get(address, 0) + 1
        title = address if seen[address] == 1 else f"{address} ({seen[address]})"
        lat, lon = float(r[6]), float(r[7])
        path = [tuple(p) for p in json.loads(r[8])]
        stands.append((sid, title, int(district) if district else 999, strip(path, STRIP_HALF_M),
                       circle(lat, lon, CIRCLE_M, CIRCLE_CORNERS)))
    order = {s[0]: i + 1 for i, s in enumerate(sorted(stands, key=lambda s: (s[2], s[1])))}

    with open(os.path.join(out, "01-zones-stands.sql"), "w", encoding="utf-8", newline="\n") as f:
        f.write(f"-- Vienna's districts as zones ({len(zones)}) and Vienna's taxi stands ({len(stands)}), ids kept.\n")
        f.write("-- Source: Stadt Wien – data.wien.gv.at (CC BY 4.0). Generated by tools/novi-seed.py; do not edit by hand.\n")
        f.write("-- Stand location = 12 m strip around the curb line, address area = 150 m circle (redraw in admin).\n")
        f.write("INSERT INTO zones (id, title, autodispatch_distance_limit, driver_pickup_maximum_minutes, order_value, lat_center, lon_center, polygon) VALUES\n")
        f.write(",\n".join(f"({n}, {sql_str(title)}, NULL, NULL, {n}, {fmt(la)}, {fmt(lo)}, {poly_json(p)})"
                           for n, title, p, la, lo in zones))
        f.write(";\n\nINSERT INTO stands (id, title, backup_stand_id, order_value, location_polygon, address_polygon) VALUES\n")
        f.write(",\n".join(f"({sid}, {sql_str(title)}, NULL, {order[sid]}, {poly_json(loc)}, {poly_json(addr)})"
                           for sid, title, _, loc, addr in stands))
        f.write(";\n\nSELECT setval(pg_get_serial_sequence('zones', 'id'), (SELECT max(id) FROM zones));\n")
        f.write("SELECT setval(pg_get_serial_sequence('stands', 'id'), (SELECT max(id) FROM stands));\n")

    # addresses (id, source_id, street, house_number, postcode, district, location, created, removed, municipality, code)
    pois = []
    for r in t["addresses"]:
        if r[5] is None or r[8] is not None:
            continue
        lon, lat = parse_points(r[6])[0]
        street = r[2].strip()
        place = f"{street} {r[3].strip()}" if r[3] else street
        pois.append((int(r[0]), f"{place}, {r[4]} Wien", lat, lon))
    pois.sort()
    with open(os.path.join(out, "02-pois.sql"), "w", encoding="utf-8", newline="\n") as f:
        f.write(f"-- Vienna's addresses as places ({len(pois)}), ids kept.\n")
        f.write("-- Source: © Österreichisches Adressregister (BEV), CC BY 4.0. Generated by tools/novi-seed.py; do not edit by hand.\n")
        for i in range(0, len(pois), CHUNK):
            f.write("INSERT INTO pois (id, title, lat, lng) VALUES\n")
            f.write(",\n".join(f"({pid}, {sql_str(title)}, {fmt(round(lat, 7))}, {fmt(round(lon, 7))})"
                               for pid, title, lat, lon in pois[i:i + CHUNK]))
            f.write("\nON CONFLICT (id) DO NOTHING;\n")
        f.write("\nSELECT setval(pg_get_serial_sequence('pois', 'id'), (SELECT max(id) FROM pois));\n")

    corners = [len(z[2]) for z in zones]
    print(f"zones {len(zones)} (corners {min(corners)}-{max(corners)}, total {sum(corners)}), "
          f"stands {len(stands)} ({sum(1 for v in seen.values() if v > 1)} repeated addresses), pois {len(pois)} -> {out}")


if __name__ == "__main__":
    main()
