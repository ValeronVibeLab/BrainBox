param(
    [Parameter(Mandatory=$true)][string]$BuildPath,
    [Parameter(Mandatory=$true)][string]$ArchivePath
)
$ErrorActionPreference='Stop'
$build=(Resolve-Path -LiteralPath $BuildPath).Path
if(-not(Test-Path -LiteralPath (Join-Path $build 'LunaLocalLlm.exe'))){throw 'Build folder has no BrainBox executable.'}
foreach($name in 'Profile','portable-profile.enabled'){
    if(Test-Path -LiteralPath (Join-Path $build $name)){throw "Private profile payload found: $name"}
}
$archive=[IO.Path]::GetFullPath($ArchivePath)
if(Test-Path -LiteralPath $archive){throw 'Archive already exists; choose a new path.'}
$parent=Split-Path $archive -Parent
if(-not(Test-Path -LiteralPath $parent)){New-Item -ItemType Directory -Force -Path $parent | Out-Null}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($build,$archive,[IO.Compression.CompressionLevel]::Optimal,$false)
$hash=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash *$([IO.Path]::GetFileName($archive))" | Set-Content -LiteralPath "$archive.sha256" -Encoding ascii
Write-Host "Package: $archive"
Write-Host "SHA256: $hash"
