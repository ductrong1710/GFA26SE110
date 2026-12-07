param([string]$PostgresBin)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Test-Postgres.ps1') -PostgresBin $PostgresBin -Configuration Release -PaidBrowserTests
