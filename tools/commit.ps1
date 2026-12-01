# Commit e push com mensagem em arquivo (evita problemas de aspas e acentos no terminal).
# Uso: tools\commit.ps1 -Title 'feat: ...' -Body 'linha 1|linha 2' [-ReadmeFrom '| 4 | Backups | A fazer |' -ReadmeTo '| 4 | Backups | Feito |']
param([Parameter(Mandatory)][string]$Title, [string]$Body = '', [string]$ReadmeFrom, [string]$ReadmeTo)
$root = Split-Path $PSScriptRoot -Parent
$utf8 = New-Object Text.UTF8Encoding $false
if ($ReadmeFrom) {
    $f = Join-Path $root 'README.md'
    $c = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8)
    if ($c.Contains($ReadmeFrom)) { [IO.File]::WriteAllText($f, $c.Replace($ReadmeFrom, $ReadmeTo), $utf8) } else { "README: trecho nao encontrado ($ReadmeFrom)" }
}
$msg = $Title + "`n`n" + ($Body -replace '\|', "`n") + "`n`nCo-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>"
$file = Join-Path $root '.shots\msg.txt'
New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
[IO.File]::WriteAllText($file, $msg, $utf8)
Push-Location $root
git add -A 2>$null
git commit -q -F $file 2>$null
git push -q 2>$null
git log --oneline | Select-Object -First 1
git status -sb | Select-Object -First 2
Pop-Location
