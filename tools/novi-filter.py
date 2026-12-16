"""Index filter for tools/push-novi.sh: takes Metro's data out of one commit (run by git filter-branch per commit).

User's request: the NoviApp repository must not contain Metro's data. Removes the data set folder, empties the
data in the old *.Seed.cs migrations, drops old schema.sql versions that still held the data, and replaces driver
names, the fleet feed URL and the dev sender address in every text file. Deterministic (same input = same output),
so re-running it over the whole history gives the same commit ids and a later push stays a fast-forward.

Novi's own data set (user's choice: only in NoviApp, never in TaxiDispatch) is gitignored in this repository
(NOVI_MARKER in .gitignore). Every commit whose .gitignore has that line gets the files of the local folder
NOVI_DATA_DIR (set by push-novi.sh) added, and the line is dropped from NoviApp's .gitignore. Changing those files
changes every commit from the marker on, so that push needs --force.
"""
import json
import os
import re
import subprocess

REMOVE_DIRS = ["src/TaxiDispatch.Api/SeedData/metro"]
FEED_URL = ""
REPLACE = [
    ('"' + FEED_URL + '"', '""'),
    (FEED_URL, "<fleet feed URL>"),
    ("<fleet feed host>", "<fleet feed host>"),
    ("sender@example.com", "sender@example.com"),
    ("driver A", "driver A"),
    ("driver B", "driver B"),
    ("driver C", "driver C"),
    ("a driver firm", "a driver firm"),
    ("NOSUCHNAME", "NOSUCHNAME"),
]
SEED_SQL = re.compile(r'(private const string SeedSql = """\r?\n)(.*?)(\r?\n([ \t]*)""";)', re.S)
SCHEMA_DATA = re.compile(r"INSERT INTO (zones|pois|companies|vehicles) \(id|import_firms|import_creator")
CACHE_FILE = os.environ.get("NOVI_FILTER_CACHE")
NOVI_PATH = "src/TaxiDispatch.Api/SeedData/novi"
NOVI_MARKER = NOVI_PATH + "/"
NOVI_DATA_DIR = os.environ.get("NOVI_DATA_DIR")


def git(*args, data=None):
    return subprocess.run(["git", *args], input=data, capture_output=True, check=True).stdout


def transform(path, raw):
    """New content, None = remove the file, or the same bytes when nothing changes."""
    try:
        text = raw.decode("utf-8")
    except UnicodeDecodeError:
        return raw  # binary (images, sounds)
    new = text
    if path.endswith(".Seed.cs"):
        new = re.sub(r"(?m)^// Skipped[^\n]*\n", "", new)  # names of the old system's skipped test accounts
        new = SEED_SQL.sub(lambda m: m.group(1) + m.group(4) + "    SELECT 1; -- the installation data is not part of this repository" + m.group(3), new)
    if path in ("schema.sql", "schema-history.sql") and SCHEMA_DATA.search(new):
        return None  # an old generated schema script that still carried the data
    if path == ".gitignore":
        new = "".join(l for l in new.splitlines(keepends=True) if l.strip() != NOVI_MARKER)
    for a, b in REPLACE:
        new = new.replace(a, b)
    return raw if new == text else new.encode("utf-8")


def main():
    cache = {}
    if CACHE_FILE and os.path.exists(CACHE_FILE):
        with open(CACHE_FILE, encoding="utf-8") as f:
            cache = json.load(f)

    git("rm", "-r", "-q", "--cached", "--ignore-unmatch", *REMOVE_DIRS)
    entries = []
    for item in git("ls-files", "-s", "-z").split(b"\0"):
        if not item:
            continue
        meta, path = item.split(b"\t", 1)
        mode, sha, _stage = meta.decode().split()
        entries.append((mode, sha, path.decode("utf-8")))

    gitignore = next((sha for _m, sha, p in entries if p == ".gitignore"), None)
    marker_key = f"marker:{gitignore}"
    if gitignore and marker_key not in cache:
        text = git("cat-file", "blob", gitignore).decode("utf-8")
        cache[marker_key] = any(l.strip() == NOVI_MARKER for l in text.splitlines())

    todo = sorted({sha for _m, sha, p in entries if f"{sha}:{p.endswith('.Seed.cs')}:{p in ('schema.sql', 'schema-history.sql')}" not in cache})
    contents = {}
    if todo:
        out = git("cat-file", "--batch", data=("\n".join(todo) + "\n").encode())
        pos = 0
        for _ in todo:
            header_end = out.index(b"\n", pos)
            sha, _type, size = out[pos:header_end].decode().split()
            start = header_end + 1
            contents[sha] = out[start:start + int(size)]
            pos = start + int(size) + 1

    lines = []
    for mode, sha, path in entries:
        key = f"{sha}:{path.endswith('.Seed.cs')}:{path in ('schema.sql', 'schema-history.sql')}"
        if key not in cache:
            new = transform(path, contents[sha])
            if new is None:
                cache[key] = "remove"
            elif new is contents[sha] or new == contents[sha]:
                cache[key] = sha
            else:
                cache[key] = git("hash-object", "-w", "--stdin", data=new).decode().strip()
        result = cache[key]
        if result == "remove":
            lines.append(f"0 {'0' * 40}\t{path}")
        elif result != sha:
            lines.append(f"{mode} {result}\t{path}")
    if gitignore and cache[marker_key]:
        lines += novi_lines(cache)
    if lines:
        git("update-index", "--index-info", data=("\n".join(lines) + "\n").encode("utf-8"))

    if CACHE_FILE:
        with open(CACHE_FILE, "w", encoding="utf-8") as f:
            json.dump(cache, f)


def novi_lines(cache):
    """Index lines for the local Novi data files (hashed once per run)."""
    if "novi-files" not in cache:
        if not NOVI_DATA_DIR or not os.path.isdir(NOVI_DATA_DIR):
            raise SystemExit(f"Novi data folder not found: {NOVI_DATA_DIR!r} (run tools/novi-seed.py first)")
        files = {}
        for name in sorted(os.listdir(NOVI_DATA_DIR)):
            full = os.path.join(NOVI_DATA_DIR, name)
            if os.path.isfile(full):
                files[name] = git("hash-object", "-w", "--", full).decode().strip()
        if not files:
            raise SystemExit(f"Novi data folder {NOVI_DATA_DIR!r} is empty")
        cache["novi-files"] = files
    return [f"100644 {sha}\t{NOVI_PATH}/{name}" for name, sha in cache["novi-files"].items()]


main()
