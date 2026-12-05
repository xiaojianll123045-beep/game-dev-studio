"""Check the built-in catalogs, inline dictionaries, and menu overlays."""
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
            data = json.loads(path.read_text(encoding="utf-8-sig"), parse_constant=reject_constant)
            if path.parent == self.root / 'locales/tutorial/earnings_map' and isinstance(data, dict):
                for key, value in data.items():
                    if key.startswith('tut.money_map.') and key.endswith('.flow'):
                        steps = value.split(' → ') if isinstance(value, str) else []
                        if len(steps) != 3 or any(not step.strip() or '→' in step for step in steps):
                            self.errors.append(f'{path.relative_to(self.root)} {key}: expected three separate steps')
            return data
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

    def language_codes(self):
        source = (self.root / 'scripts/Loc.cs').read_text(encoding='utf-8-sig')
        registry = re.search(r'Language\[\]\s+Languages\s*=\s*\{([^}]+)\}', source)
        if registry:
            return tuple(re.findall(r'new\("([^"]+)"', registry[1]))
        return LANGS  # Legacy two-language test projects.

    def read_pair(self, folder):
        pair = {}
        for lang in LANGS:
            path = folder / f'{lang}.json'
            pair[lang] = self.strings(self.read(path), path.relative_to(self.root))
        self.sizes.append(f"{folder.relative_to(self.root).as_posix()}: zh={len(pair['zh'])} en={len(pair['en'])}")
        return pair

    def translation(self, english, translated, scope, templates=True):
        original = dict(leaves(english, ''))
        localized = dict(leaves(translated, ''))
        if original.keys() != localized.keys():
            self.errors.append(f'{scope}: keys differ from English')
        for k in original.keys() & localized.keys():
            a, b = original[k], localized[k]
            if type(a) is not type(b):
                self.errors.append(f'{scope} {k}: type mismatch')
            elif isinstance(a, str) and ((a.strip() and not b.strip()) or '⁇' in b):
                self.errors.append(f'{scope} {k}: missing translated text or glyph')
            elif templates and isinstance(a, str):
                try:
                    if placeholders(a) != placeholders(b):
                        self.errors.append(f'{scope} {k}: format mismatch')
                except ValueError as exc:
                    self.errors.append(f'{scope} {k}: {exc}')

    def dlc_catalogs(self, languages, available_only):
        def fields(text):
            tokens = re.findall(r'%(?:\.\d+)?[dfs%]', text)
            # A locale can put the percent sign before or after its numeric argument.
            return sorted(re.findall(r'\{[^{}]+\}', text)), [t for t in tokens if t != '%%'], tokens.count('%%')

        for manifest in sorted((self.root / 'DLC').glob('*/dlc.json')):
            folder = manifest.parent
            sources = [folder / 'dlc_en.json', *folder.glob('ui_en.json'), *folder.glob('locales/en.json')]
            for en in sources:
                if not en.exists():
                    continue
                english = self.read(en)
                for code in languages:
                    path = en.with_name(en.name.removesuffix('en.json') + code + '.json')
                    if available_only and not path.exists():
                        continue
                    translated = self.read(path)
                    scope = str(path.relative_to(self.root))
                    self.translation(english, translated, scope, templates=False)
                    if isinstance(english, dict) and isinstance(translated, dict):
                        for key in english.keys() & translated.keys():
                            if isinstance(translated[key], str) and fields(english[key]) != fields(translated[key]):
                                self.errors.append(f'{scope}: {key}: format mismatch')
            for name in ['achievements.json', 'catalog_v1.json']:
                if not (folder / name).exists():
                    continue
                for row in self.read(folder / name) or []:
                    for code in languages:
                        field = 'id_ID' if code == 'id' else code
                        if available_only and field not in row:
                            continue
                        self.translation(row['en'], row.get(field), f"{folder.name} {row['id']}/{code}", templates=False)

    def run(self, available_only=False):
        loc = self.root / 'locales'
        catalogs = {l: {} for l in LANGS}
        # Loc.Init starts over at scene entry. Read its manifest so a newly
        # registered pair or order change doesn't require editing this test.
        registered = [loc / section for section in self.section_order()]
        extra = self.language_codes()[2:]

        def compare_file(reference, path, templates=True):
            if available_only and not path.exists():
                return
            self.translation(reference, self.read(path), path.relative_to(self.root), templates)
        traditional = {}
        main = {l: {} for l in LANGS}
        for folder in registered:
            pair = self.read_pair(folder)
            for code in extra:
                path = folder / f'{code}.json'
                if code == 'zh_TW':
                    if path.exists() or not available_only:
                        traditional.update(self.strings(self.read(path), path.relative_to(self.root)))
                else:
                    compare_file(pair['en'], path)
            if folder == loc:
                main = pair
            for lang in LANGS:
                catalogs[lang].update(pair[lang])
        self.compare('game', catalogs)
        if 'zh_TW' in extra and (traditional or not available_only):
            # Traditional Chinese follows the Chinese source. Validate the effective load order,
            # including keys which have moved from the base file into a later section.
            expected = catalogs['zh']
            if available_only and not all((folder / 'zh_TW.json').exists() for folder in registered):
                expected = {k: v for k, v in expected.items() if k in traditional}
            self.translation(expected, traditional, 'game/zh_TW')
        audit_sources(self, catalogs, main)
        discovered = {p.parent for lang in LANGS for p in loc.rglob(f'{lang}.json')}
        for folder in sorted(discovered - set(registered)):
            name = folder.relative_to(self.root).as_posix()
            self.errors.append(f"{name}: unregistered in Loc.LocaleSections")
            self.compare(name, self.read_pair(folder))

        # MenuManager loads this overlay after Loc.Init. Report only the keys
        # it touches in this second view, avoiding duplicate diagnostics.
        reference_keys = set()
        for code in extra:
            path = loc / f'inline_{code}.json'
            if available_only and not path.exists():
                continue
            inline = self.read(path)
            if not isinstance(inline, dict) or not all(isinstance(v, str) for v in inline.values()):
                self.errors.append(f'{path.name}: expected English literals mapped to strings')
                continue
            if code == 'ru':
                reference_keys = set(inline)
            missing = reference_keys - inline.keys()
            if missing:
                self.errors.append(f'{path.name}: {len(missing)} missing inline literals, including {min(missing)!r}')
            self.translation({k: k for k in inline}, inline, path.name)
        for path in sorted(loc.rglob('*.json')):
            if path in self.files:
                continue
            obj = self.read(path)
            if isinstance(obj, dict) and 'en' in obj:
                for code in extra:
                    if code in obj:
                        self.translation(obj.get('zh' if code == 'zh_TW' else 'en'), obj[code], f'{path.name}/{code}')
                    elif not available_only:
                        self.errors.append(f'{path.name}: missing {code} section')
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
        self.dlc_catalogs(extra, available_only)
        handbook = self.root / 'encyclopedia'
        pair = {lang: self.read(handbook / f'{lang}.json') for lang in LANGS}
        self.compare('encyclopedia', pair, templates=False)
        for code in extra:
            compare_file(pair['zh' if code == 'zh_TW' else 'en'], handbook / f'{code}.json', templates=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument('--available-only', action='store_true', help='validate delivered translations while other languages are in progress')
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    audit = Audit(args.root.resolve())
    try:
        audit.run(available_only=args.available_only)
    except (OSError, ValueError) as exc:
        audit.errors.append(str(exc))
    for line in audit.sizes + audit.errors:
        print(line)
    print(f"{len(audit.files)} JSON files, {len(audit.errors)} findings")
    return int(bool(audit.errors))


if __name__ == '__main__':
    sys.exit(main())
