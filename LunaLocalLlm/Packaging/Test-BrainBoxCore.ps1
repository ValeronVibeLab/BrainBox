param([string]$Configuration='Release')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
foreach($project in @('LunaLocalLlm\Tests\BrainBox.Statistics.Tests.csproj','LunaLocalLlm\Tests\ContextInspector\BrainBox.ContextInspector.Tests.csproj','BrainBox.Tests\BrainBox.Tests.csproj','BrainBox.UiSmoke.Tests\BrainBox.UiSmoke.Tests.csproj')){
    & dotnet run --project (Join-Path $root $project) -c $Configuration
    if($LASTEXITCODE -ne 0){throw "Test project failed: $project"}
}
Write-Host 'Maintained BrainBox regression suites passed.'
