[CmdletBinding()]
param([switch]$CoreOnly, [string]$Filter)

$ErrorActionPreference = 'Stop'
$options = @()
if ($CoreOnly) { $options += '--core-only' }
if ($Filter) { $options += @('--filter', $Filter) }
& python -B -u (Join-Path $PSScriptRoot 'run_handbook.py') @options
exit $LASTEXITCODE
