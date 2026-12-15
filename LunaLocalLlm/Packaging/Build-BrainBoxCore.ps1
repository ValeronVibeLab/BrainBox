param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\artifacts\BrainBox-Core-0.3.1-beta-win-x64'),
    [string]$LlamaRuntimeSource = (Join-Path $PSScriptRoot '..\bin\Release\net10.0-windows')
)
$ErrorActionPreference='Stop'
$projectRoot=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if(Test-Path -LiteralPath $OutputPath){throw 'Choose a new output directory; an existing build is never deleted automatically.'}
foreach($file in 'llama-server.exe','llama-fit-params.exe'){
    if(-not(Test-Path -LiteralPath (Join-Path $LlamaRuntimeSource $file))){throw "Missing llama.cpp component: $file"}
}
foreach($file in 'VoiceRuntime\runtime\python.exe','VoiceRuntime\models\lira-v4-70000.onnx','VoiceRuntime\models\lira-v4-70000.onnx.json','WhisperRuntime\Release\whisper-cli.exe','WhisperRuntime\ggml-base.bin'){
    if(-not(Test-Path -LiteralPath (Join-Path $projectRoot $file))){throw "Missing voice component: $file"}
}
dotnet publish (Join-Path $projectRoot 'LunaLocalLlm.csproj') -c Release -r win-x64 --self-contained true -p:CoreBuild=true -p:PublishSingleFile=false -p:Version=0.3.1-beta -p:DebugType=None -o $OutputPath
if($LASTEXITCODE -ne 0){throw 'Core publish failed.'}
& (Join-Path $PSScriptRoot 'Prepare-NumPySystemRuntime.ps1') -RuntimeRoot (Join-Path $OutputPath 'VoiceRuntime\runtime')
foreach($pattern in 'llama*.exe','llama*.dll','ggml*.dll','ggml*.exe','mtmd.dll','libomp.dll','LICENSE-LLVM-OPENMP*'){
    Get-ChildItem -LiteralPath $LlamaRuntimeSource -File -Filter $pattern | Copy-Item -Destination $OutputPath -Force
}
Copy-Item (Join-Path $PSScriptRoot 'CORE-0.3-README.md') (Join-Path $OutputPath 'README.md')
Copy-Item (Join-Path $PSScriptRoot 'VOICE_LICENSES.md') (Join-Path $OutputPath 'VOICE_LICENSES.md')
Copy-Item (Join-Path $projectRoot '..\LICENSE') (Join-Path $OutputPath 'LICENSE')
$licenses=Join-Path $OutputPath 'licenses'
New-Item -ItemType Directory -Force -Path $licenses | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'ThirdPartyLicenses\*') -Destination $licenses -Force
$dotnetRoot=Split-Path (Get-Command dotnet).Source -Parent
foreach($file in @(@{Source='LICENSE.txt';Target='dotnet-LICENSE.txt'},@{Source='ThirdPartyNotices.txt';Target='dotnet-ThirdPartyNotices.txt'})){
    $source=Join-Path $dotnetRoot $file.Source
    if(-not(Test-Path -LiteralPath $source)){throw "Missing .NET redistribution notice: $source"}
    Copy-Item -LiteralPath $source -Destination (Join-Path $licenses $file.Target) -Force
}
Copy-Item (Join-Path $PSScriptRoot 'THIRD_PARTY_NOTICES.md') (Join-Path $OutputPath 'THIRD_PARTY_NOTICES.md')
Copy-Item (Join-Path $PSScriptRoot 'MODEL_CARD.md') (Join-Path $OutputPath 'MODEL_CARD.md')
foreach($pattern in '*.gguf','*.log','*.jsonl','*.pdb','app-settings.json','tts-settings.json','chats.json','operations.jsonl','model-profiles.json'){
    $bad=Get-ChildItem -LiteralPath $OutputPath -Recurse -File -Filter $pattern
    if($bad){throw "Forbidden payload: $($bad[0].FullName)"}
}
if(Test-Path -LiteralPath (Join-Path $OutputPath 'prerequisites\VC_redist.x64.exe')){throw 'The Microsoft VC++ installer must not be bundled.'}
foreach($pattern in 'TtsRuntime','torch','torchgen'){
    if(Get-ChildItem -LiteralPath $OutputPath -Recurse -Directory -Filter $pattern){throw "Unwanted legacy runtime: $pattern"}
}
Write-Host "BrainBox Core 0.3.1-beta ready: $OutputPath"
$gitRoot=(& git -C $projectRoot rev-parse --show-toplevel 2>$null)
if($LASTEXITCODE -eq 0 -and $gitRoot){
    $commit=(& git -C $gitRoot rev-parse HEAD).Trim()
    $dirty=(& git -C $gitRoot status --porcelain).Length -gt 0
    @("Commit: $commit","Working tree dirty: $dirty","Built UTC: $([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))") | Set-Content -LiteralPath (Join-Path $OutputPath 'BUILD-INFO.txt') -Encoding utf8
}
