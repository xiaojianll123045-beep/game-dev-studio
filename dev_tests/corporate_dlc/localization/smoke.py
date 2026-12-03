"""Exercise the DLC model, reader and guide in a source project and beside a release executable."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile

from check import HERE, SOURCE

PROJECT = '''config_version=5
[application]
config/name="Group localization probe"
run/main_scene="res://probe.tscn"
[rendering]
renderer/rendering_method="gl_compatibility"
'''
SCENE = '''[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://probe.gd" id="1"]
[node name="LocalizationProbe" type="Node"]
script = ExtResource("1")
'''


PACKER = '''extends SceneTree
func _initialize() -> void:
    var args := OS.get_cmdline_user_args()
    var pack := PCKPacker.new()
    if pack.pck_start(args[0]) != OK:
        quit(1)
        return
    for name in ["project.godot", "probe.tscn", "probe.gd"]:
        if pack.add_file("res://" + name, ProjectSettings.globalize_path("res://" + name)) != OK:
            quit(1)
            return
    if pack.add_file("res://.godot/global_script_class_cache.cfg", ProjectSettings.globalize_path("res://empty.cfg")) != OK:
        quit(1)
        return
    for lang in ["en", "zh"]:
        if pack.add_file("res://DLC/company_governance/locales/%s.json" % lang, ProjectSettings.globalize_path("res://decoy.json")) != OK:
            quit(1)
            return
    quit(0 if pack.flush() == OK else 1)
'''


def execute(command, scratch, log):
    proc = subprocess.run([str(arg) for arg in command], cwd=scratch, stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT, encoding="utf-8", errors="replace", timeout=30,
                          check=False, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    output = log.read_text("utf-8", errors="replace") if log.is_file() else proc.stdout
    if proc.returncode or "ERROR:" in output:
        raise SystemExit(f"{log.stem} failed ({proc.returncode})\n{output}")
    return output


def stage_assets(root, destination):
    shutil.copytree(root, destination / "DLC/company_governance")


def run(engine, game, external_dlc, scratch):
    project = scratch / "project"
    project.mkdir()
    (project / "project.godot").write_text(PROJECT, "utf-8")
    (project / "probe.tscn").write_text(SCENE, "utf-8")
    shutil.copyfile(HERE / "probe.gd", project / "probe.gd")
    stage_assets(SOURCE, project)
    log = scratch / "source.log"
    check_pass(execute([engine, "--headless", "--path", project, "--log-file", log], scratch, log))

    # Release builds disallow --main-pack. Run a copy of the actual executable
    # with a sibling probe PCK and the loose DLC under test.
    install = scratch / "game"
    install.mkdir()
    exe = install / game.name
    shutil.copyfile(game, exe)
    stage_assets(external_dlc, install)
    (project / "empty.cfg").write_text("list=[]\n", "utf-8")
    (project / "decoy.json").write_text('{"probe.decoy":"packed"}', "utf-8")
    (project / "make.gd").write_text(PACKER, "utf-8")
    log = scratch / "packer.log"
    execute([engine, "--headless", "--path", project, "--log-file", log, "--script", "res://make.gd",
             "--", exe.with_suffix(".pck")], scratch, log)
    log = scratch / "external.log"
    check_pass(execute([exe, "--headless", "--log-file", log, "--", "external"], install, log))


def check_pass(output):
    marker = "GROUP LOCALIZATION PROBE PASS "
    if marker not in output:
        raise SystemExit(f"Probe did not finish\n{output}")
    print(next(line for line in output.splitlines() if marker in line))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, default=SOURCE.parents[1] / "build/GameTycoon.exe")
    parser.add_argument("--godot", default=shutil.which("Godot_v4.7-stable_mono_win64_console.exe") or shutil.which("godot"))
    parser.add_argument("--external-dlc", type=Path, metavar="DLC_FOLDER",
                        help="loose DLC to stage beside the executable (default: the installed DLC next to --game)")
    args = parser.parse_args()
    if not args.godot or not args.game.is_file():
        parser.error("provide --godot and --game pointing to the engine and installed game")
    game = args.game.resolve()
    external_dlc = args.external_dlc or game.parent / "DLC/company_governance"
    with tempfile.TemporaryDirectory(prefix="group-locale-") as tmp:
        run(args.godot, game, external_dlc.resolve(), Path(tmp))


if __name__ == "__main__":
    main()
