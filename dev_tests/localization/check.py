"""Check the built-in zh/en catalogs, including the values left by overrides."""
import argparse
import json
import re
import sys
from pathlib import Path

from source_refs import audit_sources

LANGS = ("zh", "en")
HAN = re.compile(r"[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff\U00020000-\U0002fa1f\U00030000-\U000323af]")
# This contributor uses the same credited name in both languages.
CREDIT_NAME = re.compile(r"thanks\[\d+\]\.name$")
FORMAT = re.compile(r"\{([0-9]+) *(?:, *(-?[0-9]+) *)?(?::([^{}]*))?\}")
OPTION = re.compile(r"(?:^|\.)(?:opt(?:ion)?)[_.]?(?:[a-z]|\d+)$", re.I)


def placeholders(value):
    """Read .NET composite format items. {{ and }} are literal braces."""
    tokens = set()
    pos = 0
    while pos < len(value):
        if value.startswith(("{{", "}}"), pos):
            pos += 2
        elif value[pos] in "{}":
            match = FORMAT.match(value, pos)
            if not match:
                raise ValueError(f"unexpected brace near {value[pos:pos + 32]!r}")
            index, width, spec = match.groups()
            item = str(int(index))
            if width is not None:
                item += f",{int(width)}"
            if spec is not None:
                item += ":" + spec
            tokens.add("{" + item + "}")
            pos = match.end()
        else:
            pos += 1
    return tokens


def leaves(value, key):
    # Arrays in the handbook are addressed by stable article ID. Name pools and
    # the credits use their displayed positions. Preserve the type of each leaf.
    if isinstance(value, dict) and value:
        for field, child in value.items():
            yield from leaves(child, f"{key}.{field}" if key else field)
    elif isinstance(value, list) and value:
        seen = set()
        for i, child in enumerate(value):
            ident = child.get("id", i) if isinstance(child, dict) else i
            if ident in seen:
                raise ValueError(f"duplicate ID {ident!r} in {key}")
            seen.add(ident)
            yield from leaves(child, f"{key}[{ident}]")
    elif key or not isinstance(value, (dict, list)):
        yield key, value


def reject_constant(token):
    raise ValueError(f"invalid JSON constant {token}")


