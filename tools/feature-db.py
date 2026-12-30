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
  python feature-db.py call-paths [name] [--changed-only]  # List paths or review source and test changes
  python feature-db.py list [--status <status>] [--section <id>]  # List features
  python feature-db.py add-asset ID FEATURE TYPE DESCRIPTION [--path PATH] [--placeholder PATH]
                       [--target OBJECT COMPONENT PROPERTY] [--target-file PATH]
  python feature-db.py assets [--status pending|placed]  # List assets
  python feature-db.py bind <asset_id>               # Mark asset as placed
  python feature-db.py import-assets --file designs/asset-manifest.json [--create-missing-features]
  python feature-db.py resync-asset <asset_id> --insert-only  # Refuse to overwrite a different local row
  python feature-db.py resync-asset <asset_id>       # Replace one local row exactly from the shared manifest
  python feature-db.py resync-asset <asset_id>-ref-N --remove-reverted-ref  # Remove a reverted local extra slot
  python feature-db.py export-assets [--file designs/asset-manifest.json]  # Add local DB assets to the manifest
  python feature-db.py check-asset-manifest          # Report placeholders that the manifest does not list

designs/asset-manifest.json is the shared list of assets. add-asset and bind update it together with the DB.
  python feature-db.py summary                       # Overall summary
