# Compila SmartSearch.gha e (opcionalmente) instala na pasta de componentes do Grasshopper.
param(
    [ValidateSet(7, 8)]
    [int]$RhinoVersion = 7,
    [switch]$Install,
    [switch]$RunTests
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$rhinoSystem = "C:\Program Files\Rhino $RhinoVersion\System"
$ghFolder = "C:\Program Files\Rhino $RhinoVersion\Plug-ins\Grasshopper"
$compiler = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$netstandard = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\netstandard.dll"
$refs = @(
    (Join-Path $rhinoSystem "RhinoCommon.dll"),
    (Join-Path $rhinoSystem "Eto.dll"),
    (Join-Path $ghFolder "Grasshopper.dll"),
    (Join-Path $ghFolder "GH_IO.dll"),
    $netstandard
)
foreach ($required in @($compiler) + $refs) {
    if (!(Test-Path $required)) { throw "Dependencia nao encontrada: $required" }
}

if ($RunTests) {
    & (Join-Path $root "test.ps1")
}

$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force $dist | Out-Null
$output = Join-Path $dist "SmartSearch-Rhino$RhinoVersion.gha"
$buildOutput = Join-Path ([System.IO.Path]::GetTempPath()) "SmartSearch-$PID.gha"

$sources = @(
    "SearchEngine.cs",
    "Translations.cs",
    "Popularity.cs",
    "UsageStore.cs",
    "SearchPopup.cs",
    "SmartSearchPlugin.cs",
    "SelfTest.cs"
) | ForEach-Object { Join-Path $root "src\$_" }

$refArgs = $refs | ForEach-Object { "/r:$_" }
& $compiler /nologo /langversion:5 /codepage:65001 /optimize+ /target:library /out:$buildOutput `
    $refArgs /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $sources
if ($LASTEXITCODE -ne 0) {
    Remove-Item -LiteralPath $buildOutput -Force -ErrorAction SilentlyContinue
    throw "Falha na compilacao (codigo $LASTEXITCODE)."
}
Copy-Item $buildOutput $output -Force
Remove-Item -LiteralPath $buildOutput -Force -ErrorAction SilentlyContinue
Write-Host "Criado: $output"

if ($Install) {
    $target = Join-Path $ghFolder "Components\SmartSearch.gha"
    try {
        Copy-Item $output $target -Force
    }
    catch [System.IO.IOException] {
        # Grasshopper aberto trava o arquivo, mas o Windows permite mover uma DLL carregada.
        # A sessao aberta continua com a versao antiga; a nova vale no proximo inicio do Rhino.
        $old = Join-Path ([System.IO.Path]::GetTempPath()) ("SmartSearch-old-" + [DateTime]::Now.Ticks + ".gha")
        Move-Item -LiteralPath $target -Destination $old -Force
        Copy-Item $output $target -Force
        Write-Host "O Grasshopper estava aberto: versao antiga movida para $old"
    }
    Write-Host "Instalado: $target  (reinicie o Rhino/Grasshopper)"
}
