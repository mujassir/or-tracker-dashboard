#!/usr/bin/env python3
"""
Builds the dev HIS database scripts from the real HIS schema script (HISGENX_script.sql, as exported from SQL Server).

    python3 dev/his-db/build.py /path/to/HISGENX_script.sql
    python3 dev/his-db/build.py --seed-only        # only the test data (30-seed.sql, 60-er-seed.sql), from the schema built before
    python3 dev/his-db/build.py --er /path/to/HISGENX_script.sql   # only the ER module's scripts (50, 60)

Writes dev/his-db/generated/ (never committed: it holds the HIS vendor's schema and code):
    10-sentry.sql   the SENTRY database: the few user tables HIS code reads from it
    20-schema.sql   the HISGENX database: types, tables (with defaults), functions, views and procedures the app uses,
                    plus everything they depend on, exactly as HIS defines them
    30-seed.sql     test data (see seed.py)
    50-er-schema.sql   the ER module's tables, each only when it is not there yet
    60-er-seed.sql     ER test data around the current time (see er_seed.py); can be run again and again
"""
import re
import sys
from collections import OrderedDict
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from objects import ER_TABLES, FUNCTIONS, PROCEDURES, TABLES  # noqa: E402
import er_seed  # noqa: E402
import seed  # noqa: E402

NAME = r"\[?dbo\]?\.\[?(\w+)\]?"
CREATE = re.compile(r"^\s*CREATE\s+(TABLE|FUNCTION|PROCEDURE|PROC|VIEW|TYPE)\s+" + NAME, re.I | re.M)


def read_script(path: Path) -> str:
    raw = path.read_bytes()
    text = raw.decode("utf-16") if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else raw.decode("utf-8-sig")
    return text.replace("\r\n", "\n")


def batches(text: str) -> list[str]:
    return [b for b in re.split(r"^\s*GO\s*$", text, flags=re.M | re.I) if b.strip()]


def index(script: list[str]):
    objs: dict[str, tuple[str, str]] = {}          # lower name -> (kind, batch)
    defaults: dict[str, list[str]] = {}            # lower table -> ALTER ... DEFAULT batches
    for b in script:
        body = re.sub(r"^\s*(SET\s+\w+\s+(ON|OFF)\s*)+", "", b.strip(), flags=re.I)
        m = CREATE.search(body)
        # Only a batch that is the CREATE itself: nothing but comments and SET options before it.
        before = re.sub(r"SET\s+\w+\s+(ON|OFF)", " ", strip_comments(body[:m.start()]), flags=re.I) if m else ""
        if m and not before.strip():
            kind = m.group(1).upper()
            kind = "PROCEDURE" if kind == "PROC" else kind
            objs.setdefault(m.group(2).lower(), (kind, body))
            continue
        d = re.match(r"ALTER TABLE " + NAME + r" ADD\s+CONSTRAINT \[[^\]]+\]\s+DEFAULT", body, re.I)
        if d:
            defaults.setdefault(d.group(1).lower(), []).append(body)
    return objs, defaults


def strip_comments(sql: str) -> str:
    sql = re.sub(r"/\*.*?\*/", " ", sql, flags=re.S)
    return re.sub(r"--[^\n]*", " ", sql)


def closure(objs, roots: list[str]) -> list[str]:
    """Every object the roots use: tables, functions, views and types. Procedures are only taken from the roots."""
    words_cache: dict[str, set[str]] = {}
    seen: "OrderedDict[str, None]" = OrderedDict()
    todo = [r.lower() for r in roots]
    while todo:
        n = todo.pop()
        if n in seen or n not in objs:
            continue
        seen[n] = None
        kind, body = objs[n]
        if n not in words_cache:
            words_cache[n] = {w.lower() for w in re.findall(r"[A-Za-z_][A-Za-z0-9_]*", strip_comments(body))}
        for w in words_cache[n]:
            if w != n and w in objs and objs[w][0] != "PROCEDURE":
                todo.append(w)
    return list(seen)


def clean_table(body: str) -> str:
    body = re.sub(r"\)\s*ON\s+\[\w+\](\s*TEXTIMAGE_ON\s+\[\w+\])?\s*$", ")", body.strip(), flags=re.I)
    body = re.sub(r"(WITH\s*\([^)]*\))\s*ON\s+\[\w+\]", r"\1", body, flags=re.I)
    return body


def uses(objs, name: str) -> set[str]:
    body = strip_comments(objs[name][1])
    words = {w.lower() for w in re.findall(r"[A-Za-z_][A-Za-z0-9_]*", body)}
    return {w for w in words if w != name and w in objs}


