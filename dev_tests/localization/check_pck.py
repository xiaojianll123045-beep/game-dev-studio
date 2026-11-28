"""Mount an exported PCK in an empty Godot project and verify its built-in locales."""
import argparse
import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from check import Audit, HAN, LANGS, reject_constant

HERE = Path(__file__).resolve().parent
SAMPLES = ('sim.release.speedrun.logB', 'sim.release.major_review.logB', 'sim.release.server_crash.desc')


def verify(pack, engine, root):
    pack = pack.resolve(strict=True)
    audit = Audit(root)
    sections = audit.section_order()
    paths = [f'locales/{section}{lang}.json' for section in sections for lang in LANGS]
    if len(set(paths)) != len(paths):
        raise ValueError('duplicate path in Loc.LocaleSections')
    with tempfile.TemporaryDirectory(prefix='locale-pack-') as temp:
        fixture = Path(temp)
        project = fixture / 'project'
        project.mkdir()
        (project / 'project.godot').write_text('config_version=5\n[application]\nconfig/name="LocalePackProbe"\n', 'utf-8')
        shutil.copyfile(HERE / 'pack_probe.gd', project / 'pack_probe.gd')
        # Separate the readback from res://. A missing packed file cannot be supplied by the checkout.
        result = subprocess.run([engine, '--headless', '--path', str(project), '--script', 'res://pack_probe.gd',
                                 '--', str(pack), temp, *paths], timeout=60, check=False)
        if result.returncode:
            raise ValueError(f'Godot readback failed (exit {result.returncode})')
        merged = {lang: {} for lang in LANGS}
        for index, rel in enumerate(paths):
            text = (fixture / f'{index}.json').read_text('utf-8')
            packed = json.loads(text, parse_constant=reject_constant)
            source = audit.strings(audit.read(root / rel), rel)
            if not isinstance(packed, dict) or not packed:
                raise ValueError(f'{rel}: expected a nonempty packed dictionary')
            changes = {
                'missing': source.keys() - packed.keys(),
                'extra': packed.keys() - source.keys(),
                'changed': {k for k in source.keys() & packed.keys() if source[k] != packed[k]},
            }
            for kind, keys in changes.items():
                if keys:
                    audit.errors.append(f'{rel}: {len(keys)} {kind} vs checkout: {sorted(keys)[:5]}')
            merged[Path(rel).stem].update(packed)
        for lang, entries in merged.items():
            print(f'{lang}: {len(entries)} merged keys')
            for key in SAMPLES:
                value = entries.get(key)
                if not isinstance(value, str) or not value.strip() or value == key:
                    audit.errors.append(f'{lang}: missing sample {key}')
                elif bool(HAN.search(value)) != (lang == 'zh'):
                    audit.errors.append(f'{lang}: unexpected sample language for {key}: {value!r}')
                else:
                    print(f'  {key} = {value}')
        if audit.errors:
            raise ValueError('\n'.join(audit.errors))
        print(f'PCK PASS ({len(paths)} files): {pack}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pack', nargs='?', type=Path, default=HERE.parents[1] / 'build/GameTycoon.pck')
    parser.add_argument('--godot', default='Godot_v4.7-stable_mono_win64_console.exe')
    options = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    try:
        verify(options.pack, options.godot, HERE.parents[1])
    except (OSError, ValueError, subprocess.TimeoutExpired) as exc:
        sys.exit(f'PCK FAIL: {exc}')
