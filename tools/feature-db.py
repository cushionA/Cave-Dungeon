#!/usr/bin/env python3
"""
Feature Log Database Manager
SQLite-based feature tracking for the game make pipeline.
Usage:
  python feature-db.py init                          # Initialize database
  python feature-db.py add <name> --tests <files> --impl <files> [--category system|content] [--section id] [--depends dep1 dep2]
  python feature-db.py update <name> --status <status> [--test-passed N] [--test-failed N]
  python feature-db.py get <name>                    # Get single feature
  python feature-db.py set-call-path <name> --file <JSON> # Register or replace an ordered call path
  python feature-db.py import-call-paths --file designs/call-paths.json [--create-missing-features]
  python feature-db.py check-call-path-references  # Check Git-tracked files and C# identifier references in connected steps
  python feature-db.py call-paths [name]             # Show implementation, connection, evidence and stale paths
  python feature-db.py list [--status <status>] [--section <id>]  # List features
  python feature-db.py add-asset ID FEATURE TYPE DESCRIPTION [--path PATH] [--target OBJECT COMPONENT PROPERTY]
  python feature-db.py assets [--status pending|placed]  # List assets
  python feature-db.py bind <asset_id>               # Mark asset as placed
  python feature-db.py summary                       # Overall summary
"""
import argparse
import sqlite3
import json
import sys
import os
import hashlib
import re
import subprocess
from pathlib import Path
from datetime import datetime, timezone

DB_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'feature-log.db')
PROJECT_ROOT = Path(__file__).resolve().parent.parent

CALL_PATH_STATES = {
    'implementation_status': {'implemented', 'planned'},
    'connection_status': {'connected', 'partial', 'unconnected'},
    'verification': {'unverified', 'compiled', 'logic_tested', 'runtime_tested'},
}
CALL_PATH_STEP_KINDS = {'entry', 'call', 'event', 'read', 'write', 'update', 'output'}

def get_connection():
    conn = sqlite3.connect(DB_PATH)
    conn.row_factory = sqlite3.Row
    conn.execute("PRAGMA journal_mode=WAL")
    conn.execute("PRAGMA foreign_keys=ON")
    conn.execute("""
        CREATE TABLE IF NOT EXISTS feature_call_paths (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            feature_id INTEGER NOT NULL,
            path_key TEXT NOT NULL,
            title TEXT NOT NULL,
            implementation_status TEXT NOT NULL CHECK(implementation_status IN ('implemented', 'planned')),
            connection_status TEXT NOT NULL CHECK(connection_status IN ('connected', 'partial', 'unconnected')),
            verification TEXT NOT NULL CHECK(verification IN ('unverified', 'compiled', 'logic_tested', 'runtime_tested')),
            steps_json TEXT NOT NULL,
            tests_json TEXT NOT NULL,
            notes TEXT NOT NULL,
            source_hashes_json TEXT NOT NULL,
            updated_at TEXT NOT NULL DEFAULT (datetime('now')),
            UNIQUE(feature_id, path_key),
            FOREIGN KEY (feature_id) REFERENCES features(id) ON DELETE CASCADE
        )
    """)
    conn.commit()
    return conn

def _call_path_relative(value):
    if not isinstance(value, str) or not value.strip():
        raise ValueError('Call path files must be nonempty project-relative paths')
    path = Path(value)
    if path.is_absolute() or path.drive or '..' in path.parts:
        raise ValueError(f'Call path file must stay within the project: {value}')
    return path.as_posix()


def _call_path_file(value):
    path = _call_path_relative(value)
    root = PROJECT_ROOT.resolve()
    resolved = (root / path).resolve()
    if not resolved.is_relative_to(root) or not resolved.is_file():
        raise ValueError(f'Call path file does not exist within the project: {value}')
    return resolved.relative_to(root).as_posix()

def _call_path_hash(file):
    path = PROJECT_ROOT / file
    if not path.is_file() or not path.resolve().is_relative_to(PROJECT_ROOT.resolve()):
        return None
    return hashlib.sha256(path.read_bytes()).hexdigest()

