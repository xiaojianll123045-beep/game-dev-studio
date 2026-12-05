"""Check the terminology table against fixed player-facing labels in the shipped catalogs."""
import csv
import json
from pathlib import Path
import re
import sys


GLOSSARY = Path('发行素材/多语言商店素材/本地化名词表.csv')


def audit(root):
    registry = (root / 'scripts/Loc.cs').read_text(encoding='utf-8-sig')
    # The two special languages have no Steam language column.
    languages = dict(re.findall(r'new\("([^"]+)",\s*"[^"]+",\s*"([^"]+)"', registry))
    if not languages:
        raise ValueError('No Steam languages found in Loc.Languages')
    errors = []
    catalogs = {}
    seen_refs = set()
    count = 0
    with (root / GLOSSARY).open(encoding='utf-8-sig', newline='') as source:
        rows = csv.DictReader(source)
        required = {*languages.values(), 'context_zh', 'context_en', 'runtime_ref'}
        if len(rows.fieldnames or []) != len(required) or set(rows.fieldnames or []) != required:
            raise ValueError('Glossary columns do not match the language registry and context fields')
        for count, row in enumerate(rows, 1):
            where = f'{GLOSSARY.name}:{rows.line_num} ({row.get("english", "")})'
            if None in row or any(not (row[column] or '').strip() for column in required - {'runtime_ref'}):
                errors.append(f'{where}: missing translation or context, or an extra CSV field')
                continue
            reference = row['runtime_ref']
            if not reference:
                continue
            if reference in seen_refs:
                errors.append(f'{where}: duplicate binding {reference}')
                continue
            seen_refs.add(reference)
            pattern, separator, key = reference.partition('#')
            if '{lang}' not in pattern or not separator or not key:
                errors.append(f'{where}: expected a localized JSON path and key, got {reference!r}')
                continue
            for code, column in languages.items():
                path = root / pattern.replace('{lang}', code)
                if path not in catalogs:
                    catalogs[path] = json.loads(path.read_text(encoding='utf-8-sig'))
                actual = catalogs[path].get(key)
                if key == 'ach.easter_man' and isinstance(actual, str):
                    actual = actual.removeprefix('🧊 ')
                if actual != row[column]:
                    errors.append(f'{where}: {code} {key}: glossary {row[column]!r}, catalog {actual!r}')
    if not seen_refs:
        errors.append('No fixed labels were bound to game resources')
    print(f'{count} terms, {len(languages)} languages, {len(seen_refs)} fixed labels')
    return errors


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    try:
        findings = audit(Path(__file__).resolve().parents[2])
    except (OSError, ValueError, csv.Error) as error:
        findings = [str(error)]
    for finding in findings:
        print(finding)
    print(f'{len(findings)} glossary findings')
    sys.exit(int(bool(findings)))
