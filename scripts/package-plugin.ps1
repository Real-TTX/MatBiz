#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Builds an assembly plugin and packs it as the ZIP that Administration > Plugins installs: plugin.json and the plugin's DLL(s), nothing else.
.DESCRIPTION
    The SDK (MatBiz.Sdk, MatBiz.Core), the framework and EF Core come from MatBiz itself and are left out of the package. Other DLLs a plugin needs
    (a library of its own) are named with -Include. The package lands in artifacts/<id>-<version>.zip.
.PARAMETER Project
    The folder of the plugin project (default: the sample plugin).
.PARAMETER Include
    Further DLL names to pack besides the entry assembly of plugin.json.
.EXAMPLE
    ./scripts/package-plugin.ps1
.EXAMPLE
    ./scripts/package-plugin.ps1 -Project plugins/Acme.Hello -Include Acme.Common.dll
#>
param(
    [string]$Project = 'plugins/MatBiz.Plugins.Sample',
    [string[]]$Include = @()
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$folder = Join-Path $root $Project
$manifest = Get-Content (Join-Path $folder 'plugin.json') -Raw | ConvertFrom-Json
if ($manifest.kind -ne 'assembly') { throw 'Only assembly plugins are packed; a remote plugin is installed with its plugin.json alone.' }

dotnet build $folder -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The build of the plugin failed.' }

$csproj = Get-ChildItem $folder -Filter *.csproj | Select-Object -First 1
$output = Join-Path $folder 'bin/Release/net10.0'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('mb-plugin-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $stage | Out-Null
try {
    Copy-Item (Join-Path $folder 'plugin.json') $stage
    foreach ($dll in @($manifest.entryAssembly) + $Include) {
        Copy-Item (Join-Path $output $dll) $stage
    }

    $artifacts = Join-Path $root 'artifacts'
    New-Item -ItemType Directory -Force $artifacts | Out-Null
    $zip = Join-Path $artifacts "$($manifest.id)-$($manifest.version).zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
    Write-Host "Plugin $($manifest.id) $($manifest.version) packed: $zip" -ForegroundColor Green
    Write-Host 'Install it on Administration > Plugins (upload), confirm the rights, activate, restart.'
}
finally {
    Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
}