def _validate_call_path(payload, resolve_file=_call_path_file):
    if not isinstance(payload, dict):
        raise ValueError('Call path must be a JSON object')
    for field in ('key', 'title'):
        if not isinstance(payload.get(field), str) or not payload[field].strip():
            raise ValueError(f'Call path {field} must be a nonempty string')
    if 'previous_key' in payload:
        previous = payload['previous_key']
        if not isinstance(previous, str) or not previous.strip() or previous == payload['key']:
            raise ValueError('Call path previous_key must be a nonempty string different from key')
    for field, choices in CALL_PATH_STATES.items():
        if not isinstance(payload.get(field), str) or payload[field] not in choices:
            raise ValueError(f'Call path {field} must be one of {sorted(choices)}')
    if payload['implementation_status'] == 'planned' and payload['connection_status'] == 'connected':
        raise ValueError('Planned paths cannot be connected')
    steps = payload.get('steps')
    if not isinstance(steps, list) or not steps:
        raise ValueError('Call path steps must be a nonempty ordered list')
    normalized_steps = []
    for step in steps:
        if not isinstance(step, dict) or not isinstance(step.get('symbol'), str) or not step['symbol'].strip():
            raise ValueError('Each call path step needs a nonempty symbol')
        if not isinstance(step.get('kind'), str) or step['kind'] not in CALL_PATH_STEP_KINDS:
            raise ValueError(f'Call path step kind must be one of {sorted(CALL_PATH_STEP_KINDS)}')
        normalized_steps.append({'file': resolve_file(step.get('file')), 'symbol': step['symbol'], 'kind': step['kind']})
    tests = payload.get('tests', [])
    if not isinstance(tests, list):
        raise ValueError('Call path tests must be a list of project-relative paths')
    normalized_tests = [resolve_file(file) for file in tests]
    notes = payload.get('notes', '')
    if not isinstance(notes, str):
        raise ValueError('Call path notes must be a string')
    if payload['verification'] != 'unverified' and not notes.strip():
        raise ValueError('Verified paths require evidence in notes')
    if payload['verification'] in {'logic_tested', 'runtime_tested'} and not tests:
        raise ValueError('Tested paths require test files')
    hashes = payload.get('verification_hashes', {})
    if not isinstance(hashes, dict):
        raise ValueError('Call path verification_hashes must map project-relative files to SHA-256 hashes')
    normalized_hashes = {}
    for file, fingerprint in hashes.items():
        if not isinstance(fingerprint, str) or re.fullmatch(r'[0-9a-fA-F]{64}', fingerprint) is None:
            raise ValueError('Call path verification hashes must be 64 hexadecimal characters')
        normalized_file = resolve_file(file)
        if normalized_file in normalized_hashes:
            raise ValueError(f'Duplicate verification hash file: {normalized_file}')
        normalized_hashes[normalized_file] = fingerprint.lower()
    if payload['verification'] != 'unverified':
        files = {step['file'] for step in normalized_steps} | set(normalized_tests)
        missing = sorted(files - normalized_hashes.keys())
        if missing:
            raise ValueError(f'Verified call paths require verification hashes for: {", ".join(missing)}')
    return {**payload, 'steps': normalized_steps, 'tests': normalized_tests, 'notes': notes,
            'verification_hashes': normalized_hashes}

def _upsert_call_path(conn, feature_id, payload):
    if 'previous_key' in payload:
        # Keep the original row even if an older importer also created the new key.
        conn.execute('UPDATE OR REPLACE feature_call_paths SET path_key=? WHERE feature_id=? AND path_key=?',
                     (payload['key'], feature_id, payload['previous_key']))
    conn.execute("""
            INSERT INTO feature_call_paths (
                feature_id, path_key, title, implementation_status, connection_status, verification,
                steps_json, tests_json, notes, source_hashes_json)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            ON CONFLICT(feature_id, path_key) DO UPDATE SET
                title=excluded.title, implementation_status=excluded.implementation_status,
                connection_status=excluded.connection_status, verification=excluded.verification,
                steps_json=excluded.steps_json, tests_json=excluded.tests_json,
                notes=excluded.notes, source_hashes_json=excluded.source_hashes_json,
                updated_at=datetime('now')
        """, (feature_id, payload['key'], payload['title'], payload['implementation_status'],
              payload['connection_status'], payload['verification'], json.dumps(payload['steps'], ensure_ascii=False),
              json.dumps(payload['tests'], ensure_ascii=False), payload['notes'], json.dumps(payload['verification_hashes'])))

