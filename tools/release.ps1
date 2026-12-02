# Gera a versao de distribuicao: publica o app em Release (com o .NET embutido) e monta o instalador.
# Uso: tools\release.ps1
# Saida: dist\Turbo-Setup-<versao>.exe
$ErrorActionPreference = 'Stop'
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'src\Turbo.App\Turbo.App.csproj'
$version = ([xml](Get-Content $proj)).Project.PropertyGroup[0].Version
$publish = Join-Path $root 'publish'
$iscc = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
if (-not (Test-Path $iscc)) { $iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' }
if (-not (Test-Path $iscc)) { throw 'Inno Setup 6 nao encontrado. Instale com: winget install JRSoftware.InnoSetup' }

Get-Process Turbo -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $proj -c Release -r win-x64 --self-contained true -o $publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou' }
Get-ChildItem $publish -Filter *.pdb -Recurse | Remove-Item -Force

& $iscc "/DAppVersion=$version" /Q (Join-Path $root 'installer\turbo.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup falhou' }
$setup = Get-Item (Join-Path $root "dist\Turbo-Setup-$version.exe")
"instalador: $($setup.FullName) ($([math]::Round($setup.Length / 1MB, 1)) MB)"
"sha256: $((Get-FileHash $setup.FullName -Algorithm SHA256).Hash)"
