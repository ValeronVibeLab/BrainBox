param([string]$BuildPath,[switch]$TestStartup,[ValidateSet('Public')][string]$BrainBoxEdition='Public')
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BrainBoxPackaging.ps1')
$root=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if($BuildPath){
    $build=(Resolve-Path -LiteralPath $BuildPath).Path
    Assert-BrainBoxPayload $build Public
    Assert-BrainBoxPayloadManifest $build
    & (Join-Path $build 'llama-server.exe') --version
    if($LASTEXITCODE -ne 0){throw 'Runtime failed.'}
    if($TestStartup){
        if(!(Test-BrainBoxWithinPath $build ([IO.Path]::GetTempPath()))){throw 'Startup checks require a temporary build.'}
        $marker=Join-Path $build 'portable-profile.enabled';$profile=Join-Path $build 'Profile'
        if((Test-Path $marker) -or (Test-Path $profile)){throw 'Profile already exists.'}
        New-Item -ItemType File -Path $marker | Out-Null
        $process=$null
        try {
            $process=Start-Process -FilePath (Join-Path $build 'LunaLocalLlm.exe') -WindowStyle Hidden -PassThru
            $ready=Join-Path $profile 'LunaLocalLlm\startup-verification.json'
            for($i=0;$i -lt 60 -and !(Test-Path $ready) -and !$process.HasExited;$i++){Start-Sleep -Milliseconds 500;$process.Refresh()}
            if(!(Test-Path $ready)){throw 'Startup verification failed.'}
            Write-Host 'Public startup passed.'
        } finally {
            if($process -and !$process.HasExited){Stop-Process -Id $process.Id;$process.WaitForExit()}
            if(Test-Path $profile){Remove-Item -LiteralPath $profile -Recurse -Force}
            Remove-Item -LiteralPath $marker -Force
        }
        Assert-BrainBoxPayloadManifest $build
    }
    return
}
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('BrainBox-tests-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    foreach($project in @('LunaLocalLlm\Tests\BrainBox.Statistics.Tests.csproj','LunaLocalLlm\Tests\ContextInspector\BrainBox.ContextInspector.Tests.csproj','BrainBox.Tests\BrainBox.Tests.csproj','BrainBox.UiSmoke.Tests\BrainBox.UiSmoke.Tests.csproj','LunaLocalLlm\Tests\SharedPreferences\SharedPreferences.csproj')){
        $name=[IO.Path]::GetFileNameWithoutExtension($project)
        $out=Join-Path $scratch $name
        & dotnet build (Join-Path $root $project) -c Release --artifacts-path (Join-Path $scratch 'artifacts') -o $out -p:BrainBoxEdition=Public -p:ExcludeLlamaRuntime=true
        if($LASTEXITCODE -ne 0){throw "Test build failed: $name"}
        New-Item -ItemType File -Path (Join-Path $out 'portable-profile.enabled') | Out-Null
        & dotnet (Join-Path $out "$name.dll")
        if($LASTEXITCODE -ne 0){throw "Test failed: $name"}
    }
} finally {
    if(!(Test-BrainBoxWithinPath $scratch ([IO.Path]::GetTempPath()))){throw 'Invalid scratch path.'}
    Remove-Item -LiteralPath $scratch -Recurse -Force
}