def set_call_path(name, payload):
    payload = _validate_call_path(payload)
    conn = get_connection()
    try:
        feature = conn.execute('SELECT id FROM features WHERE name=?', (name,)).fetchone()
        if feature is None:
            raise ValueError(f"Feature '{name}' not found")
        with conn:
            _upsert_call_path(conn, feature['id'], payload)
    finally:
        conn.close()
    print(f"Registered call path: {name}/{payload['key']}")

def _validate_call_path_manifest(entries, resolve_file):
    if not isinstance(entries, list) or not entries:
        raise ValueError('Call path manifest must be a nonempty list of feature/path objects')
    validated = []
    seen = set()
    for entry in entries:
        if not isinstance(entry, dict) or not isinstance(entry.get('feature'), str) or not entry['feature'].strip():
            raise ValueError('Each manifest entry requires a feature name and path object')
        payload = _validate_call_path(entry.get('path'), resolve_file)
        for key in (payload['key'], payload.get('previous_key')):
            if key is None:
                continue
            identity = (entry['feature'], key)
            if identity in seen:
                raise ValueError(f'Duplicate call path in manifest: {identity[0]}/{identity[1]}')
            seen.add(identity)
        validated.append((entry['feature'], payload))
    return validated


def import_call_paths(entries, *, create_missing_features=False):
    validated = _validate_call_path_manifest(entries, _call_path_file)
    feature_names = dict.fromkeys(name for name, _ in validated)
    conn = get_connection()
    try:
        with conn:
            if create_missing_features:
                conn.executemany(
                    'INSERT INTO features(name) SELECT ? WHERE NOT EXISTS (SELECT 1 FROM features WHERE name=?)',
                    ((name, name) for name in feature_names),
                )
            feature_ids = {}
            for name in feature_names:
                feature = conn.execute('SELECT id FROM features WHERE name=?', (name,)).fetchone()
                if feature is None:
                    raise ValueError(f"Feature '{name}' not found")
                feature_ids[name] = feature['id']
            for name, payload in validated:
                _upsert_call_path(conn, feature_ids[name], payload)
    finally:
        conn.close()
    print(f'Registered {len(validated)} call paths')

def check_call_path_references():
    manifest = PROJECT_ROOT / 'designs/call-paths.json'
    entries = _validate_call_path_manifest(json.loads(manifest.read_text(encoding='utf-8-sig')), _call_path_relative)
    try:
        tracked_output = subprocess.check_output(
            ['git', 'ls-files', '--cached', '-z'], cwd=PROJECT_ROOT, stderr=subprocess.PIPE, encoding='utf-8',
        )
    except subprocess.CalledProcessError as error:
        raise ValueError(f'Could not list Git tracked files: {error.stderr.strip()}') from error
    tracked = set(tracked_output.split('\0'))
    connected = 0
    missing = []
    for name, payload in entries:
        if payload['implementation_status'] != 'implemented' or payload['connection_status'] != 'connected':
            continue
        connected += 1
        files = {step['file'] for step in payload['steps']} | set(payload['tests'])
        for file in sorted(files):
            if file not in tracked or not (PROJECT_ROOT / file).is_file():
                missing.append(f"{name}/{payload['key']}: {file}")
    if missing:
        raise ValueError('Connected call paths reference files missing from the Git checkout:\n' + '\n'.join(missing))
    unknown = []
    identifiers_by_source = {}
    for name, payload in entries:
        if payload['implementation_status'] != 'implemented' or payload['connection_status'] != 'connected':
            continue
        for step in payload['steps']:
            for symbol in _missing_step_identifiers(step, tracked, identifiers_by_source):
                unknown.append(f"{name}/{payload['key']}: {step['file']} has no {symbol}")
    if unknown:
        raise ValueError('Connected call path steps name identifiers missing from tracked C# source:\n' + '\n'.join(unknown))
    print(f'Checked references for {connected} connected call paths')


