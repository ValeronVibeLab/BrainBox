param(
    [string]$DependencyRoot = (Join-Path $PSScriptRoot '..\..\..\..\Dependencies\BrainBox'),
    [string]$OutputPath,
    [string]$LlamaRuntimeSource,
    [string]$VoiceRuntimeSource,
    [string]$WhisperRuntimeSource
)
$ErrorActionPreference='Stop'
function Invoke-NativeCapture([string]$FilePath,[string[]]$Arguments){
    $previous=$ErrorActionPreference
    try{
        $ErrorActionPreference='Continue'
        $lines=@(& $FilePath @Arguments 2>&1)
        $code=$LASTEXITCODE
        return [pscustomobject]@{Output=(($lines|ForEach-Object{$_.ToString()}) -join "`n");ExitCode=$code}
    }finally{$ErrorActionPreference=$previous}
}
function Copy-RuntimeDirectory([string]$Source,[string]$Destination,[string[]]$ExcludedFiles=@()){
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    $options=@('/E','/R:2','/W:1','/NFL','/NDL','/NJH','/NJS','/NP')
    if($ExcludedFiles.Count){$options+=@('/XF')+$ExcludedFiles}
    & robocopy.exe $Source $Destination @options | Out-Null
    if($LASTEXITCODE -ge 8){throw "Runtime copy failed ($LASTEXITCODE): $Source"}
}
$projectRoot=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
[xml]$projectXml=Get-Content -LiteralPath (Join-Path $projectRoot 'LunaLocalLlm.csproj')
$version=[string]$projectXml.Project.PropertyGroup.Version | Select-Object -First 1
if([string]::IsNullOrWhiteSpace($version)){throw 'Project version is missing.'}
$version=$version.Trim()
if(-not $OutputPath){$OutputPath=Join-Path $projectRoot "artifacts\BrainBox-Core-$version-win-x64"}
if(-not $LlamaRuntimeSource){$LlamaRuntimeSource=Join-Path $DependencyRoot 'llama'}
if(-not $VoiceRuntimeSource){$VoiceRuntimeSource=Join-Path $DependencyRoot 'VoiceRuntime'}
if(-not $WhisperRuntimeSource){$WhisperRuntimeSource=Join-Path $DependencyRoot 'WhisperRuntime'}
if(Test-Path -LiteralPath $OutputPath){throw 'Choose a new output directory; an existing build is never deleted automatically.'}
foreach($source in @($LlamaRuntimeSource,$VoiceRuntimeSource,$WhisperRuntimeSource)){
    if(-not(Test-Path -LiteralPath $source -PathType Container)){throw "Runtime source directory does not exist: $source"}
}
$LlamaRuntimeSource=(Resolve-Path -LiteralPath $LlamaRuntimeSource).Path
$VoiceRuntimeSource=(Resolve-Path -LiteralPath $VoiceRuntimeSource).Path
$WhisperRuntimeSource=(Resolve-Path -LiteralPath $WhisperRuntimeSource).Path
foreach($file in 'llama-server.exe','llama-fit-params.exe'){
    if(-not(Test-Path -LiteralPath (Join-Path $LlamaRuntimeSource $file))){throw "Missing llama.cpp component: $file"}
}
foreach($file in 'runtime\python.exe','models\lira-v4-70000.onnx','models\lira-v4-70000.onnx.json','server.py'){
    if(-not(Test-Path -LiteralPath (Join-Path $VoiceRuntimeSource $file))){throw "Missing voice component: $file in $VoiceRuntimeSource"}
}
foreach($file in 'Release\whisper-cli.exe','ggml-base.bin'){
    if(-not(Test-Path -LiteralPath (Join-Path $WhisperRuntimeSource $file))){throw "Missing Whisper component: $file in $WhisperRuntimeSource"}
}
if(-not(Get-ChildItem -LiteralPath $LlamaRuntimeSource -File -Filter 'llama-server-impl.dll')){throw 'The llama-server implementation DLL is missing.'}
if(-not(Get-ChildItem -LiteralPath $LlamaRuntimeSource -File -Filter 'ggml-cpu-*.dll')){throw 'The llama.cpp CPU backend DLLs are missing.'}
$llamaVersion=Invoke-NativeCapture (Join-Path $LlamaRuntimeSource 'llama-server.exe') @('--version')
if($llamaVersion.ExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($llamaVersion.Output)){throw "llama-server compatibility check failed: $($llamaVersion.Output)"}
$numpyMeta=Get-ChildItem -LiteralPath (Join-Path $VoiceRuntimeSource 'runtime\Lib\site-packages') -Directory -Filter 'numpy-*.dist-info' | Select-Object -First 1
if(-not $numpyMeta -or -not(Select-String -LiteralPath (Join-Path $numpyMeta.FullName 'METADATA') -SimpleMatch 'Version: 2.5.4' -Quiet)){throw 'Voice runtime is incompatible: expected NumPy 2.5.4.'}
$runtimePython=Join-Path $VoiceRuntimeSource 'runtime\python.exe'
$runtimeVersion=& $runtimePython -I --version 2>&1
if($LASTEXITCODE -ne 0 -or $runtimeVersion -notmatch 'Python 3\.14\.') {throw "Unexpected voice Python runtime: $runtimeVersion"}
$voiceProbe=Invoke-NativeCapture $runtimePython @('-I','-c',"import numpy, onnxruntime; print('numpy='+numpy.__version__); print('onnxruntime='+onnxruntime.__version__)")
if($voiceProbe.ExitCode -ne 0 -or $voiceProbe.Output -notmatch 'numpy=2\.5\.4'){throw "Voice runtime compatibility check failed: $($voiceProbe.Output)"}
$whisperExe=Join-Path $WhisperRuntimeSource 'Release\whisper-cli.exe'
$whisperProbe=Invoke-NativeCapture $whisperExe @('--help')
if($whisperProbe.ExitCode -ne 0 -and $whisperProbe.Output -notmatch 'usage|help|model'){throw "Whisper runtime compatibility check failed: $($whisperProbe.Output)"}
$dotnetRoot=Split-Path (Get-Command dotnet).Source -Parent
foreach($file in 'LICENSE.txt','ThirdPartyNotices.txt'){
    if(-not(Test-Path -LiteralPath (Join-Path $dotnetRoot $file))){throw "Missing .NET notice source: $file"}
}
$OutputPath=[IO.Path]::GetFullPath($OutputPath)
$outputParent=Split-Path $OutputPath -Parent
if(-not(Test-Path -LiteralPath $outputParent -PathType Container)){New-Item -ItemType Directory -Force -Path $outputParent | Out-Null}
$previousLlamaRuntime=$env:BRAINBOX_LLAMA_RUNTIME_DIR
try {
    $env:BRAINBOX_LLAMA_RUNTIME_DIR=$LlamaRuntimeSource
    dotnet publish (Join-Path $projectRoot 'LunaLocalLlm.csproj') -c Release -r win-x64 --self-contained true -p:CoreBuild=true -p:PublishSingleFile=false "-p:Version=$version" -p:DebugType=None -p:ExcludeVoiceRuntime=true -p:ExcludeWhisperRuntime=true -p:ExcludeLlamaRuntime=true -o $OutputPath
} finally {
    $env:BRAINBOX_LLAMA_RUNTIME_DIR=$previousLlamaRuntime
}
if($LASTEXITCODE -ne 0){throw 'Core publish failed.'}
foreach($entry in @(@{Source='server.py';Target='VoiceRuntime\server.py'},@{Source='runtime';Target='VoiceRuntime\runtime'},@{Source='models';Target='VoiceRuntime\models'},@{Source='Release';Target='WhisperRuntime\Release'},@{Source='ggml-base.bin';Target='WhisperRuntime\ggml-base.bin'})){
    $destination=Join-Path $OutputPath $entry.Target
    New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
    if(Test-Path -LiteralPath $destination){throw "Publish unexpectedly created runtime destination: $($entry.Target)"}
    $sourceRoot=if($entry.Target.StartsWith('VoiceRuntime')){$VoiceRuntimeSource}else{$WhisperRuntimeSource}
    $sourcePath=Join-Path $sourceRoot $entry.Source
    if((Get-Item -LiteralPath $sourcePath).PSIsContainer){
        $excluded=@()
        if($entry.Target -eq 'VoiceRuntime\runtime'){
            # robocopy matches file names reliably across nested directories.
            # Reject other files with these names before excluding them.
            foreach($name in 'nakdimon.onnx','model.onnx'){
                $expected=if($name -eq 'nakdimon.onnx'){'hebrew\nakdimon.onnx'}else{'tashkeel\model.onnx'}
                $matches=@(Get-ChildItem -LiteralPath $sourcePath -Recurse -File -Filter $name)
                foreach($match in $matches){
                    if(-not $match.FullName.EndsWith("piper\$expected",[StringComparison]::OrdinalIgnoreCase)){throw "Unexpected voice model: $($match.FullName)"}
                }
            }
            $excluded=@('nakdimon.onnx','model.onnx')
        }
        Copy-RuntimeDirectory $sourcePath $destination $excluded
    }else{Copy-Item -LiteralPath $sourcePath -Destination $destination -Force}
}
& (Join-Path $PSScriptRoot 'Prepare-NumPySystemRuntime.ps1') -RuntimeRoot (Join-Path $OutputPath 'VoiceRuntime\runtime')
foreach($pattern in 'llama*.exe','llama*.dll','ggml*.dll','ggml*.exe','mtmd.dll','libomp.dll','LICENSE-LLVM-OPENMP*'){
    Get-ChildItem -LiteralPath $LlamaRuntimeSource -File -Filter $pattern | Copy-Item -Destination $OutputPath -Force
}
Copy-Item (Join-Path $PSScriptRoot 'BRAINBOX_CORE_GUIDE.md') (Join-Path $OutputPath 'BRAINBOX_CORE_GUIDE.md')
Copy-Item (Join-Path $PSScriptRoot 'CORE-README.txt') (Join-Path $OutputPath 'README.txt')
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
Copy-Item (Join-Path $PSScriptRoot 'THIRD_PARTY_SOURCES.md') (Join-Path $OutputPath 'THIRD_PARTY_SOURCES.md')
Copy-Item (Join-Path $PSScriptRoot 'MODEL_CARD.md') (Join-Path $OutputPath 'MODEL_CARD.md')
foreach($pattern in '*.gguf','*.log','*.jsonl','*.pdb','app-settings.json','tts-settings.json','chats.json','operations.jsonl','model-profiles.json'){
    $bad=Get-ChildItem -LiteralPath $OutputPath -Recurse -File -Filter $pattern
    if($bad){throw "Forbidden payload: $($bad[0].FullName)"}
}
if(Test-Path -LiteralPath (Join-Path $OutputPath 'prerequisites\VC_redist.x64.exe')){throw 'The Microsoft VC++ installer must not be bundled.'}
foreach($pattern in 'TtsRuntime','torch','torchgen'){
    if(Get-ChildItem -LiteralPath $OutputPath -Recurse -Directory -Filter $pattern){throw "Unwanted legacy runtime: $pattern"}
}
Write-Host "BrainBox Core $version ready: $OutputPath"
$gitRoot=(& git -C $projectRoot rev-parse --show-toplevel 2>$null)
if($LASTEXITCODE -eq 0 -and $gitRoot){
    $commit=(& git -C $gitRoot rev-parse HEAD).Trim()
    $dirty=(& git -C $gitRoot status --porcelain).Length -gt 0
    @("Commit: $commit","Working tree dirty: $dirty","Built UTC: $([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))") | Set-Content -LiteralPath (Join-Path $OutputPath 'BUILD-INFO.txt') -Encoding utf8
}
