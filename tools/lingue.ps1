# The texts a language still lacks (27 Dec 2026): for each file of src\Ripieno.Core\Localization how many, or for one
# language the list itself with its English beside, ready to be translated and added to its file.
#   tools\lingue.ps1                          how many texts each language lacks
#   tools\lingue.ps1 hu                       the ones Hungarian lacks, on the screen
#   tools\lingue.ps1 hu -Salva mancano.json   the same into a file
param([string]$Lingua, [string]$Salva)

$ErrorActionPreference = 'Stop'
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Ripieno.Core\Localization'
function Read-Texts([string]$code) { [IO.File]::ReadAllText((Join-Path $folder "$code.json")) | ConvertFrom-Json -AsHashtable }
$english = Read-Texts 'en'
function Get-Missing([string]$code) {
    $texts = Read-Texts $code
    $list = [ordered]@{}
    foreach ($key in $english.Keys | Sort-Object) { if (-not $key.StartsWith('@') -and -not $texts.ContainsKey($key)) { $list[$key] = $english[$key] } }
    $list
}
if (-not $Lingua) {
    Get-ChildItem $folder -Filter '*.json' | Where-Object { $_.BaseName -notin 'it', 'en' } |
        ForEach-Object { "$($_.BaseName): $((Get-Missing $_.BaseName).Count) su $(@($english.Keys | Where-Object { -not $_.StartsWith('@') }).Count)" }
    return
}
$json = Get-Missing $Lingua | ConvertTo-Json
if ($Salva) { [IO.File]::WriteAllText([IO.Path]::GetFullPath($Salva, $PWD.Path), $json) } else { $json }