_CALL_PATH_DOTTED_NAME = re.compile(r'[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*')
_CSHARP_REFERENCE_TOKENS = re.compile(
    r'''
      //[^\r\n]*
    | /\*[\s\S]*?\*/
    | (?:\$@|@\$|@)"(?:[^"]|"")*"
    | \$*(?P<raw_quotes>"{3,})(?!")[\s\S]*?(?<!")(?P=raw_quotes)(?!")
    | \$?"(?:[^"\\\r\n]|\\[^\r\n])*"
    | '(?:[^'\\\r\n]|\\[^\r\n])*'
    | (?P<identifier>\b[A-Za-z_]\w*\b)
    ''',
    re.VERBOSE,
)


def _missing_step_identifiers(step, tracked, identifiers_by_source):
    """C# の段の末尾識別子を対象ファイルと同じ基本名の追跡済み分割ファイルで探す。

    宣言と参照の両方を拾う。型とメンバーの解決は C# コンパイラが担う。
    """
    file = step['file']
    if not file.endswith('.cs'):
        return []
    path = PROJECT_ROOT / file
    base_file = path.with_name(path.name.split('.')[0] + '.cs')
    if base_file not in identifiers_by_source:
        identifiers = set()
        partials = path.parent.glob(f'{base_file.stem}.*.cs')
        for source in (base_file, *partials):
            if source.relative_to(PROJECT_ROOT).as_posix() not in tracked or not source.is_file():
                continue
            text = source.read_text(encoding='utf-8-sig')
            identifiers.update(
                token['identifier'] for token in _CSHARP_REFERENCE_TOKENS.finditer(text)
                if token.lastgroup == 'identifier'
            )
        identifiers_by_source[base_file] = identifiers

    identifiers = identifiers_by_source[base_file]
    missing = []
    for part in step['symbol'].split(' / '):
        part = part.strip()
        if _CALL_PATH_DOTTED_NAME.fullmatch(part) is None or part == path.stem:
            continue
        if part.rsplit('.', 1)[-1] not in identifiers:
            missing.append(part)
    return missing


def _read_call_paths(conn, name=None):
    query = 'SELECT p.*, f.name AS feature_name FROM feature_call_paths p JOIN features f ON f.id=p.feature_id'
    params = []
    if name is not None:
        if conn.execute('SELECT 1 FROM features WHERE name=?', (name,)).fetchone() is None:
            raise ValueError(f"Feature '{name}' not found")
        query += ' WHERE f.name=?'
        params.append(name)
    query += ' ORDER BY f.name, p.path_key'
    result = []
    for row in conn.execute(query, params):
        hashes = json.loads(row['source_hashes_json'])
        changed = [file for file, fingerprint in hashes.items() if _call_path_hash(file) != fingerprint]
        result.append({
            'feature': row['feature_name'], 'key': row['path_key'], 'title': row['title'],
            'implementation_status': row['implementation_status'], 'connection_status': row['connection_status'],
            'verification': row['verification'], 'verification_current': not changed and row['verification'] != 'unverified',
            'verification_hashes': hashes,
            'steps': json.loads(row['steps_json']), 'tests': json.loads(row['tests_json']),
            'notes': row['notes'], 'updated_at': row['updated_at'], 'stale': bool(changed), 'changed_files': changed,
        })
    return result

def list_call_paths(name=None):
    conn = get_connection()
    try:
        result = _read_call_paths(conn, name)
    finally:
        conn.close()
    print(json.dumps(result, indent=2, ensure_ascii=False))

def _migrate_features_table(conn):
    """Add new columns to existing features table if they don't exist."""
    cursor = conn.execute("PRAGMA table_info(features)")
    existing_columns = {row[1] for row in cursor.fetchall()}
    migrations = [
        ("category", "TEXT CHECK(category IN ('system', 'content'))"),
        ("section_id", "TEXT"),
        ("dependencies", "TEXT"),
    ]
    for col_name, col_def in migrations:
        if col_name not in existing_columns:
            conn.execute(f"ALTER TABLE features ADD COLUMN {col_name} {col_def}")
    conn.commit()

