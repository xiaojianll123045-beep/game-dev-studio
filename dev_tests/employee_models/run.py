"""Test the loose glove and robot sample against the managed assembly from a Windows export."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
BUILD = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / 'build'
WORK = ROOT / '.godot' / 'employee-model-regression'
PROJECT = WORK / 'project'
PROJECT.mkdir(parents=True, exist_ok=True)
refs = BUILD / 'data_GameTycoon_windows_x86_64'
for name in ['GameTycoon.dll', 'Steamworks.NET.dll']:
    shutil.copy2(refs / name, PROJECT / name)
shutil.copy2(Path(__file__).with_name('ModelProbe.cs.txt'), PROJECT / 'ModelProbe.cs')
(PROJECT / 'ModelCheck.csproj').write_text('''<Project Sdk="Godot.NET.Sdk/4.7.0"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup><ItemGroup>
  <Reference Include="GameTycoon"><HintPath>GameTycoon.dll</HintPath></Reference>
  <Reference Include="Steamworks.NET"><HintPath>Steamworks.NET.dll</HintPath></Reference>
</ItemGroup></Project>''', 'utf8')
version = next(s for s in (ROOT / 'project.godot').read_text('utf8').splitlines() if s.startswith('config/version='))
(PROJECT / 'project.godot').write_text(f'''config_version=5
[application]
config/name="Employee Model Check"
{version}
run/main_scene="res://model_check.tscn"
[dotnet]
project/assembly_name="ModelCheck"
[rendering]
renderer/rendering_method="gl_compatibility"
''', 'utf8')
(PROJECT / 'model_check.tscn').write_text('''[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://ModelProbe.cs" id="1"]
[node name="Check" type="Node"]
script = ExtResource("1")
''', 'utf8')
mod = WORK / 'loose' / 'employee_models'
shutil.copytree(BUILD / 'mod_docs/07-示例/employee_models', mod, dirs_exist_ok=True)
shutil.copytree(BUILD / 'DLC/supporter_wardrobe', PROJECT / 'DLC/supporter_wardrobe', dirs_exist_ok=True)
engine = shutil.which('Godot_v4.7-stable_mono_win64_console.exe')
env = dict(os.environ, MODEL_PCK=str(BUILD / 'GameTycoon.pck'), MODEL_MOD=mod.as_posix(), APPDATA=str(WORK / 'profiles'),
           LOCALAPPDATA=str(WORK / 'local'), TEMP=str(WORK), TMP=str(WORK), DOTNET_CLI_HOME=str(WORK / 'dotnet'),
           NUGET_PACKAGES=str(Path.home() / '.nuget/packages'), DOTNET_GENERATE_ASPNET_CERTIFICATE='false', DOTNET_NOLOGO='1', DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true')
(WORK/'NuGet.Config').write_text('<configuration><packageSources><clear/></packageSources></configuration>', 'utf8')
subprocess.run(['dotnet', 'build', '--disable-build-servers', '-p:UseSharedCompilation=false','-p:NuGetAudit=false',
                '-p:RestoreConfigFile='+str(WORK/'NuGet.Config'), '-clp:ErrorsOnly'], cwd=PROJECT, env=env, check=True)
for mode in ['left', 'right', 'full']:
    slots = {'HandR' if mode == 'right' else 'HandL': 'models/glove.fbx'}
    if mode == 'full': slots['Full'] = 'models/desk_robot.glb'
    (mod / 'mod.json').write_text(json.dumps({'type':'data','employee_models':slots}), 'utf8')
    profile = WORK / ('profile-' + mode)
    env.update(APPDATA=str(profile), MODEL_MODE=mode)
    log = WORK / (mode + '.log')
    command = [engine, '--headless', '--audio-driver', 'Dummy', '--quit-after', '360', '--log-file', str(log)]
    with (WORK / (mode + '-console.log')).open('wb') as output:
        subprocess.run(command, cwd=PROJECT, env=env, stdout=output, stderr=subprocess.STDOUT, check=True, timeout=75)
    result = next((s for s in log.read_text('utf8').splitlines() if s.startswith('PACK MODEL PASS ' + mode)), None)
    if not result: raise RuntimeError(f'Missing result. See {log}')
    print(result, flush=True)
