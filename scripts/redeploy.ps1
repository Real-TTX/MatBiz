#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Rebuilds the MatBiz image from this folder and redeploys the stack "local" (docker-compose.local.yml).
.DESCRIPTION
    Always rebuilds the image from the current source and recreates the container; the database and the data volume stay.
    The version of a local build is "local-<builddate>". The build needs NUGET_AUTH_TOKEN (a token with read:packages for
    GitHub Packages); when it is not set, the token of the GitHub CLI is taken (gh auth refresh -s read:packages once).
    Meant for the owner's machine: agents build and test on the server, never against Docker Desktop on the development PC.
.PARAMETER Fresh
    Also deletes the data and database volumes first (clean start).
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
    if (-not $env:NUGET_AUTH_TOKEN) {
        $env:NUGET_AUTH_TOKEN = (gh auth token)
        if (-not $env:NUGET_AUTH_TOKEN) { throw 'NUGET_AUTH_TOKEN is not set and "gh auth token" gave none.' }
    }

    $compose = @('compose', '-f', 'docker-compose.local.yml')

    # Windows PowerShell 5.1 turns the progress lines docker writes to stderr into errors; judge by the exit code instead.
    $ErrorActionPreference = 'Continue'

    if ($Fresh) {
        Write-Host 'Removing the stack and its volumes ...' -ForegroundColor Yellow
        docker @compose down -v
    }

    docker @compose up -d --build --remove-orphans
    if ($LASTEXITCODE -ne 0) { throw 'docker compose failed.' }

    Write-Host ''
    Write-Host "MatBiz local-$((Get-Date).ToUniversalTime().ToString('yyyyMMdd')) is running on http://localhost:2501" -ForegroundColor Green
    Write-Host 'pgAdmin: http://localhost:2502, PostgreSQL: localhost:12501 (matbiz / matbiz)' -ForegroundColor DarkGray
}
finally {
    Pop-Location
}