def init_db():
    conn = get_connection()
    conn.executescript("""
        CREATE TABLE IF NOT EXISTS features (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT UNIQUE NOT NULL,
            created_at TEXT NOT NULL DEFAULT (datetime('now')),
            updated_at TEXT NOT NULL DEFAULT (datetime('now')),
            status TEXT NOT NULL DEFAULT 'in_progress' CHECK(status IN ('in_progress', 'complete', 'failed')),
            category TEXT CHECK(category IN ('system', 'content')),
            section_id TEXT,
            dependencies TEXT,
            tests_passed INTEGER NOT NULL DEFAULT 0,
            tests_failed INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS feature_files (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            feature_id INTEGER NOT NULL,
            file_path TEXT NOT NULL,
            file_type TEXT NOT NULL CHECK(file_type IN ('test', 'implementation')),
            FOREIGN KEY (feature_id) REFERENCES features(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS pending_assets (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            asset_id TEXT UNIQUE NOT NULL,
            feature_id INTEGER NOT NULL,
            asset_type TEXT NOT NULL,
            description TEXT NOT NULL,
            format TEXT,
            priority TEXT DEFAULT 'medium' CHECK(priority IN ('high', 'medium', 'low')),
            expected_path TEXT,
            target_gameobject TEXT,
            target_component TEXT,
            target_property TEXT,
            status TEXT NOT NULL DEFAULT 'pending' CHECK(status IN ('pending', 'placed')),
            placed_at TEXT,
            FOREIGN KEY (feature_id) REFERENCES features(id) ON DELETE CASCADE
        );
    """)
    conn.commit()
    _migrate_features_table(conn)
    conn.close()
    print("Database initialized at", DB_PATH)

def add_feature(name, tests=None, impl=None, assets=None, category=None, section_id=None, dependencies=None):
    conn = get_connection()
    try:
        deps_json = json.dumps(dependencies) if dependencies else None
        conn.execute(
            "INSERT INTO features (name, category, section_id, dependencies) VALUES (?, ?, ?, ?)",
            (name, category, section_id, deps_json)
        )
        feature_id = conn.execute("SELECT id FROM features WHERE name=?", (name,)).fetchone()['id']

        if tests:
            for t in tests:
                conn.execute("INSERT INTO feature_files (feature_id, file_path, file_type) VALUES (?, ?, 'test')", (feature_id, t))
        if impl:
            for i in impl:
                conn.execute("INSERT INTO feature_files (feature_id, file_path, file_type) VALUES (?, ?, 'implementation')", (feature_id, i))

        conn.commit()
        print(f"Added feature: {name} (id={feature_id})")
    except sqlite3.IntegrityError:
        print(f"Error: Feature '{name}' already exists", file=sys.stderr)
        sys.exit(1)
    finally:
        conn.close()

def update_feature(name, status=None, tests_passed=None, tests_failed=None):
    conn = get_connection()
    updates = ["updated_at = datetime('now')"]
    params = []

    if status:
        updates.append("status = ?")
        params.append(status)
    if tests_passed is not None:
        updates.append("tests_passed = ?")
        params.append(int(tests_passed))
    if tests_failed is not None:
        updates.append("tests_failed = ?")
        params.append(int(tests_failed))

    params.append(name)
    result = conn.execute(f"UPDATE features SET {', '.join(updates)} WHERE name = ?", params)
    conn.commit()

    if result.rowcount == 0:
        print(f"Error: Feature '{name}' not found", file=sys.stderr)
        sys.exit(1)
    else:
        print(f"Updated feature: {name}")
    conn.close()

