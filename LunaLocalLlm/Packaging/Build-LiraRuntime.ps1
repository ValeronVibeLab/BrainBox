param(
    [Parameter(Mandatory=$true)][string]$PythonRoot,
    [Parameter(Mandatory=$true)][string]$Packages,
    [Parameter(Mandatory=$true)][string]$ModelSource,
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\VoiceRuntime')
)
$ErrorActionPreference='Stop'
if(Test-Path (Join-Path $OutputPath 'runtime\python.exe')){throw 'Runtime already exists; choose a fresh output directory to avoid mixing versions.'}
$runtime=Join-Path $OutputPath 'runtime'
New-Item -ItemType Directory -Path $runtime -Force | Out-Null
Get-ChildItem -LiteralPath $PythonRoot -File | Where-Object Name -Match '^(python.*\.(exe|dll)|vcruntime.*\.dll|LICENSE.txt)$' | Copy-Item -Destination $runtime
foreach($name in 'DLLs','Lib'){
    & robocopy (Join-Path $PythonRoot $name) (Join-Path $runtime $name) /E /NFL /NDL /NJH /NJS /XD site-packages __pycache__ test tests idlelib turtledemo ensurepip /XF '*.pyc' '*.pdb' | Out-Null
    if($LASTEXITCODE -ge 8){throw "Python copy failed: $name"}
}
$site=Join-Path $runtime 'Lib\site-packages'
New-Item -ItemType Directory -Path $site -Force | Out-Null
$names=@('piper','piper_tts-*.dist-info','onnxruntime','onnxruntime-*.dist-info','numpy','numpy.libs','numpy-*.dist-info','flatbuffers','flatbuffers-*.dist-info','packaging','packaging-*.dist-info','pathvalidate','pathvalidate-*.dist-info','protobuf-*.dist-info')
foreach($pattern in $names){
    foreach($dir in Get-ChildItem -LiteralPath $Packages -Directory -Filter $pattern){
        & robocopy $dir.FullName (Join-Path $site $dir.Name) /E /NFL /NDL /NJH /NJS /XD __pycache__ tests test train /XF '*.pyc' '*.pdb' | Out-Null
        if($LASTEXITCODE -ge 8){throw "Package copy failed: $($dir.Name)"}
    }
}
foreach($name in 'protobuf','_upb'){
    & robocopy (Join-Path $Packages "google\$name") (Join-Path $site "google\$name") /E /NFL /NDL /NJH /NJS /XD __pycache__ /XF '*.pyc' | Out-Null
    if($LASTEXITCODE -ge 8){throw "Protobuf copy failed: $name"}
}
$models=Join-Path $OutputPath 'models'
New-Item -ItemType Directory -Path $models -Force | Out-Null
foreach($name in 'lira-v4-70000.onnx','lira-v4-70000.onnx.json'){Copy-Item -LiteralPath (Join-Path $ModelSource $name) -Destination $models}
Write-Host "Lira runtime prepared at $OutputPath"
exit 0