class Audit:
    def __init__(self, root):
        self.root = root
        self.errors = []
        self.files = set()
        self.sizes = []

    def read(self, path):
        self.files.add(path)
        try:
            # json.loads, like the assignment loop in Loc.Init, keeps the last duplicate.
            return json.loads(path.read_text(encoding="utf-8-sig"), parse_constant=reject_constant)
        except (OSError, ValueError) as exc:
            self.errors.append(f"{path.relative_to(self.root)}: {exc}")
            return None

    def strings(self, obj, path):
        if not isinstance(obj, dict):
            self.errors.append(f"{path}: expected a translation dictionary")
            return {}
        for key, val in obj.items():
            if not (isinstance(val, str) or isinstance(val, list) and all(isinstance(v, str) for v in val)):
                self.errors.append(f"{path}: {key}: expected text or a string array")
        return obj

    def compare(self, scope, catalogs, *, templates=True):
        zh, en = (dict(leaves(catalogs[l], '')) for l in LANGS)
        if templates:
            self.sizes.append(f"{scope} keys: zh={len(catalogs['zh'])} en={len(catalogs['en'])}")
        for key in sorted(zh.keys() | en.keys()):
            def fail(reason):
                self.errors.append(f"{scope} {key}: {reason}")

            signatures = {}
            for lang, catalog in zip(LANGS, (zh, en)):
                if key not in catalog:
                    fail(f"missing {lang}")
                    continue
                value = catalog[key]
                if not isinstance(value, str):
                    continue
                credit = scope == 'credits' and CREDIT_NAME.fullmatch(key) and value == "砍补亲品木"
                if lang == 'en' and HAN.search(value) and not credit:
                    fail(f"Han in en: {value!r}")
                if not templates:
                    continue
                try:
                    signatures[lang] = placeholders(value)
                except ValueError as exc:
                    fail(f"{lang}: {exc}")
            if key in zh and key in en:
                if type(zh[key]) is not type(en[key]):
                    fail("different value types")
                if OPTION.search(key) and isinstance(zh[key], str) and isinstance(en[key], str):
                    if bool(zh[key].strip()) != bool(en[key].strip()):
                        fail(f"empty option on only one side: zh={zh[key]!r} en={en[key]!r}")
            if len(signatures) == 2 and signatures['zh'] != signatures['en']:
                fail(f"placeholders zh={sorted(signatures['zh'])} en={sorted(signatures['en'])}")

    def section_order(self):
        source = (self.root / 'scripts/Loc.cs').read_text(encoding='utf-8-sig')
        match = re.search(r'\bLocaleSections\s*=\s*\{([^{}]+)\}\s*;', source)
        if not match or not re.fullmatch(r'\s*"[^"\\]*"(?:\s*,\s*"[^"\\]*")*\s*,?\s*', match[1]):
            raise ValueError("cannot read the runtime load order from Loc.LocaleSections")
        return re.findall(r'"([^"\\]*)"', match[1])

    def read_pair(self, folder):
        pair = {}
        for lang in LANGS:
            path = folder / f'{lang}.json'
            pair[lang] = self.strings(self.read(path), path.relative_to(self.root))
        self.sizes.append(f"{folder.relative_to(self.root).as_posix()}: zh={len(pair['zh'])} en={len(pair['en'])}")
        return pair

    def run(self):
        loc = self.root / 'locales'
        catalogs = {l: {} for l in LANGS}
        # Loc.Init starts over at scene entry. Read its manifest so a newly
        # registered pair or order change doesn't require editing this test.
        registered = [loc / section for section in self.section_order()]
        main = {l: {} for l in LANGS}
        for folder in registered:
            pair = self.read_pair(folder)
            if folder == loc:
                main = pair
            for lang in LANGS:
                catalogs[lang].update(pair[lang])
        self.compare('game', catalogs)
        audit_sources(self, catalogs, main)
        discovered = {p.parent for lang in LANGS for p in loc.rglob(f'{lang}.json')}
        for folder in sorted(discovered - set(registered)):
            name = folder.relative_to(self.root).as_posix()
            self.errors.append(f"{name}: unregistered in Loc.LocaleSections")
            self.compare(name, self.read_pair(folder))

        # MenuManager loads this overlay after Loc.Init. Report only the keys
        # it touches in this second view, avoiding duplicate diagnostics.
        for path in sorted(loc.rglob('*.json')):
            if path in self.files:
                continue
            obj = self.read(path)
            if not isinstance(obj, dict) or any(l not in obj for l in LANGS):
                self.errors.append(f"{path.relative_to(self.root)}: expected zh and en sections")
                continue
            if path == loc / 'studio_menu.json':
                overlay = {l: self.strings(obj[l], path.name) for l in LANGS}
                touched = overlay['zh'].keys() | overlay['en'].keys()
                self.compare('menu', {l: {k: v for k, v in (catalogs[l] | overlay[l]).items() if k in touched} for l in LANGS})
            elif path == loc / 'thanks.json':
                self.compare('credits', {l: {'thanks': obj[l]} for l in LANGS}, templates=False)
            else:
                self.compare(path.relative_to(loc).as_posix(), obj)
        for required in ('studio_menu.json', 'thanks.json'):
            if loc / required not in self.files:
                self.errors.append(f"missing locales/{required}")
        self.compare('encyclopedia', {l: self.read(self.root / 'encyclopedia' / f'{l}.json') for l in LANGS}, templates=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[2])
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    audit = Audit(args.root.resolve())
    try:
        audit.run()
    except (OSError, ValueError) as exc:
        audit.errors.append(str(exc))
    for line in audit.sizes + audit.errors:
        print(line)
    print(f"{len(audit.files)} JSON files, {len(audit.errors)} findings")
    return int(bool(audit.errors))


if __name__ == '__main__':
    sys.exit(main())