def get_feature(name):
    conn = get_connection()
    feature = conn.execute("SELECT * FROM features WHERE name=?", (name,)).fetchone()
    if not feature:
        print(f"Error: Feature '{name}' not found", file=sys.stderr)
        sys.exit(1)

    files = conn.execute("SELECT file_path, file_type FROM feature_files WHERE feature_id=?", (feature['id'],)).fetchall()
    assets = conn.execute("SELECT * FROM pending_assets WHERE feature_id=?", (feature['id'],)).fetchall()

    deps_raw = feature['dependencies']
    deps = json.loads(deps_raw) if deps_raw else []
    call_paths = _read_call_paths(conn, name)
    result = {
        "name": feature['name'],
        "status": feature['status'],
        "category": feature['category'],
        "section_id": feature['section_id'],
        "dependencies": deps,
        "created_at": feature['created_at'],
        "updated_at": feature['updated_at'],
        "tests_passed": feature['tests_passed'],
        "tests_failed": feature['tests_failed'],
        "tests": [f['file_path'] for f in files if f['file_type'] == 'test'],
        "implementation": [f['file_path'] for f in files if f['file_type'] == 'implementation'],
        "pending_assets": [dict(a) for a in assets],
        "call_path_registration": 'registered' if call_paths else 'unregistered',
        "call_paths": call_paths,
    }
    print(json.dumps(result, indent=2, ensure_ascii=False))
    conn.close()

def list_features(status=None, section=None):
    conn = get_connection()
    query = "SELECT * FROM features WHERE 1=1"
    params = []
    if status:
        query += " AND status=?"
        params.append(status)
    if section:
        query += " AND section_id=?"
        params.append(section)
    query += " ORDER BY created_at DESC"
    features = conn.execute(query, params).fetchall()

    if not features:
        print("No features found.")
        conn.close()
        return

    print(f"{'Name':<30} {'Status':<15} {'Category':<10} {'Section':<12} {'Tests':>12} {'Paths':<16} {'Created':<20}")
    print("-" * 99)
    for f in features:
        tests_str = f"{f['tests_passed']}P/{f['tests_failed']}F"
        cat = f['category'] or '-'
        sec = f['section_id'] or '-'
        paths = _read_call_paths(conn, f['name'])
        path_status = f"{len(paths)} registered" if paths else 'unregistered'
        if any(path['stale'] for path in paths):
            path_status += '*'
        print(f"{f['name']:<30} {f['status']:<15} {cat:<10} {sec:<12} {tests_str:>12} {path_status:<16} {f['created_at']:<20}")
    conn.close()

def list_assets(status=None):
    conn = get_connection()
    query = """
        SELECT pa.*, f.name as feature_name
        FROM pending_assets pa
        JOIN features f ON pa.feature_id = f.id
    """
    params = []
    if status:
        query += " WHERE pa.status = ?"
        params.append(status)
    query += " ORDER BY pa.priority DESC, pa.asset_id"

    assets = conn.execute(query, params).fetchall()

    if not assets:
        print("No assets found.")
        conn.close()
        return

    print(f"{'ID':<8} {'Type':<12} {'Status':<10} {'Priority':<10} {'Feature':<20} {'Description'}")
    print("-" * 90)
    for a in assets:
        print(f"{a['asset_id']:<8} {a['asset_type']:<12} {a['status']:<10} {a['priority']:<10} {a['feature_name']:<20} {a['description']}")
        path = a["expected_path"]
        target = [a["target_gameobject"], a["target_component"], a["target_property"]]
        if path:
            availability = 'ready' if (PROJECT_ROOT / path).is_file() else 'missing'
            print(f"  File: {path} ({availability})")
        print("  Target: " + (" / ".join(part or "?" for part in target) if any(target) else "(unspecified)"))

    pending = sum(1 for a in assets if a['status'] == 'pending')
    placed = sum(1 for a in assets if a['status'] == 'placed')
    print(f"\nTotal: {len(assets)} | Pending: {pending} | Placed: {placed}")
    conn.close()

def add_asset(asset_id, feature_name, asset_type, description, format_str=None, priority='medium',
              expected_path=None, target_go=None, target_comp=None, target_prop=None):
    conn = get_connection()
    feature = conn.execute("SELECT id FROM features WHERE name=?", (feature_name,)).fetchone()
    if not feature:
        print(f"Error: Feature '{feature_name}' not found", file=sys.stderr)
        sys.exit(1)

    try:
        conn.execute("""
            INSERT INTO pending_assets (asset_id, feature_id, asset_type, description, format, priority,
                                        expected_path, target_gameobject, target_component, target_property)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """, (asset_id, feature['id'], asset_type, description, format_str, priority,
              expected_path, target_go, target_comp, target_prop))
        conn.commit()
        print(f"Added asset: {asset_id}")
    except sqlite3.IntegrityError:
        print(f"Error: Asset '{asset_id}' already exists", file=sys.stderr)
        sys.exit(1)
    finally:
        conn.close()

