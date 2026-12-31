# Sorts imports, formats the code, then builds with all checkers and runs the offline tests.
# "./check.ps1 -Verify" changes nothing and fails if something isn't formatted.
param([switch]$Verify)
$verifyArg = @(if ($Verify) { '--verify-no-changes' })
foreach ($project in 'Plugin/MollysShoppingList.csproj', 'Tests/Tests.csproj', 'PatchCheck/PatchCheck.csproj') {
    dotnet format "$PSScriptRoot/$project" --severity warn @verifyArg
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
dotnet build "$PSScriptRoot/Plugin" -c Release --no-incremental -warnaserror
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet run --project "$PSScriptRoot/Tests"
exit $LASTEXITCODE
