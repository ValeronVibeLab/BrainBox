# Исторический маршрут сборки Core 0.3.1-beta. Для текущей версии используйте Build-BrainBoxCore.ps1.
param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\artifacts\BrainBox-Beta-0.3.1-win-x64'),
    [string]$LlamaRuntimeSource = (Join-Path $PSScriptRoot '..\bin\Release\net10.0-windows')
)
& (Join-Path $PSScriptRoot 'Build-BrainBoxCore.ps1') -OutputPath $OutputPath -LlamaRuntimeSource $LlamaRuntimeSource
