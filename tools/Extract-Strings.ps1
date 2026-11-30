<#
.SYNOPSIS
  Collects every English string the app shows into tools\l10n\english.json, and checks translations.
    Extract-Strings.ps1              update english.json
    Extract-Strings.ps1 -Pseudo      also write Strings\pseudo.json (every string in ⟦brackets⟧, for finding untranslated text)
    Extract-Strings.ps1 -Check       check every Strings\*.json against english.json
    Extract-Strings.ps1 -Check spa   check one language
  See tools\l10n\TRANSLATING.md.
#>
param([switch]$Check, [switch]$Pseudo, [Parameter(Position = 0)][string]$Language)
$a = @()
if ($Check) { $a += '-Check'; if ($Language) { $a += $Language } }
if ($Pseudo) { $a += '-Pseudo' }
[Console]::OutputEncoding = [Text.Encoding]::UTF8
# Checks run without rebuilding, so many can run at once (run once with no arguments to build).
if ($Check) { dotnet run --no-build --file (Join-Path $PSScriptRoot 'l10n\Strings.cs') -- @a }
else { dotnet run --file (Join-Path $PSScriptRoot 'l10n\Strings.cs') -- @a }
exit $LASTEXITCODE