def bind_asset(asset_id):
    conn = get_connection()
    result = conn.execute("""
        UPDATE pending_assets SET status='placed', placed_at=datetime('now') WHERE asset_id=?
    """, (asset_id,))
    conn.commit()
    if result.rowcount == 0:
        print(f"Error: Asset '{asset_id}' not found", file=sys.stderr)
        sys.exit(1)
    else:
        print(f"Bound asset: {asset_id}")
    conn.close()

def summary():
    conn = get_connection()
    total = conn.execute("SELECT COUNT(*) as c FROM features").fetchone()['c']
    complete = conn.execute("SELECT COUNT(*) as c FROM features WHERE status='complete'").fetchone()['c']
    in_progress = conn.execute("SELECT COUNT(*) as c FROM features WHERE status='in_progress'").fetchone()['c']
    failed = conn.execute("SELECT COUNT(*) as c FROM features WHERE status='failed'").fetchone()['c']

    total_passed = conn.execute("SELECT COALESCE(SUM(tests_passed),0) as c FROM features").fetchone()['c']
    total_failed_tests = conn.execute("SELECT COALESCE(SUM(tests_failed),0) as c FROM features").fetchone()['c']

    pending_assets = conn.execute("SELECT COUNT(*) as c FROM pending_assets WHERE status='pending'").fetchone()['c']
    placed_assets = conn.execute("SELECT COUNT(*) as c FROM pending_assets WHERE status='placed'").fetchone()['c']

    # Category breakdown
    cat_rows = conn.execute("""
        SELECT category, status, COUNT(*) as c FROM features
        GROUP BY category, status
    """).fetchall()
    cat_stats = {}
    for row in cat_rows:
        cat = row['category'] or 'uncategorized'
        if cat not in cat_stats:
            cat_stats[cat] = {'complete': 0, 'in_progress': 0, 'failed': 0}
        cat_stats[cat][row['status']] = row['c']

    print("=== Pipeline Summary ===")
    print(f"Features: {total} total | {complete} complete | {in_progress} in progress | {failed} failed")
    if cat_stats:
        parts = []
        for cat in ('system', 'content', 'uncategorized'):
            if cat in cat_stats:
                s = cat_stats[cat]
                parts.append(f"  {cat}: {s['complete']} complete, {s['in_progress']} in progress, {s['failed']} failed")
        if parts:
            print("By category:")
            for p in parts:
                print(p)
    print(f"Tests: {total_passed} passed | {total_failed_tests} failed")
    print(f"Assets: {pending_assets} pending | {placed_assets} placed")
    paths = _read_call_paths(conn)
    registered = len({path['feature'] for path in paths})
    stale = sum(path['stale'] for path in paths)
    print(f"Call paths: {len(paths)} total | {registered} registered features | {total - registered} unregistered features | {stale} stale")
    conn.close()

