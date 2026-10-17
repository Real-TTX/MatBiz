#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Rebuilds the MatBiz container and redeploys the dev stack (the project's live-reload / test workflow).
.DESCRIPTION
    Always rebuilds the image from the current source and recreates the container; the database and the data volume stay.
    The version of a local build is "local-<builddate>".
.PARAMETER Fresh
    Also deletes the data and database volumes first (clean start, the setup page appears again).
.EXAMPLE
    ./scripts/redeploy.ps1
.EXAMPLE
    ./scripts/redeploy.ps1 -Fresh
#>
param(
    [switch]$Fresh
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $env:MATBIZ_CHANNEL = 'local'
    $env:MATBIZ_BUILD_DATE = (Get-Date).ToUniversalTime().ToString('yyyyMMdd')

    $compose = @('compose', '-f', 'docker-compose.dev.yml')

    # Windows PowerShell 5.1 turns the progress lines docker writes to stderr into errors; judge by the exit code instead.
    $ErrorActionPreference = 'Continue'

    if ($Fresh) {
        Write-Host 'Removing the stack and its volumes ...' -ForegroundColor Yellow
        docker @compose down -v
    }

    docker @compose up -d --build --remove-orphans
    if ($LASTEXITCODE -ne 0) { throw 'docker compose failed.' }

    Write-Host ''
    Write-Host "MatBiz local-$($env:MATBIZ_BUILD_DATE) is running on http://localhost:2501" -ForegroundColor Green
    Write-Host 'pgAdmin: http://localhost:2502 (admin@matbiz.example.com / matbiz)' -ForegroundColor DarkGray
}
finally {
    Pop-Location
}
