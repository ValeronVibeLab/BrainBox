param(
    [string]$OutputPath = (Join-Path $PSScriptRoot "..\artifacts\BrainBox-Beta-0.2.1-win-x64"),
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

# CoreBuild deliberately excludes the local voice runtimes. The Beta remains self-contained for
# local GGUF and OpenAI API use without bundling user data, models, Python or developer tools.
dotnet publish $project -c Release -r win-x64 --self-contained true -p:CoreBuild=true -p:PublishSingleFile=false -p:Version=0.2.1-beta -o $OutputPath
if ($LASTEXITCODE -ne 0) { throw 'Публикация BrainBox Beta завершилась с ошибкой.' }

$runtimePatterns = @('llama*.exe','llama*.dll','ggml*.dll','ggml*.exe','mtmd.dll','libomp.dll','LICENSE-LLVM-OPENMP*')
foreach ($pattern in $runtimePatterns) {
    Get-ChildItem -LiteralPath $LlamaRuntimeSource -File -Filter $pattern -ErrorAction SilentlyContinue | Copy-Item -Destination $OutputPath -Force
}
if (-not (Test-Path -LiteralPath (Join-Path $OutputPath 'llama-fit-params.exe'))) {
    throw "llama-fit-params.exe не попал в Beta-поставку. Сборка остановлена."
}

Copy-Item (Join-Path $PSScriptRoot 'BETA-README.txt') (Join-Path $OutputPath 'README.txt') -Force
Copy-Item (Join-Path $PSScriptRoot 'BRAINBOX_BETA_GUIDE.md') (Join-Path $OutputPath 'ИНСТРУКЦИЯ.md') -Force

# Symbols are not useful to recipients. Remove them before auditing the public payload.
Get-ChildItem -LiteralPath $OutputPath -Recurse -File -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force

# Hard fail if a source model, user state, key or diagnostic artifact enters the public folder.
$forbidden = @('*.gguf','*.gguf.*','*.log','*.jsonl','app-settings.json','chats.json','operations.jsonl','server-error.log','server-out.log')
foreach ($pattern in $forbidden) {
    $matches = Get-ChildItem -LiteralPath $OutputPath -Recurse -Force -File -Filter $pattern -ErrorAction SilentlyContinue
    if ($matches) { throw "В Beta обнаружен запрещённый файл: $($matches[0].FullName)" }
}
foreach ($directory in @('TtsRuntime','WhisperRuntime')) {
    if (Test-Path -LiteralPath (Join-Path $OutputPath $directory)) { Remove-Item -LiteralPath (Join-Path $OutputPath $directory) -Recurse -Force }
}

Get-ChildItem -LiteralPath $OutputPath -Recurse -File | Get-FileHash -Algorithm SHA256 |
    Select-Object @{Name='SHA256';Expression={$_.Hash}}, @{Name='File';Expression={$_.Path.Substring($OutputPath.Length + 1)}} |
    Sort-Object File | Format-Table -AutoSize | Out-String | Set-Content -LiteralPath (Join-Path $OutputPath 'SHA256SUMS.txt') -Encoding utf8

Write-Host "BrainBox Beta 0.2.1 ready: $OutputPath"