def ordered(objs, names: list[str]) -> list[str]:
    """Functions and views before what uses them (inline functions and views need their parts at create time)."""
    pending = set(names)
    out: list[str] = []
    while pending:
        ready = sorted(n for n in pending if not (uses(objs, n) & pending))
        if not ready:  # a cycle: take them as they come, scalar functions resolve names at run time
            ready = sorted(pending)
        out += ready
        pending -= set(ready)
    return out


SENTRY_SQL = """
IF DB_ID('SENTRY') IS NULL CREATE DATABASE SENTRY;
GO
USE SENTRY;
GO
-- The HIS users ("members") and what HIS code reads about them. Columns as HIS code uses them.
CREATE TABLE dbo.SEC_Member (
    SetupID char(6) NOT NULL, MemberID int NOT NULL, MemberName nvarchar(50) NOT NULL, MemberNameN nvarchar(50) NULL,
    LoginName varchar(50) NULL, Email varchar(100) NULL, MobileNo varchar(20) NULL, EmployeeID int NULL, IsActive bit NOT NULL DEFAULT 1,
    CONSTRAINT PK_SEC_Member PRIMARY KEY (SetupID, MemberID));
CREATE TABLE dbo.SEC_Role (SetupID char(6) NOT NULL, RoleID int NOT NULL, RoleName varchar(100) NOT NULL, IsActive bit NOT NULL DEFAULT 1,
    CONSTRAINT PK_SEC_Role PRIMARY KEY (SetupID, RoleID));
CREATE TABLE dbo.SEC_MemberRoleRelation (SetupID char(6) NOT NULL, MemberID int NOT NULL, RoleID int NOT NULL, IsActive bit NOT NULL DEFAULT 1,
    CONSTRAINT PK_SEC_MemberRoleRelation PRIMARY KEY (SetupID, MemberID, RoleID));
CREATE TABLE dbo.SEC_ProjectMemberRole (SetupID char(6) NOT NULL, ProjectID smallint NOT NULL, MemberID int NOT NULL, RoleID int NOT NULL,
    IsAllowed bit NOT NULL DEFAULT 1, CONSTRAINT PK_SEC_ProjectMemberRole PRIMARY KEY (SetupID, ProjectID, MemberID, RoleID));
CREATE TABLE dbo.SEC_MemberClinicMapping (SetupID char(6) NOT NULL, ProjectID smallint NOT NULL, MemberID int NOT NULL, ClinicID smallint NOT NULL,
    TransactionType int NOT NULL DEFAULT 0, IsActive bit NOT NULL DEFAULT 1, CONSTRAINT PK_SEC_MemberClinicMapping PRIMARY KEY (SetupID, ProjectID, MemberID, ClinicID, TransactionType));
CREATE TABLE dbo.SEC_ConsentForm (SetupID char(6) NOT NULL, ConsentID int NOT NULL, ConsentName varchar(200) NOT NULL, IsActive bit NOT NULL DEFAULT 1,
    CONSTRAINT PK_SEC_ConsentForm PRIMARY KEY (SetupID, ConsentID));
GO
"""


def er_schema(objs, defaults) -> str:
    """The ER module's tables, each only when it is not there yet, so an older dev database can be brought up to date."""
    parts = ["USE HISGENX;\nGO\n", "-- Generated by dev/his-db/build.py from the HIS schema script. Do not edit; do not commit.\n"]
    for name in ER_TABLES:
        n = name.lower()
        # The defaults go with the table: run only when it is made here.
        body = [clean_table(objs[n][1])] + [d.strip() for d in defaults.get(n, [])]
        quoted = "\n".join("EXEC(N'" + b.replace("'", "''") + "');" for b in body)
        parts.append(f"IF OBJECT_ID('dbo.{name}') IS NULL\nBEGIN\n{quoted}\nEND\nGO\n")
    return "".join(parts)


def er_only(path: Path) -> None:
    objs, defaults = index(batches(read_script(path)))
    missing = [n for n in ER_TABLES if n.lower() not in objs]
    if missing:
        sys.exit(f"Not in the HIS script: {', '.join(missing)}")
    (HERE / "generated" / "50-er-schema.sql").write_text(er_schema(objs, defaults))
    write_er_seed()


