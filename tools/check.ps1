# Compila, roda os testes e salva uma captura de cada tela pedida em .shots\.
# Uso: tools\check.ps1 -Pages backups,sistema [-Wait 8000]
param([string[]]$Pages = @(), [int]$Wait = 8000, [switch]$NoTest)
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
$root = Split-Path $PSScriptRoot -Parent
Get-Process Turbo -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
$build = dotnet build (Join-Path $root 'Turbo.slnx') -c Debug --nologo -v q 2>&1
$bad = $build | Select-String -Pattern ' error | warning ' | ForEach-Object { ($_.Line.Trim() -replace [regex]::Escape($root + '\'), '') } | Select-Object -Unique -First 12
if ($bad) { $bad | ForEach-Object { $_.Substring(0, [Math]::Min(300, $_.Length)) } }
if ($build | Select-String -Pattern ' error ') { 'BUILD FALHOU'; exit 1 }
'build ok'
if (-not $NoTest) {
    dotnet test (Join-Path $root 'Turbo.slnx') --nologo -v q --no-build 2>&1 | Select-String -Pattern 'Aprovado!|Com falha|\[FAIL\]|Reprovado' | Select-Object -Last 6 | ForEach-Object { $_.Line.Trim() }
}
$exe = Join-Path $root 'src\Turbo.App\bin\Debug\net10.0-windows\Turbo.exe'
New-Item -ItemType Directory -Force (Join-Path $root '.shots') | Out-Null
foreach ($pg in ($Pages -join ',' -split ',' | Where-Object { $_ })) {
    # "sistema:apps" vira o arquivo sistema-apps.png
    $shot = Join-Path $root ".shots\$($pg -replace ':', '-').png"
    Remove-Item $shot -ErrorAction SilentlyContinue
    $p = Start-Process -FilePath $exe -ArgumentList '--page', $pg, '--shot', $shot, '--wait', $Wait -PassThru
    if (-not $p.WaitForExit(90000)) { $p.Kill(); "$pg TRAVOU" } else { "$pg exit=$($p.ExitCode) captura=$(Test-Path $shot)" }
}