"""
import argparse
import collections
import functools
import importlib.util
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

ASSET_MANIFEST = Path('designs') / 'asset-manifest.json'
ASSET_STATUSES = ('pending', 'placed')
ASSET_PRIORITIES = ('high', 'medium', 'low')
ASSET_FIELDS = ('id', 'feature', 'type', 'description', 'priority', 'format', 'path', 'placeholder', 'target', 'status', 'binding')
ASSET_TARGET_FIELDS = ('file', 'object', 'component', 'property')
ASSET_ADDED_COLUMNS = ('placeholder', 'target_file', 'binding_json')
OBJECT_PLACEHOLDER_PREFIX = '[PLACEHOLDER]'
UNITY_CONTAINER_SUFFIXES = ('.unity', '.prefab')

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
    _migrate_pending_assets(conn)
    conn.commit()
    return conn


def _migrate_pending_assets(conn):
    """Add the manifest columns to an asset table created by an older version."""
    columns = {row[1] for row in conn.execute('PRAGMA table_info(pending_assets)')}
    if columns:
        for column in ASSET_ADDED_COLUMNS:
            if column not in columns:
                conn.execute(f'ALTER TABLE pending_assets ADD COLUMN {column} TEXT')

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


def _feature_ids(conn, names, create_missing_features):
    names = list(dict.fromkeys(names))
    if create_missing_features:
        conn.executemany(
            'INSERT INTO features(name) SELECT ? WHERE NOT EXISTS (SELECT 1 FROM features WHERE name=?)',
            ((name, name) for name in names),
        )
    feature_ids = {}
    for name in names:
        feature = conn.execute('SELECT id FROM features WHERE name=?', (name,)).fetchone()
        if feature is None:
            raise ValueError(f"Feature '{name}' not found")
        feature_ids[name] = feature[0]
    return feature_ids


def import_call_paths(entries, *, create_missing_features=False):
    validated = _validate_call_path_manifest(entries, _call_path_file)
    conn = get_connection()
    try:
        with conn:
            feature_ids = _feature_ids(conn, (name for name, _ in validated), create_missing_features)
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
        steps = json.loads(row['steps_json'])
        tests = json.loads(row['tests_json'])
        implementation = {step['file'] for step in steps}
        result.append({
            'feature': row['feature_name'], 'key': row['path_key'], 'title': row['title'],
            'implementation_status': row['implementation_status'], 'connection_status': row['connection_status'],
            'verification': row['verification'], 'verification_current': not changed and row['verification'] != 'unverified',
            'verification_hashes': hashes,
            'steps': steps, 'tests': tests,
            'changed_implementation': [file for file in changed if file in implementation],
            'changed_tests': [file for file in changed if file in tests],
            'changed_related': [file for file in changed if file not in implementation and file not in tests],
            'notes': row['notes'], 'updated_at': row['updated_at'], 'stale': bool(changed), 'changed_files': changed,
        })
    return result

def list_call_paths(name=None, *, changed_only=False):
    conn = get_connection()
    try:
        result = _read_call_paths(conn, name)
        if changed_only:
            fields = ('feature', 'key', 'title', 'verification', 'verification_current',
                      'changed_implementation', 'changed_tests', 'changed_related', 'changed_files')
            result = [{key: path[key] for key in fields} for path in result if path['stale']]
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
            placeholder TEXT,
            target_file TEXT,
            target_gameobject TEXT,
            target_component TEXT,
            target_property TEXT,
            binding_json TEXT,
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
    query += " ORDER BY CASE pa.priority WHEN 'high' THEN 0 WHEN 'medium' THEN 1 ELSE 2 END, pa.asset_id"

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
        if a["placeholder"]:
            print(f"  Placeholder: {a['placeholder']}")
        print("  Target: " + (" / ".join(part or "?" for part in target) if any(target) else "(unspecified)"))
        if a["target_file"]:
            print(f"  In: {a['target_file']}")
        if a["binding_json"]:
            binding = json.loads(a["binding_json"])
            print(f"  Reference: {binding['guid']} / {binding['localId']}")

    pending = sum(1 for a in assets if a['status'] == 'pending')
    placed = sum(1 for a in assets if a['status'] == 'placed')
    print(f"\nTotal: {len(assets)} | Pending: {pending} | Placed: {placed}")
    conn.close()

def add_asset(asset_id, feature_name, asset_type, description, format_str=None, priority='medium',
              expected_path=None, target_go=None, target_comp=None, target_prop=None,
              placeholder=None, target_file=None):
    # Checked before anything is written, so that a value the manifest would refuse never reaches the database.
    asset = _asset_entry((asset_id, feature_name, asset_type, description, priority, format_str, expected_path,
                          placeholder, target_file, target_go, target_comp, target_prop, None, 'pending'))
    target = asset.get('target', {})
    conn = get_connection()
    try:
        feature = conn.execute("SELECT id FROM features WHERE name=?", (feature_name,)).fetchone()
        if not feature:
            print(f"Error: Feature '{feature_name}' not found", file=sys.stderr)
            sys.exit(1)
        if any(entry['id'] == asset_id for entry in _read_asset_manifest(asset_manifest_path())):
            print(f"Error: Asset '{asset_id}' is already in {ASSET_MANIFEST.as_posix()}. "
                  "Run import-assets to load the shared list.", file=sys.stderr)
            sys.exit(1)
        with conn:
            conn.execute("""
                INSERT INTO pending_assets (asset_id, feature_id, asset_type, description, format, priority,
                                            expected_path, placeholder, target_file,
                                            target_gameobject, target_component, target_property)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """, (asset_id, feature['id'], asset_type, description, asset.get('format'), asset['priority'],
                  asset.get('path'), asset.get('placeholder'), target.get('file'), target.get('object'),
                  target.get('component'), target.get('property')))
        _sync_committed_assets(conn, [asset_id])
        print(f"Added asset: {asset_id}")
    except sqlite3.IntegrityError:
        print(f"Error: Asset '{asset_id}' already exists", file=sys.stderr)
        sys.exit(1)
    finally:
        conn.close()

def bind_asset(asset_id):
    conn = get_connection()
    try:
        _database_assets(conn, [asset_id])  # A row the manifest would refuse stops here, before the binding.
        with conn:
            result = conn.execute("""
                UPDATE pending_assets SET status='placed', placed_at=datetime('now') WHERE asset_id=?
            """, (asset_id,))
            if result.rowcount == 0:
                print(f"Error: Asset '{asset_id}' not found. "
                      f"Run import-assets if it is listed in {ASSET_MANIFEST.as_posix()}.", file=sys.stderr)
                sys.exit(1)
        _sync_committed_assets(conn, [asset_id])
        print(f"Bound asset: {asset_id}")
    finally:
        conn.close()


def asset_manifest_path(root=None):
    return Path(PROJECT_ROOT if root is None else root) / ASSET_MANIFEST


def _asset_text(value, label):
    if value is None:
        return None
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f'Asset {label} must be a nonempty string when present')
    return value


def _asset_path(value, label):
    value = _asset_text(value, label)
    if value is None:
        return None
    path = Path(value)
    if path.is_absolute() or path.drive or '..' in path.parts:
        raise ValueError(f'Asset {label} must be a project-relative path: {value}')
    return path.as_posix()


def _validate_asset(entry):
    """Return the entry in manifest form: fixed key order, absent values omitted."""
    if not isinstance(entry, dict):
        raise ValueError('Each asset must be a JSON object')
    unknown = sorted(set(entry) - set(ASSET_FIELDS))
    if unknown:
        raise ValueError(f'Unknown asset fields: {", ".join(unknown)}')
    asset = {}
    for field in ('id', 'feature', 'type', 'description'):
        if _asset_text(entry.get(field), field) is None:
            raise ValueError(f'Asset {field} must be a nonempty string')
        asset[field] = entry[field]
    asset['priority'] = entry.get('priority', 'medium')
    if asset['priority'] not in ASSET_PRIORITIES:
        raise ValueError(f'Asset priority must be one of {list(ASSET_PRIORITIES)}: {asset["id"]}')
    values = {'format': _asset_text(entry.get('format'), 'format'),
              'path': _asset_path(entry.get('path'), 'path'),
              'placeholder': _asset_path(entry.get('placeholder'), 'placeholder')}
    asset.update((field, value) for field, value in values.items() if value is not None)
    target = entry.get('target')
    if target is not None:
        if not isinstance(target, dict) or not set(target) <= set(ASSET_TARGET_FIELDS):
            raise ValueError(f'Asset target must be an object with {list(ASSET_TARGET_FIELDS)}: {asset["id"]}')
        parts = {'file': _asset_path(target.get('file'), 'target file')}
        parts.update((field, _asset_text(target.get(field), f'target {field}')) for field in ASSET_TARGET_FIELDS[1:])
        parts = {field: value for field, value in parts.items() if value is not None}
        if parts:
            asset['target'] = parts
    if entry.get('status') not in ASSET_STATUSES:
        raise ValueError(f'Asset status must be one of {list(ASSET_STATUSES)}: {asset["id"]}')
    asset['status'] = entry['status']
    if 'binding' in entry:
        binding = entry['binding']
        if (asset['status'] != 'placed' or 'path' not in asset
                or set(asset.get('target', {})) != set(ASSET_TARGET_FIELDS)
                or not isinstance(binding, dict) or set(binding) != {'guid', 'localId', 'assetHash', 'targetHash'}
                or type(binding['localId']) is not int or binding['localId'] == 0
                or not -(2**63) <= binding['localId'] < 2**63
                or any(not isinstance(binding[key], str) or not re.fullmatch(f'[0-9a-f]{{{length}}}', binding[key])
                       for key, length in (('guid', 32), ('assetHash', 64), ('targetHash', 64)))):
            raise ValueError(f"Invalid binding for asset {asset['id']}: expected a placed path, complete target, "
                             "GUID, signed 64-bit localId and SHA-256 assetHash/targetHash")
        asset['binding'] = binding
    return asset


def _validate_asset_manifest(entries):
    if not isinstance(entries, list):
        raise ValueError('Asset manifest must be a list of asset objects')
    assets = [_validate_asset(entry) for entry in entries]
    seen = set()
    for asset in assets:
        if asset['id'] in seen:
            raise ValueError(f"Duplicate asset in manifest: {asset['id']}")
        seen.add(asset['id'])
    return assets


def _read_asset_manifest(path):
    if not path.is_file():
        return []
    with open(path, encoding='utf-8-sig') as manifest_file:
        return _validate_asset_manifest(json.load(manifest_file))


def _write_asset_manifest(path, assets):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + '.tmp')
    with open(temporary, 'w', encoding='utf-8', newline='\n') as manifest_file:
        manifest_file.write(json.dumps(assets, ensure_ascii=False, indent=2) + '\n')
    os.replace(temporary, path)


def _blank_as_absent(value):
    """Older versions stored an empty string for an omitted optional value."""
    return None if isinstance(value, str) and not value.strip() else value


def _asset_entry(row):
    """Return a database row, or add-asset input in the same column order, in manifest form."""
    asset_id, feature, asset_type, description, priority, *optional, binding, status = row
    format_str, path, placeholder, *target = (_blank_as_absent(value) for value in optional)
    return _validate_asset({
        'id': asset_id, 'feature': feature, 'type': asset_type, 'description': description,
        'priority': priority or 'medium', 'format': format_str, 'path': path, 'placeholder': placeholder,
        'target': dict(zip(ASSET_TARGET_FIELDS, target)), 'status': status,
        **({'binding': json.loads(binding)} if binding is not None else {}),
    })


def _database_rows(conn, asset_ids=None):
    query = """
        SELECT pa.asset_id, f.name, pa.asset_type, pa.description, pa.priority, pa.format, pa.expected_path,
               pa.placeholder, pa.target_file, pa.target_gameobject, pa.target_component, pa.target_property,
               pa.binding_json, pa.status
        FROM pending_assets pa JOIN features f ON pa.feature_id = f.id
    """
    params = []
    if asset_ids is not None:
        query += f" WHERE pa.asset_id IN ({','.join('?' for _ in asset_ids)})"
        params = list(asset_ids)
    return conn.execute(query + ' ORDER BY pa.asset_id', params).fetchall()


def _database_assets(conn, asset_ids=None):
    assets = []
    for row in _database_rows(conn, asset_ids):
        try:
            assets.append(_asset_entry(row))
        except ValueError as error:
            raise ValueError(f'Local asset {row[0]} is invalid ({error}). Add or correct its entry in '
                             f'{ASSET_MANIFEST.as_posix()} and run import-assets.') from error
    return assets


def _merge_assets(manifest, assets):
    """Replace manifest entries with the same id and append the rest, keeping the manifest order."""
    merged = list(manifest)
    index = {asset['id']: position for position, asset in enumerate(merged)}
    for asset in assets:
        if asset['id'] in index:
            merged[index[asset['id']]] = asset
        else:
            index[asset['id']] = len(merged)
            merged.append(asset)
    return merged


def sync_asset_manifest(conn, asset_ids, root=None):
    """Write the given database assets into the shared manifest.

    Call after the change has been committed, so that a rolled-back change never reaches the shared list.
    If the write fails, the database is ahead of the manifest until export-assets is run.
    """
    _migrate_pending_assets(conn)
    path = asset_manifest_path(root)
    _write_asset_manifest(path, _merge_assets(_read_asset_manifest(path), _database_assets(conn, asset_ids)))


def _sync_committed_assets(conn, asset_ids):
    try:
        sync_asset_manifest(conn, asset_ids)
    except (OSError, ValueError) as error:
        print(f"Error: The database was updated but {ASSET_MANIFEST.as_posix()} was not ({error}). "
              "Fix the cause and run export-assets.", file=sys.stderr)
        sys.exit(1)


def import_assets(entries, *, create_missing_features=False, resync_id=None, insert_only=False):
    """Load the shared manifest into the database.

    The manifest wins for every asset it lists, with two exceptions that keep local progress: a local path is
    kept when the manifest has none, and an asset bound locally stays placed when the manifest says pending.
    An explicit resync replaces just the requested ID, including absent fields and pending status.
    """
    assets = _validate_asset_manifest(entries)
    if resync_id is not None:
        assets = [asset for asset in assets if asset['id'] == resync_id]
        if not assets:
            raise ValueError(f"Asset '{resync_id}' not found in {ASSET_MANIFEST.as_posix()}")
    conn = get_connection()
    try:
        with conn:
            if insert_only:
                conn.execute('BEGIN IMMEDIATE')
            feature_ids = _feature_ids(conn, (asset['feature'] for asset in assets), create_missing_features)
            local = {}
            for row in _database_rows(conn, [asset['id'] for asset in assets]):
                try:
                    local[row[0]] = _asset_entry(row)
                except ValueError:
                    # The manifest repairs invalid legacy fields. The SQL upsert still preserves
                    # a local path omitted by a normal import, even when this row could not be decoded.
                    local[row[0]] = {'status': row[-1]}
            replaced, kept_placed = [], []
            for asset in assets:
                previous = local.get(asset['id'])
                if previous is not None and insert_only and previous != asset:
                    raise ValueError(f"Local ID conflict for {asset['id']}. Local DB unchanged. "
                                     "Review both records before an explicit resync.")
                if previous is not None and resync_id is None:
                    if 'path' not in asset and 'path' in previous:
                        asset = _validate_asset(dict(asset, path=previous['path']))
                    if previous['status'] == 'placed' and asset['status'] == 'pending':
                        asset = _validate_asset(dict(asset, status='placed'))
                        if ('binding' in previous and asset.get('path') == previous.get('path')
                                and asset.get('target') == previous.get('target')):
                            asset['binding'] = previous['binding']
                        kept_placed.append(asset['id'])
                    if previous != asset:
                        replaced.append(asset['id'])
                target = asset.get('target', {})
                conn.execute("""
                    INSERT INTO pending_assets (asset_id, feature_id, asset_type, description, format, priority,
                        expected_path, placeholder, target_file, target_gameobject, target_component,
                        target_property, binding_json, status, placed_at)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, CASE WHEN ? = 'placed' THEN datetime('now') END)
                    ON CONFLICT(asset_id) DO UPDATE SET
                        feature_id=excluded.feature_id, asset_type=excluded.asset_type,
                        description=excluded.description, format=excluded.format, priority=excluded.priority,
                        expected_path=CASE WHEN ? THEN excluded.expected_path
                                           ELSE COALESCE(excluded.expected_path, pending_assets.expected_path) END,
                        binding_json=excluded.binding_json,
                        placeholder=excluded.placeholder,
                        target_file=excluded.target_file, target_gameobject=excluded.target_gameobject,
                        target_component=excluded.target_component, target_property=excluded.target_property,
                        status=excluded.status,
                        placed_at=CASE WHEN excluded.status = 'placed' AND pending_assets.binding_json IS excluded.binding_json
                                       AND pending_assets.expected_path IS excluded.expected_path
                                       THEN COALESCE(pending_assets.placed_at, excluded.placed_at) ELSE excluded.placed_at END
                """, (asset['id'], feature_ids[asset['feature']], asset['type'], asset['description'],
                      asset.get('format'), asset['priority'], asset.get('path'), asset.get('placeholder'),
                      target.get('file'), target.get('object'), target.get('component'), target.get('property'),
                      json.dumps(asset['binding'], sort_keys=True) if 'binding' in asset else None,
                      asset['status'], asset['status'], resync_id is not None))
            if resync_id is not None:
                # SQLite may have waited for a writer. Recheck only the selected ID before commit.
                current = next((item for item in _read_asset_manifest(asset_manifest_path())
                                if item['id'] == resync_id), None)
                if current != assets[0]:
                    raise ValueError(f"Asset '{resync_id}' changed in the manifest. Local DB sync rolled back. "
                                     f"Review the file and retry resync-asset {resync_id}.")
                return local.get(resync_id), assets[0]
            listed = {asset['id'] for asset in assets}
            local_only = [row[0] for row in conn.execute('SELECT asset_id FROM pending_assets')
                          if row[0] not in listed]
    finally:
        conn.close()
    print(f'Imported {len(assets)} assets')
    if replaced:
        print(f'{len(replaced)} assets had local values replaced by the manifest: {", ".join(replaced)}')
    if kept_placed:
        print(f'{len(kept_placed)} assets stay placed although the manifest lists them as pending: '
              f'{", ".join(kept_placed)}. Run export-assets to share the binding.')
    if local_only:
        print(f'{len(local_only)} assets exist only in the local DB. Run export-assets to share them.')


def _remove_reverted_ref(asset_id):
    """Remove exactly one additional slot generated by PlaceholderBinding.PreviewAdditional."""
    from asset_impact import fingerprint, LOCAL_ID, REFERENCE

    match = re.fullmatch(r'(.+)-ref-[1-9][0-9]*', asset_id)
    if not match:
        raise ValueError(f"Expected an additional shared reference ID: {asset_id}")
    parent_id = match[1]
    path = asset_manifest_path()
    conn = get_connection()
    try:
        with conn:
            # Do not let a concurrent import replace the local row between inspection and deletion.
            conn.execute('BEGIN IMMEDIATE')
            entries = _read_asset_manifest(path)
            shared = {entry['id']: entry for entry in entries}
            parent = shared.get(parent_id)
            if asset_id in shared or not parent or parent['status'] != 'pending':
                raise ValueError(f"Expected {asset_id} to be absent and {parent_id} pending in {path}")
            local = _database_assets(conn, [asset_id])
            if len(local) != 1 or 'binding' not in local[0]:
                raise ValueError(f"Expected a placed local binding for {asset_id}")
            child = local[0]
            target = child['target']
            placeholder = parent.get('placeholder', '')
            # The suffix alone is also valid on an ordinary user-created asset.
            label = (f"共有参照 {target['file']} / {target['object']} / "
                     f"{target['component']}.{target['property']}")
            if (not re.fullmatch(re.escape(label) + r' \(-?[1-9][0-9]{0,18}\) ' + re.escape(f'（{placeholder}）'),
                                 child['description'])
                    or not Path(placeholder).name.startswith('PLACEHOLDER_')
                    or set(parent.get('target', {})) != set(ASSET_TARGET_FIELDS)
                    or any(child.get(k) != parent.get(k) for k in ('placeholder', 'type', 'feature', 'priority', 'format'))
                    or child['path'] in (placeholder, target['file'])
                    or Path(child['path']).name.startswith('PLACEHOLDER_')):
                raise ValueError(f"Local asset {asset_id} does not match a generated reference of {parent_id}")
            unindexed = dict(target, property=re.sub(r'\.Array\.data\[\d+\]', '', target['property']))
            if any(entry.get('target') in (target, unindexed) for entry in entries):
                raise ValueError(f"The target of {asset_id} is still listed in {path}")
            file = PROJECT_ROOT / target['file']
            meta = Path(str(file) + '.meta')
            if (not target['file'].startswith('Assets/') or
                    not all(p.resolve().is_relative_to(PROJECT_ROOT.resolve()) for p in (file, meta)) or
                    not file.is_file() or not meta.is_file()):
                raise ValueError(f"Check the reverted target and its .meta before removing {asset_id}: {file}")
            saved = child['binding']
            before = fingerprint(file)
            data = file.read_bytes()
            if before == saved['targetHash'] or not data.startswith(b'%YAML'):
                raise ValueError(f"Expected a reverted Unity Text target for {asset_id}: {file}")
            # Other edits or a reimport can change targetHash without restoring the slot.
            for ref in REFERENCE.finditer(data):
                if ref[1].decode().lower() != saved['guid']:
                    continue
                local_id = LOCAL_ID.search(data[max(0, ref.start() - 56):ref.start()])
                if not local_id or int(local_id[1]) == saved['localId']:
                    raise ValueError(f"Binding may still be in the target of {asset_id}: {file}")
            result = conn.execute('DELETE FROM pending_assets WHERE asset_id=?', (asset_id,))
            if result.rowcount != 1 or _read_asset_manifest(path) != entries or fingerprint(file) != before:
                raise ValueError(f"Shared reference changed while removing {asset_id}. Local removal rolled back.")
    finally:
        conn.close()
    print(f"Removed reverted reference from local DB: {asset_id}")


def resync_asset(asset_id, *, remove_reverted_ref=False, insert_only=False):
    """Read only the shared list and write only the selected local record."""
    try:
        if remove_reverted_ref:
            return _remove_reverted_ref(asset_id)
        before, after = import_assets(_read_asset_manifest(asset_manifest_path()),
                                      create_missing_features=True, resync_id=asset_id, insert_only=insert_only)
    except sqlite3.Error as error:
        raise ValueError(f"Local DB sync failed ({error}). Files and manifest unchanged by sync. "
                         f"Fix the DB and retry: python3 tools/feature-db.py resync-asset {asset_id}"
                         + (" --remove-reverted-ref" if remove_reverted_ref else " --insert-only" if insert_only else "")) from error
    print(f"Resynced local DB: {asset_id} {(before or {}).get('status', 'absent')} -> {after['status']}")
    print(f"  Path: {after.get('path', '(unset)')}")
    if 'binding' in after:
        print(f"  Reference: {after['binding']['guid']} / {after['binding']['localId']}")


def export_assets(path=None):
    """Add every database asset to the manifest. Entries that only the manifest lists are kept."""
    path = asset_manifest_path() if path is None else Path(path)
    conn = get_connection()
    try:
        assets = _database_assets(conn)
    finally:
        conn.close()
    _write_asset_manifest(path, _merge_assets(_read_asset_manifest(path), assets))
    print(f'Exported {len(assets)} assets to {path}')

@functools.cache
def _placeholder_rules():
    """The naming rules of the release placeholder check, so that both checks find the same placeholders."""
    path = Path(__file__).with_name('check_build_placeholders.py')
    spec = importlib.util.spec_from_file_location('check_build_placeholders', path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _names_object(target_object, name):
    return target_object == name or target_object.endswith('/' + name)


def check_asset_manifest(root=None):
    """Compare the placeholders under Assets/ with the shared manifest.

    Returns the placeholder files and [PLACEHOLDER] objects that no entry lists, and the pending
    assets whose placeholder file or object no longer exists.
    """
    root = Path(PROJECT_ROOT if root is None else root)
    rules = _placeholder_rules()
    assets = _read_asset_manifest(asset_manifest_path(root))
    files, objects = [], collections.Counter()
    for directory, _, names in os.walk(root / 'Assets'):
        for name in names:
            path = Path(directory, name)
            if name.endswith('.meta'):
                continue
            relative = path.relative_to(root).as_posix()
            if name.startswith(rules.PLACEHOLDER_FILE_PREFIX):
                files.append(relative)
            elif path.suffix in UNITY_CONTAINER_SUFFIXES:
                for object_name in rules.placeholder_names(path.read_bytes()):
                    if object_name.startswith(OBJECT_PLACEHOLDER_PREFIX):
                        objects[relative, object_name] += 1

    listed_files = {asset['placeholder'] for asset in assets if 'placeholder' in asset}
    object_assets = [asset for asset in assets if 'placeholder' not in asset
                     and 'file' in asset.get('target', {})
                     and OBJECT_PLACEHOLDER_PREFIX in asset['target'].get('object', '')]
    unlisted_objects = []
    for (file, name), count in sorted(objects.items()):
        listed = sum(1 for asset in object_assets
                     if asset['target']['file'] == file and _names_object(asset['target']['object'], name))
        unlisted_objects.extend([(file, name)] * max(0, count - listed))
    gone = [asset['id'] for asset in assets if asset['status'] == 'pending' and 'placeholder' in asset
            and not (root / asset['placeholder']).is_file()]
    gone += [asset['id'] for asset in object_assets if asset['status'] == 'pending'
             and not any(file == asset['target']['file'] and _names_object(asset['target']['object'], name)
                         for file, name in objects)]
    return {'files': sorted(set(files) - listed_files), 'objects': unlisted_objects, 'gone': sorted(gone),
            'file_count': len(files), 'object_count': sum(objects.values())}


def print_asset_manifest_check(result):
    """Print the check result. Returns True when the manifest lists every placeholder."""
    manifest = ASSET_MANIFEST.as_posix()
    sections = (
        ('files', f'Placeholder files not listed in {manifest}', '{}'),
        ('objects', f'[PLACEHOLDER] objects not listed in {manifest}', '{0[0]}: {0[1]}'),
        ('gone', 'Pending assets whose placeholder no longer exists', '{}'),
    )
    for key, title, line in sections:
        if result[key]:
            print(f'{title} ({len(result[key])}):')
            for item in result[key]:
                print('  ' + line.format(item))
    if result['files'] or result['objects']:
        print('Register them with add-asset (see .claude/skills/bind-assets/SKILL.md).')
    if result['gone']:
        print('Bind the replaced ones with bind, or fix their placeholder or target in the manifest.')
    if any(result[key] for key, _, _ in sections):
        return False
    print(f"{manifest} lists all {result['file_count']} placeholder files "
          f"and {result['object_count']} placeholder objects")
    return True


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
        args = sys.argv[2:]
        changed_only = '--changed-only' in args
        if changed_only:
            args.remove('--changed-only')
        if len(args) > 1 or (args and args[0].startswith('--')):
            raise ValueError('Usage: feature-db.py call-paths [feature] [--changed-only]')
        list_call_paths(args[0] if args else None, changed_only=changed_only)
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
        parser.add_argument("--placeholder", help="The placeholder file that stands in for this asset")
        parser.add_argument("--target-file", help="The scene, prefab or asset that holds the target object")
        args = parser.parse_args(sys.argv[2:])
        add_asset(args.id, args.feature, args.type, args.description, args.format, args.priority,
                  args.path, *(args.target or (None, None, None)),
                  placeholder=args.placeholder, target_file=args.target_file)
    elif cmd == 'bind':
        bind_asset(sys.argv[2])
    elif cmd == 'import-assets':
        options = sys.argv[4:]
        if len(sys.argv) < 4 or sys.argv[2] != '--file' or options not in ([], ['--create-missing-features']):
            raise ValueError('Usage: feature-db.py import-assets --file <JSON> [--create-missing-features]')
        with open(sys.argv[3], encoding='utf-8-sig') as manifest_file:
            import_assets(json.load(manifest_file), create_missing_features=bool(options))
    elif cmd == 'resync-asset':
        if len(sys.argv) < 3 or not sys.argv[2].strip() or sys.argv[3:] not in ([], ['--remove-reverted-ref'], ['--insert-only']):
            raise ValueError('Usage: feature-db.py resync-asset <asset_id> [--remove-reverted-ref | --insert-only]')
        resync_asset(sys.argv[2], remove_reverted_ref=sys.argv[3:] == ['--remove-reverted-ref'],
                     insert_only=sys.argv[3:] == ['--insert-only'])
    elif cmd == 'export-assets':
        if len(sys.argv) not in (2, 4) or (len(sys.argv) == 4 and sys.argv[2] != '--file'):
            raise ValueError('Usage: feature-db.py export-assets [--file <JSON>]')
        export_assets(sys.argv[3] if len(sys.argv) == 4 else None)
    elif cmd == 'check-asset-manifest':
        if len(sys.argv) != 2:
            raise ValueError('Usage: feature-db.py check-asset-manifest')
        if not print_asset_manifest_check(check_asset_manifest()):
            sys.exit(1)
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
