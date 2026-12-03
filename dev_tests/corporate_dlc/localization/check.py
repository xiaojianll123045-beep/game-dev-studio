"""Audit the group DLC's flat Godot catalogs and optionally compare an installation."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re
import sys

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parents[2] / "DLC/company_governance"
LANGUAGES = ("en", "zh")
# Keep the complete specifier. A change from %d to %s or %.2f to %.1f matters.
PRINTF = re.compile(r"%[-+0]*(?:[0-9]+|\*)?(?:\.(?:[0-9]+|\*))?[scdoxXfv]")
NAMED = re.compile(r"\{([A-Za-z_][A-Za-z_0-9]*)\}")
# Inspect calls even when the argument is an expression. Quoted examples and
# comments do not introduce calls. The only runtime key parameters are the two
# thin wrappers forwarding an already-audited argument to the model's reader.
STRING = r'''(?:"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')'''
SCAN = re.compile(rf"\#[^\n]*|(?P<string>{STRING})|\bfunc\s+(?P<decl>\w+)\s*\(|\b(?P<call>text|translate|t)\s*\(")
GAP = r"(?:\s|\#[^\n]*\n)*"
PART = re.compile(rf"\#[^\n]*|(?P<literal>{STRING})")
FORWARDED_KEY = re.compile(r"\s*key\s*\)")
KEY = re.compile(rf"{GAP}(?P<expr>{STRING}(?:{GAP}\+{GAP}{STRING})*){GAP}\)")
FORWARDERS = {("group_desk.gd", "t"), ("company_governance.gd", "translate")}
UI_FILES = {"group_desk.gd", "company_governance.gd", "group_guide.gd"}
HAN = re.compile(r"[\u3400-\u9fff]")


def audit_calls(path, known):
    source = path.read_text("utf-8")
    scope = None
    errors = []
    for token in SCAN.finditer(source):
        if token["decl"]:
            scope = token["decl"]
            continue
        if token["string"] and path.name in UI_FILES and HAN.search(token["string"]):
            reason = "inline UI text outside the catalog"
        elif token["call"]:
            args = KEY.match(source, token.end())
            if args:
                # Only string literals contribute, including for a split key.
                literals = (m["literal"] for m in PART.finditer(args["expr"]) if m["literal"])
                key = "".join(value[1:-1] for value in literals)
                if key in known:
                    continue
                reason = f"missing text key {key}"
            elif (token["call"] == "text" and (path.name, scope) in FORWARDERS
                  and FORWARDED_KEY.match(source, token.end())):
                continue
            else:
                reason = f"{token['call']}(): unchecked dynamic key or legacy bilingual call"
        else:
            continue
        line = source.count("\n", 0, token.start()) + 1
        errors.append(f"{path}:{line}: {reason}")
    return errors


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate key {key!r}")
        result[key] = value
    return result


def signature(value):
    positional = []
    named = Counter()
    literal_percents = []
    escaped = 0
    for match in re.finditer(r"%%|" + PRINTF.pattern + "|" + NAMED.pattern + r"|[%{}]", value):
        token = match[0]
        if token == "%%":
            escaped += 1
        elif token == "%":
            literal_percents.append(match.start())
        elif token.startswith("%"):
            positional.append(token)
        elif match[1]:
            named[match[1]] += 1
        else:
            raise ValueError(f"invalid named placeholder at character {match.start() + 1}")
    for index in literal_percents:
        # Plain labels such as '(%)' contain a literal percent. Once a printf
        # argument is in use, Godot requires every literal percent to be doubled.
        if positional or escaped or re.match(r"[A-Za-z0-9*+-]", value[index + 1:index + 2]):
            raise ValueError(f"invalid percent format at character {index + 1}")
    return positional, dict(named), escaped


def audit(root):
    errors = []
    tables = {}
    signatures = {}
    for lang in LANGUAGES:
        path = root / "locales" / f"{lang}.json"
        try:
            table = json.loads(path.read_text("utf-8"), object_pairs_hook=unique_object)
            if not isinstance(table, dict) or not table:
                raise ValueError("expected a nonempty JSON object")
        except (OSError, ValueError) as exc:
            errors.append(f"{path}: {exc}")
            continue
        tables[lang] = table
        signatures[lang] = {}
        for key, value in table.items():
            try:
                if not key.strip() or not isinstance(value, str) or not value.strip():
                    raise ValueError("expected a nonempty key and string value")
                signatures[lang][key] = signature(value)
            except ValueError as exc:
                errors.append(f"{path}: {key}: {exc}")
    if len(tables) != 2:
        return tables, errors
    for key in sorted(tables["en"].keys() | tables["zh"].keys()):
        for lang, table in tables.items():
            if key not in table:
                errors.append(f"{root}: {key}: missing {lang}")
        if all(key in sigs for sigs in signatures.values()):
            en, zh = (signatures[lang][key] for lang in LANGUAGES)
            if en != zh:
                errors.append(f"{root}: {key}: placeholders differ: en={en}, zh={zh}")
    known = tables["en"].keys() | tables["zh"].keys()
    for path in sorted((root / "scripts").rglob("*.gd")):
        errors.extend(audit_calls(path, known))
    return tables, errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--external", type=Path, metavar="DLC_FOLDER", help="also check an installed copy")
    args = parser.parse_args()
    source, errors = audit(SOURCE)
    if args.external:
        installed, external_errors = audit(args.external)
        errors.extend(external_errors)
        for lang in source.keys() & installed.keys():
            for key in sorted(source[lang].keys() | installed[lang].keys()):
                if source[lang].get(key) != installed[lang].get(key):
                    errors.append(f"{args.external}: {lang}: {key}: differs from source")
    if errors:
        print("\n".join(errors), file=sys.stderr)
        return 1
    print(f"Group localization PASS ({len(source['en'])} keys per language)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
