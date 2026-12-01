# Liga uma tela nova ao app: cria o code-behind, registra o DataTemplate na janela
# e troca o marcador "em breve" da navegacao pelo ViewModel real.
# Uso: tools\add-view.ps1 -Name Backups -NavId backups -Ctor 'new BackupsViewModel(this, Engine)'
param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$NavId, [Parameter(Mandatory)][string]$Ctor)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$utf8 = New-Object Text.UTF8Encoding $false
function Read-Text($rel) { [IO.File]::ReadAllText((Join-Path $root $rel), [Text.Encoding]::UTF8).Replace("`r`n", "`n") }

$cb = Join-Path $root "src\Turbo.App\Views\${Name}View.xaml.cs"
if (-not (Test-Path $cb)) {
    [IO.File]::WriteAllText($cb, "using System.Windows.Controls;`n`nnamespace Turbo.App.Views;`n`npublic partial class ${Name}View : UserControl`n{`n    public ${Name}View() => InitializeComponent();`n}`n", $utf8)
}

$w = Read-Text 'src\Turbo.App\MainWindow.xaml'
if (-not $w.Contains("vm:${Name}ViewModel}")) {
    $anchor = '        <DataTemplate DataType="{x:Type vm:PlaceholderPageViewModel}">'
    if (-not $w.Contains($anchor)) { throw 'ancora do DataTemplate' }
    $w = $w.Replace($anchor, "        <DataTemplate DataType=`"{x:Type vm:${Name}ViewModel}`">`n            <views:${Name}View/>`n        </DataTemplate>`n`n$anchor")
    [IO.File]::WriteAllText((Join-Path $root 'src\Turbo.App\MainWindow.xaml'), $w, $utf8)
}

$m = Read-Text 'src\Turbo.App\ViewModels\MainViewModel.cs'
$rx = [regex]("(new NavItem\(`"$NavId`", `"[^`"]+`", Icons\.\w+, )\(\) => Soon\(.*\)\)\);")
if ($rx.IsMatch($m)) {
    $m = $rx.Replace($m, { param($x) $x.Groups[1].Value + "() => $Ctor));" })
    [IO.File]::WriteAllText((Join-Path $root 'src\Turbo.App\ViewModels\MainViewModel.cs'), $m, $utf8)
}
"tela $Name ligada"