def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    cmd = sys.argv[1]

    if cmd == 'init':
        init_db()
    elif cmd == 'add':
        if len(sys.argv) < 3:
            print("Usage: feature-db.py add <name> [--tests f1 f2] [--impl f1 f2] [--category system|content] [--section id] [--depends dep1 dep2]")
            sys.exit(1)
        name = sys.argv[2]
        tests, impl, depends = [], [], []
        category, section = None, None
        i = 3
        while i < len(sys.argv):
            if sys.argv[i] == '--tests':
                i += 1
                while i < len(sys.argv) and not sys.argv[i].startswith('--'):
                    tests.append(sys.argv[i])
                    i += 1
            elif sys.argv[i] == '--impl':
                i += 1
                while i < len(sys.argv) and not sys.argv[i].startswith('--'):
                    impl.append(sys.argv[i])
                    i += 1
            elif sys.argv[i] == '--category' and i+1 < len(sys.argv):
                category = sys.argv[i+1]; i += 2
            elif sys.argv[i] == '--section' and i+1 < len(sys.argv):
                section = sys.argv[i+1]; i += 2
            elif sys.argv[i] == '--depends':
                i += 1
                while i < len(sys.argv) and not sys.argv[i].startswith('--'):
                    depends.append(sys.argv[i])
                    i += 1
            else:
                i += 1
        add_feature(name, tests, impl, category=category, section_id=section, dependencies=depends if depends else None)
    elif cmd == 'update':
        if len(sys.argv) < 3:
            print("Usage: feature-db.py update <name> --status <status> [--test-passed N] [--test-failed N]")
            sys.exit(1)
        name = sys.argv[2]
        status, tp, tf = None, None, None
        i = 3
        while i < len(sys.argv):
            if sys.argv[i] == '--status' and i+1 < len(sys.argv):
                status = sys.argv[i+1]; i += 2
            elif sys.argv[i] == '--test-passed' and i+1 < len(sys.argv):
                tp = sys.argv[i+1]; i += 2
            elif sys.argv[i] == '--test-failed' and i+1 < len(sys.argv):
                tf = sys.argv[i+1]; i += 2
            else:
                i += 1
        update_feature(name, status, tp, tf)
    elif cmd == 'get':
        get_feature(sys.argv[2])
    elif cmd == 'set-call-path':
        if len(sys.argv) != 5 or sys.argv[3] != '--file':
            raise ValueError('Usage: feature-db.py set-call-path <feature> --file <JSON>')
        with open(sys.argv[4], encoding='utf-8-sig') as payload_file:
            set_call_path(sys.argv[2], json.load(payload_file))
    elif cmd == 'call-paths':
        if len(sys.argv) > 3:
            raise ValueError('Usage: feature-db.py call-paths [feature]')
        list_call_paths(sys.argv[2] if len(sys.argv) == 3 else None)
    elif cmd == 'import-call-paths':
        options = sys.argv[4:]
        if len(sys.argv) < 4 or sys.argv[2] != '--file' or options not in ([], ['--create-missing-features']):
            raise ValueError('Usage: feature-db.py import-call-paths --file <JSON> [--create-missing-features]')
        with open(sys.argv[3], encoding='utf-8-sig') as manifest_file:
            import_call_paths(json.load(manifest_file), create_missing_features=bool(options))
    elif cmd == 'check-call-path-references':
        if len(sys.argv) != 2:
            raise ValueError('Usage: feature-db.py check-call-path-references')
        check_call_path_references()
    elif cmd == 'list':
        status, section = None, None
        i = 2
        while i < len(sys.argv):
            if sys.argv[i] == '--status' and i+1 < len(sys.argv):
                status = sys.argv[i+1]; i += 2
            elif sys.argv[i] == '--section' and i+1 < len(sys.argv):
                section = sys.argv[i+1]; i += 2
            else:
                i += 1
        list_features(status, section)
    elif cmd == 'assets':
        status = sys.argv[3] if len(sys.argv) > 3 and sys.argv[2] == '--status' else None
        list_assets(status)
    elif cmd == 'add-asset':
        parser = argparse.ArgumentParser(prog="feature-db.py add-asset")
        parser.add_argument("id")
        parser.add_argument("feature")
        parser.add_argument("type")
        parser.add_argument("description")
        parser.add_argument("--priority", choices=("high", "medium", "low"), default="medium")
        parser.add_argument("--path")
        parser.add_argument("--format")
        parser.add_argument("--target", nargs=3, metavar=("OBJECT", "COMPONENT", "PROPERTY"))
        args = parser.parse_args(sys.argv[2:])
        add_asset(args.id, args.feature, args.type, args.description, args.format, args.priority,
                  args.path, *(args.target or (None, None, None)))
    elif cmd == 'bind':
        bind_asset(sys.argv[2])
    elif cmd == 'summary':
        summary()
    else:
        print(f"Unknown command: {cmd}")
        print(__doc__)
        sys.exit(1)

if __name__ == '__main__':
    try:
        main()
    except (ValueError, OSError) as error:
        print(f'Error: {error}', file=sys.stderr)
        sys.exit(1)
