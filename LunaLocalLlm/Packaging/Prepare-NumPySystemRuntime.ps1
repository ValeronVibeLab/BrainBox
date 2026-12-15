param([Parameter(Mandatory=$true)][string]$RuntimeRoot)
$ErrorActionPreference = 'Stop'

$site = Join-Path $RuntimeRoot 'Lib\site-packages'
$numpyMeta = Get-ChildItem (Join-Path $site 'numpy-*.dist-info') -Directory | Select-Object -First 1
if (-not $numpyMeta -or -not (Select-String -LiteralPath (Join-Path $numpyMeta.FullName 'METADATA') -SimpleMatch 'Version: 2.5.4' -Quiet)) {
    throw 'Expected NumPy 2.5.4 in the voice runtime. Review this patch before changing the NumPy version.'
}

$dllName = 'msvcp140-a4c2229bdc2a2a630acdc095b4d86008.dll'
$dllPath = Join-Path (Join-Path $site 'numpy.libs') $dllName
if (-not (Test-Path -LiteralPath $dllPath)) { throw "Expected NumPy runtime DLL is missing: $dllName" }
$dll = Get-Item -LiteralPath $dllPath
if ($dll.VersionInfo.FileVersion -ne '14.40.33810.0') { throw "Unexpected NumPy runtime DLL version: $($dll.VersionInfo.FileVersion)" }
$hash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash
if ($hash -ne 'A4C2229BDC2A2A630ACDC095B4D86008E5C3E3BC7773174354F3DA4F5BEB9CDE') { throw "Unexpected NumPy runtime DLL hash: $hash" }

$oldName = [Text.Encoding]::ASCII.GetBytes($dllName)
$newName = [Text.Encoding]::ASCII.GetBytes('msvcp140.dll')
$files = @(
    (Join-Path $site 'numpy\_core\_multiarray_umath.cp314-win_amd64.pyd'),
    (Join-Path $site 'numpy\fft\_pocketfft_umath.cp314-win_amd64.pyd')
)
foreach ($file in $files) {
    if (-not (Test-Path -LiteralPath $file)) { throw "Expected NumPy extension is missing: $file" }
    $bytes = [IO.File]::ReadAllBytes($file)
    $matches = [Collections.Generic.List[int]]::new()
    for ($i = 0; $i -le $bytes.Length - $oldName.Length; $i++) {
        $equal = $true
        for ($j = 0; $j -lt $oldName.Length; $j++) { if ($bytes[$i + $j] -ne $oldName[$j]) { $equal = $false; break } }
        if ($equal) { $matches.Add($i); $i += $oldName.Length - 1 }
    }
    if ($matches.Count -ne 1) { throw "Expected one hashed runtime reference in $([IO.Path]::GetFileName($file)); found $($matches.Count). No extension was modified." }
    $offset = $matches[0]
    [Array]::Copy($newName, 0, $bytes, $offset, $newName.Length)
    for ($i = $newName.Length; $i -lt $oldName.Length; $i++) { $bytes[$offset + $i] = 0 }
    [IO.File]::WriteAllBytes($file, $bytes)
    $verified = [IO.File]::ReadAllBytes($file)
    for ($i = 0; $i -lt $newName.Length; $i++) { if ($verified[$offset + $i] -ne $newName[$i]) { throw "Patched import verification failed: $file" } }
    if ($verified[$offset + $newName.Length] -ne 0) { throw "Patched import is not null-terminated: $file" }
    for ($i = 0; $i -lt $oldName.Length; $i++) { if ($verified[$offset + $i] -ne $oldName[$i]) { break }; if ($i -eq $oldName.Length - 1) { throw "Hashed import remains after patch: $file" } }
}

$record = Join-Path $numpyMeta.FullName 'RECORD'
$lines = [IO.File]::ReadAllLines($record)
$patchedRelativePaths = @('numpy/_core/_multiarray_umath.cp314-win_amd64.pyd','numpy/fft/_pocketfft_umath.cp314-win_amd64.pyd')
foreach ($relative in $patchedRelativePaths) {
    $target = Join-Path $site ($relative.Replace('/', '\'))
    $matching = @($lines | Where-Object { $_.StartsWith($relative + ',', [StringComparison]::Ordinal) })
    if ($matching.Count -ne 1) { throw "NumPy RECORD must contain exactly one entry for $relative." }
    $data = [IO.File]::ReadAllBytes($target)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = [Convert]::ToBase64String($sha.ComputeHash($data)).TrimEnd('=').Replace('+','-').Replace('/','_') }
    finally { $sha.Dispose() }
    $updated = "$relative,sha256=$digest,$($data.Length)"
    $index = [Array]::IndexOf($lines, $matching[0])
    $lines[$index] = $updated
}
$dllRows = @($lines | Where-Object { $_.StartsWith("numpy.libs/$dllName,", [StringComparison]::Ordinal) })
if ($dllRows.Count -ne 1) { throw 'NumPy RECORD did not contain exactly one entry for the bundled runtime DLL.' }
$remaining = @($lines | Where-Object { -not $_.StartsWith("numpy.libs/$dllName,", [StringComparison]::Ordinal) })
[IO.File]::WriteAllText($record, ($remaining -join "`r`n") + "`r`n", [Text.UTF8Encoding]::new($false))
Remove-Item -LiteralPath $dllPath
if (Test-Path -LiteralPath $dllPath) { throw 'The NumPy-bundled hash-named runtime DLL was not removed.' }
Write-Host 'NumPy will use the standard msvcp140.dll name from the installed Microsoft Visual C++ Redistributable (x64). Patched two verified NumPy 2.5.4 imports.'
