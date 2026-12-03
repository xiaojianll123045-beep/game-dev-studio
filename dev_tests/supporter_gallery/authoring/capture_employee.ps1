# Bake the real employee mesh without starting Steam, creating a save or booting the game.
$ErrorActionPreference = 'Stop'
$author = $PSScriptRoot
$game = (Resolve-Path (Join-Path $author '../../..')).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ('studio-employee-capture-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $work | Out-Null
Copy-Item -LiteralPath (Join-Path $game 'scripts/EmployeeCharacter.cs') -Destination $work
Copy-Item -LiteralPath (Join-Path $author 'capture_employee.gd') -Destination $work
@"
config_version=5
[application]
config/name="EmployeeCapture"
config/features=PackedStringArray("4.7", "C#")
[dotnet]
project/assembly_name="EmployeeCapture"
"@ | Set-Content -Encoding utf8 (Join-Path $work 'project.godot')
'<Project Sdk="Godot.NET.Sdk/4.7.0"><PropertyGroup><TargetFramework>net9.0</TargetFramework><EnableDynamicLoading>true</EnableDynamicLoading></PropertyGroup></Project>' | Set-Content -Encoding utf8 (Join-Path $work 'EmployeeCapture.csproj')
# The click and mod callbacks are game services. The bake only calls the actual Build method.
@"
using System;
using Godot;
public partial class CaptureEmployee : EmployeeCharacter { public void BuildReference() => Build(null); }
public class Employee { public int Id, Fatigue, Satisfaction; public bool IsFounder; }
public partial class GameManager : Node { public void OnCharacterClicked(Employee e) {} }
// Chair-relative keyboard surface used only to pose the reference mesh for baking.
internal static class StudioRoom { internal static Vector3 KeyboardTopFromSeat => new(0, .373f, .32f); }
internal static class SupporterCosmetics {
    internal sealed record Asset(string Id);
    internal static Asset OutfitAt(int index) => null;
    internal static Node3D SeatedOutfit(string id) => null;
}
public static class ModMethodOverride {
    public static object Args((string, double) item) => null;
    public static void CallVoid(string name, object args, Action next) => next();
}
"@ | Set-Content -Encoding utf8 (Join-Path $work 'CaptureEmployee.cs')
& dotnet build (Join-Path $work 'EmployeeCapture.csproj') -p:NuGetAudit=false --nologo -v:q
if ($LASTEXITCODE -ne 0) { throw 'Employee bake compile failed' }
$godot = (Get-Command Godot_v4.7-stable_mono_win64_console.exe).Source
& $godot --headless --path $work --quit-after 60 --script res://capture_employee.gd -- (Join-Path $author 'employee_template.json')
if ($LASTEXITCODE -ne 0 -or !(Test-Path (Join-Path $author 'employee_template.json'))) { throw 'Employee mesh capture failed' }
