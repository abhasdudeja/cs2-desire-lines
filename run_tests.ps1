# Runs every game-free test of the mod (three C# test projects, the OdUiHost self test, the Python parity tests, node --test in ui/).
# The game is not needed and never touched. Usage:  .\run_tests.ps1   [-NoNode]
param([switch]$NoNode)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$py = (Get-Command python -ErrorAction SilentlyContinue)
if (-not $py) { $py = (Get-Command py -ErrorAction SilentlyContinue) }
if (-not $py) { Write-Error 'python is needed to run run_tests.py (or run the commands in README.md by hand)'; exit 2 }
$argsList = @("$root\run_tests.py")
if ($NoNode) { $argsList += '--no-node' }
& $py.Source @argsList
exit $LASTEXITCODE
