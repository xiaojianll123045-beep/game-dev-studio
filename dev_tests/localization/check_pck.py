"""Mount an exported PCK in an empty Godot project and verify its built-in locales."""
import argparse
import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from check import Audit, HAN, reject_constant

HERE = Path(__file__).resolve().parent
SAMPLES = ('sim.release.speedrun.logB', 'sim.release.major_review.logB', 'sim.release.server_crash.desc')


def resource_paths(sections, codes):
    layers = {f'locales/{section}{code}.json': code for section in sections for code in codes}
    return layers, [*layers, *(f'locales/inline_{code}.json' for code in codes[2:]),
                    'locales/studio_menu.json', 'locales/thanks.json', *(f'encyclopedia/{code}.json' for code in codes)]


def verify(pack, engine, root):
    pack = pack.resolve(strict=True)
    audit = Audit(root)
    codes = audit.language_codes()
    layers, paths = resource_paths(audit.section_order(), codes)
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
        merged = {lang: {} for lang in codes}
        for index, rel in enumerate(paths):
            text = (fixture / f'{index}.json').read_text('utf-8')
            packed = json.loads(text, parse_constant=reject_constant)
            source = audit.read(root / rel)
            if not isinstance(packed, dict) or not packed:
                raise ValueError(f'{rel}: expected a nonempty packed dictionary')
            if packed != source:
                audit.errors.append(f'{rel}: packed JSON differs from checkout')
            if rel in layers:
                merged[layers[rel]].update(packed)
        for lang, entries in merged.items():
            print(f'{lang}: {len(entries)} merged keys')
            for key in SAMPLES:
                value = entries.get(key)
                if not isinstance(value, str) or not value.strip() or value == key:
                    audit.errors.append(f'{lang}: missing sample {key}')
                elif lang in ('zh', 'en') and bool(HAN.search(value)) != (lang == 'zh'):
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
    parser.add_argument('--root', type=Path, default=HERE.parents[1])
    options = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    try:
        verify(options.pack, options.godot, options.root.resolve())
    except (OSError, ValueError, subprocess.TimeoutExpired) as exc:
        sys.exit(f'PCK FAIL: {exc}')