def write_er_seed() -> None:
    """60-er-seed.sql, from the tables of both generated schemas."""
    out = HERE / "generated"
    if not (out / "50-er-schema.sql").exists():
        return print("generated/50-er-schema.sql is missing: no ER test data. Run build.py --er with the HIS script.")
    tables, defaults = read_schema(out / "20-schema.sql")
    for m in re.finditer(r"EXEC\(N'(.*?)'\);$", (out / "50-er-schema.sql").read_text(), re.S | re.M):
        body = m.group(1).replace("''", "'")
        t = re.match(r"\s*CREATE TABLE \[dbo\]\.\[(\w+)\]", body, re.I)
        d = re.match(r"\s*ALTER TABLE \[dbo\]\.\[(\w+)\]", body, re.I)
        if t:
            tables[t.group(1)] = body
        elif d:
            defaults.setdefault(d.group(1), []).append(body)
    (out / "60-er-seed.sql").write_text(er_seed.build(tables, defaults))
    print(f"Wrote {out / '60-er-seed.sql'}")


def seed_only() -> None:
    """Rebuilds the test data from the generated schema, when only seed.py or er_seed.py changed."""
    schema = HERE / "generated" / "20-schema.sql"
    if not schema.exists():
        sys.exit("generated/20-schema.sql is missing. Run build.py with the HIS script first.")
    tables, defaults = read_schema(schema)
    (HERE / "generated" / "30-seed.sql").write_text(seed.build(tables, defaults))
    print(f"Wrote {HERE / 'generated' / '30-seed.sql'}")
    write_er_seed()


def read_schema(schema: Path) -> tuple[dict[str, str], dict[str, list[str]]]:
    tables: dict[str, str] = {}
    defaults: dict[str, list[str]] = {}
    for b in batches(schema.read_text()):
        m = re.match(r"\s*(?:--[^\n]*\n)*\s*CREATE TABLE \[dbo\]\.\[(\w+)\]", b)
        if m:
            tables[m.group(1)] = b.strip()
            continue
        d = re.match(r"\s*ALTER TABLE \[dbo\]\.\[(\w+)\] ADD\s+CONSTRAINT", b)
        if d:
            defaults.setdefault(d.group(1), []).append(b)
    return tables, defaults


def main() -> None:
    if sys.argv[1:] == ["--seed-only"]:
        return seed_only()
    if len(sys.argv) == 3 and sys.argv[1] == "--er":
        return er_only(Path(sys.argv[2]))
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    script = batches(read_script(Path(sys.argv[1])))
    objs, defaults = index(script)
    missing = [n for n in PROCEDURES + FUNCTIONS + TABLES + ER_TABLES if n.lower() not in objs]
    if missing:
        sys.exit(f"Not in the HIS script: {', '.join(missing)}")

    names = closure(objs, PROCEDURES + FUNCTIONS + TABLES)
    by_kind: dict[str, list[str]] = {}
    for n in names:
        by_kind.setdefault(objs[n][0], []).append(n)

    out = HERE / "generated"
    out.mkdir(exist_ok=True)
    (out / "10-sentry.sql").write_text(SENTRY_SQL)

    parts = ["IF DB_ID('HISGENX') IS NULL CREATE DATABASE HISGENX;\nGO\nUSE HISGENX;\nGO\n",
             "-- Generated by dev/his-db/build.py from the HIS schema script. Do not edit; do not commit.\n"]
    for n in sorted(by_kind.get("TYPE", [])):
        parts.append(objs[n][1].strip() + "\nGO\n")
    for n in sorted(by_kind.get("TABLE", [])):
        parts.append(clean_table(objs[n][1]) + "\nGO\n")
        for d in defaults.get(n, []):
            parts.append(d.strip() + "\nGO\n")
    for n in ordered(objs, by_kind.get("FUNCTION", []) + by_kind.get("VIEW", [])):
        parts.append(objs[n][1].strip() + "\nGO\n")
    for n in sorted(by_kind.get("PROCEDURE", [])):
        parts.append(objs[n][1].strip() + "\nGO\n")
    (out / "20-schema.sql").write_text("".join(parts))

    tables = {n: objs[n][1] for n in by_kind.get("TABLE", [])}
    table_defaults = {n: defaults.get(n, []) for n in tables}
    (out / "30-seed.sql").write_text(seed.build(tables, table_defaults))

    (out / "50-er-schema.sql").write_text(er_schema(objs, defaults))
    write_er_seed()

    counts = ", ".join(f"{len(v)} {k.lower()}s" for k, v in sorted(by_kind.items()))
    print(f"Wrote {out}: {counts}")


if __name__ == "__main__":
    main()
