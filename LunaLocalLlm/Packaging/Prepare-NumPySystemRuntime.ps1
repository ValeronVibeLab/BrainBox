param([Parameter(Mandatory=$true)][string]$RuntimeRoot)
$ErrorActionPreference = 'Stop'

$site = Join-Path $RuntimeRoot 'Lib\site-packages'
$numpyMeta = Get-ChildItem (Join-Path $site 'numpy-*.dist-info') -Directory | Select-Object -First 1
if (-not $numpyMeta -or -not (Select-String -LiteralPath (Join-Path $numpyMeta.FullName 'METADATA') -SimpleMatch 'Version: 2.5.4' -Quiet)) {
    throw 'Expected NumPy 2.5.4 in the voice runtime. Review this patch before changing the NumPy version.'
}

$dllName = 'msvcp140-a4c2229bdc2a2a630acdc095b4d86008.dll'
$dllPath = Join-Path (Join-Path $site 'numpy.libs') $dllName
$newName = 'msvcp140.dll'
$files = @(
    (Join-Path $site 'numpy\_core\_multiarray_umath.cp314-win_amd64.pyd'),
    (Join-Path $site 'numpy\fft\_pocketfft_umath.cp314-win_amd64.pyd')
)
$record = Join-Path $numpyMeta.FullName 'RECORD'
$lines = [IO.File]::ReadAllLines($record)
$oldName = [Text.Encoding]::ASCII.GetBytes($dllName)
$newNameBytes = [Text.Encoding]::ASCII.GetBytes($newName)
$patchedRelativePaths = @('numpy/_core/_multiarray_umath.cp314-win_amd64.pyd','numpy/fft/_pocketfft_umath.cp314-win_amd64.pyd')
$hashedDlls = @(Get-ChildItem (Join-Path $site 'numpy.libs') -File -Filter 'msvcp140-*.dll' -ErrorAction SilentlyContinue)
if (Test-Path -LiteralPath $dllPath) {
    $dll = Get-Item -LiteralPath $dllPath
    if ($dll.VersionInfo.FileVersion -ne '14.40.33810.0') { throw "Unexpected NumPy runtime DLL version: $($dll.VersionInfo.FileVersion)" }
    $hash = (Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash
    if ($hash -ne 'A4C2229BDC2A2A630ACDC095B4D86008E5C3E3BC7773174354F3DA4F5BEB9CDE') { throw "Unexpected NumPy runtime DLL hash: $hash" }
    foreach ($file in $files) {
        if (-not (Test-Path -LiteralPath $file)) { throw "Expected NumPy extension is missing: $file" }
        $bytes = [IO.File]::ReadAllBytes($file)
        $text = [Text.Encoding]::ASCII.GetString($bytes)
        $matches = [Collections.Generic.List[int]]::new()
        for ($i = 0; $i -le $bytes.Length - $oldName.Length; $i++) {
            $equal = $true
            for ($j = 0; $j -lt $oldName.Length; $j++) { if ($bytes[$i + $j] -ne $oldName[$j]) { $equal = $false; break } }
            if ($equal) { $matches.Add($i); $i += $oldName.Length - 1 }
        }
        if ($matches.Count -ne 1 -or $text.Contains($newName)) { throw "Expected exactly one hashed import and no system import in $([IO.Path]::GetFileName($file)); found $($matches.Count). No extension was modified." }
        $offset = $matches[0]
        [Array]::Copy($newNameBytes, 0, $bytes, $offset, $newNameBytes.Length)
        for ($i = $newNameBytes.Length; $i -lt $oldName.Length; $i++) { $bytes[$offset + $i] = 0 }
        [IO.File]::WriteAllBytes($file, $bytes)
        $verified = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file))
        if (-not $verified.Contains($newName) -or $verified.Contains($dllName)) { throw "Patched import verification failed: $file" }
    }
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
    Write-Host 'NumPy runtime import was patched and verified in the output copy.'
} else {
    if ($hashedDlls.Count -ne 0) { throw "Unexpected hash-named NumPy Microsoft runtime DLL(s): $($hashedDlls.Name -join ', ')" }
    foreach ($relative in $patchedRelativePaths) {
        $file = Join-Path $site ($relative.Replace('/', '\'))
        if (-not (Test-Path -LiteralPath $file)) { throw "Expected NumPy extension is missing: $file" }
        $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file))
        if (-not $text.Contains($newName) -or $text.Contains('msvcp140-')) { throw "NumPy runtime state is neither the verified bundled form nor the system-runtime form: $file" }
    }
    if (@($lines | Where-Object { $_ -match '^numpy\.libs/msvcp140-[^,]+\.dll,' }).Count -ne 0) { throw 'NumPy RECORD lists a missing hash-named Microsoft runtime DLL.' }
    Write-Host 'NumPy imports already use the standard msvcp140.dll name; verified the system-runtime form in the output copy.'
}
if ((Get-ChildItem (Join-Path $site 'numpy.libs') -File -Filter 'msvcp140-*.dll' -ErrorAction SilentlyContinue).Count -gt 0) { throw 'A hash-named NumPy Microsoft runtime DLL remains in the output copy.' }
