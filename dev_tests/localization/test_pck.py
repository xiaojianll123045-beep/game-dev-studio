"""Integration regression: the checkout must not hide a remap-only PCK entry."""
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from check import Audit
from check_pck import HERE, SAMPLES, resource_paths

ENGINE = shutil.which('Godot_v4.7-stable_mono_win64_console.exe') or shutil.which('godot')
ROOT = HERE.parents[1]
PACKER = '''extends SceneTree
func _initialize() -> void:
    var args := OS.get_cmdline_user_args()
    var packer := PCKPacker.new()
    if packer.pck_start(args[1]) != OK:
        quit(1)
        return
    for path in args.slice(3):
        var source := args[0].path_join(path)
        if args[2] == "remap" and path == "locales/simulation/en.json":
            source = ProjectSettings.globalize_path("res://missing.remap")
            path += ".remap"
        if packer.add_file("res://" + path, source) != OK:
            quit(1)
            return
    quit(0 if packer.flush() == OK else 1)
'''


@unittest.skipUnless(ENGINE, 'requires Godot 4 console executable')
class PackRegression(unittest.TestCase):
    def test_mount_read_compare_and_remap_only_failure(self):
        audit = Audit(ROOT)
        layers, paths = resource_paths(audit.section_order(), audit.language_codes())
        with tempfile.TemporaryDirectory(prefix='pack-regression-') as tmp:
            base = Path(tmp)
            source = base / 'source'
            (source / 'scripts').mkdir(parents=True)
            shutil.copyfile(ROOT / 'scripts/Loc.cs', source / 'scripts/Loc.cs')
            for rel in paths:
                dest = source / rel
                dest.parent.mkdir(parents=True, exist_ok=True)
                text = '测试' if layers.get(rel) == 'zh' else rel
                data = dict.fromkeys(SAMPLES, text) if rel in layers else {'probe': text}
                dest.write_text(json.dumps(data), 'utf-8')
            (base / 'project.godot').write_text('config_version=5\n', 'utf-8')
            (base / 'make.gd').write_text(PACKER, 'utf-8')
            (base / 'missing.remap').write_text('[remap]\npath="res://absent.res"\n', 'utf-8')
            for mode in ('complete', 'remap'):
                with self.subTest(mode=mode):
                    pack = base / f'{mode}.pck'
                    self.command([ENGINE, '--headless', '--path', tmp, '--script', 'res://make.gd', '--',
                                  str(source), str(pack), mode, *paths], 0)
                    out = self.command([sys.executable, '-B', str(HERE / 'check_pck.py'), str(pack), '--godot', ENGINE, '--root', str(source)],
                                       0 if mode == 'complete' else 1)
                    if mode == 'complete':
                        self.assertIn(f'PCK PASS ({len(paths)} files)', out)
                        self.assertIn('sim.release.major_review.logB =', out)
                    else:
                        self.assertIn('locales/simulation/en.json unreadable by FileAccess (.remap=true)', out)

    def command(self, args, expected):
        proc = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding='utf-8',
                              errors='replace', timeout=90, check=False)
        self.assertEqual(proc.returncode, expected, proc.stdout)
        return proc.stdout
