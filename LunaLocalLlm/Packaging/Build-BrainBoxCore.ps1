param(
    [string]$OutputPath = (Join-Path $PSScriptRoot "..\artifacts\BrainBox-Core-win-x64"),
    [string]$LlamaRuntimeSource = (Join-Path $PSScriptRoot "..\bin\Release\net10.0-windows")
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$project = Join-Path $projectRoot 'LunaLocalLlm.csproj'

if (-not (Test-Path -LiteralPath (Join-Path $LlamaRuntimeSource 'llama-server.exe'))) {
    throw "Не найден llama.cpp runtime: $LlamaRuntimeSource. Укажите -LlamaRuntimeSource с llama-server.exe."
}
if (-not (Test-Path -LiteralPath (Join-Path $LlamaRuntimeSource 'llama-fit-params.exe'))) {
    throw "Не найден llama-fit-params.exe в runtime: $LlamaRuntimeSource. Сборка с автоматическим контекстом невозможна."
}

if (Test-Path -LiteralPath $OutputPath) { Remove-Item -LiteralPath $OutputPath -Recurse -Force }
New-Item -ItemType Directory -Path $OutputPath -Force | Out-Null

dotnet publish $project -c Release -r win-x64 --self-contained true -p:CoreBuild=true -p:PublishSingleFile=false -o $OutputPath
if ($LASTEXITCODE -ne 0) { throw 'Публикация BrainBox Core завершилась с ошибкой.' }

# llama.cpp is intentionally kept as a separate local runtime. Copy only files required by
# llama-server and the existing context estimator; models and diagnostic logs never enter Core.
$runtimePatterns = @('llama*.exe','llama*.dll','ggml*.dll','ggml*.exe','mtmd.dll','libomp.dll')
foreach ($pattern in $runtimePatterns) {
    Get-ChildItem -LiteralPath $LlamaRuntimeSource -File -Filter $pattern | Copy-Item -Destination $OutputPath -Force
}
if (-not (Test-Path -LiteralPath (Join-Path $OutputPath 'llama-fit-params.exe'))) {
    throw "llama-fit-params.exe не попал в Core-поставку. Сборка остановлена."
}

$forbidden = @('*.gguf','server-error.log','server-out.log','*.pdb')
foreach ($pattern in $forbidden) { Get-ChildItem -LiteralPath $OutputPath -File -Filter $pattern -ErrorAction SilentlyContinue | Remove-Item -Force }
Get-ChildItem -LiteralPath $OutputPath -Directory -Filter 'TtsRuntime' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
Get-ChildItem -LiteralPath $OutputPath -Directory -Filter 'WhisperRuntime' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force

Copy-Item (Join-Path $PSScriptRoot 'CORE-README.txt') (Join-Path $OutputPath 'README.txt') -Force
Copy-Item (Join-Path $PSScriptRoot 'BRAINBOX_CORE_GUIDE.md') (Join-Path $OutputPath 'ИНСТРУКЦИЯ.md') -Force
Write-Host "BrainBox Core ready: $OutputPath"
