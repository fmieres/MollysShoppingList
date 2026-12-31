# After a game update: checks whether the plugin still fits the game, Dalamud, Lifestream and vnavmesh.
# Start the game once first, so that Dalamud and the other plugins are up to date. Changes nothing in the game or in
# the copy of the plugin that the game loads.
param([string]$Game)
$ErrorActionPreference = 'Stop'
$launcher = "$env:APPDATA\XIVLauncher"
if (-not $Game) { $Game = Join-Path (Get-Content "$launcher\launcherConfigV3.json" -Raw | ConvertFrom-Json).GamePath 'game' }
$dalamud = "$launcher\addon\Hooks\dev"
$output = Join-Path ([IO.Path]::GetTempPath()) 'MollysShoppingList-patch-check\'

"Game version    $(Get-Content "$Game\ffxivgame.ver")"
"Dalamud version $((Get-Item "$dalamud\Dalamud.dll").VersionInfo.FileVersion)"

"`nBuilding against this Dalamud"
$log = dotnet build "$PSScriptRoot/Plugin" -c Release "-p:OutputPath=$output" -v q
if ($LASTEXITCODE) {
    $log | Select-String 'error' | Select-Object -Unique
    'FAIL the plugin no longer builds: the errors above are what changed'
    exit 1
}
'ok   the plugin builds'

dotnet run --project "$PSScriptRoot/PatchCheck" -- "$output\MollysShoppingList.dll" $dalamud $Game "$launcher\installedPlugins"
$broken = $LASTEXITCODE
"`nOur own tests"
dotnet run --project "$PSScriptRoot/Tests" | Select-String 'FAIL|PASSED'
if ($LASTEXITCODE -or $broken) { exit 1 }
"`nNext: one practice run in game with a short list. It checks the parts that can only be checked there."
