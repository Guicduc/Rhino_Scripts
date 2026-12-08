# Abre uma instancia separada do Rhino, carrega o Grasshopper e roda o autoteste do SmartSearch.
# Usa uma pasta de dados temporaria: nao mexe nos seus favoritos/historico.
param(
    [ValidateSet(7, 8)]
    [int]$RhinoVersion = 7
)

$ErrorActionPreference = "Stop"
$rhinoExe = "C:\Program Files\Rhino $RhinoVersion\System\Rhino.exe"
$installed = "C:\Program Files\Rhino $RhinoVersion\Plug-ins\Grasshopper\Components\SmartSearch.gha"
if (!(Test-Path $installed)) { throw "Instale antes: .\build.ps1 -Install" }

$log = Join-Path $env:TEMP "SmartSearch-SelfTest.log"
$data = Join-Path $env:TEMP "SmartSearch-SelfTest-Data"
Remove-Item -LiteralPath $log -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue
$env:SMARTSEARCH_SELFTEST_LOG = $log
$env:SMARTSEARCH_DATA_DIR = $data
$existing = @(Get-Process Rhino -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)

try {
    Start-Process -FilePath $rhinoExe -ArgumentList '/nosplash /notemplate /runscript="_Grasshopper"'
    $deadline = [DateTime]::UtcNow.AddSeconds(150)
    while ([DateTime]::UtcNow -lt $deadline -and !(Test-Path -LiteralPath $log)) {
        Start-Sleep -Milliseconds 500
    }
    if (!(Test-Path -LiteralPath $log)) {
        throw "O Grasshopper nao produziu o relatorio em 150 s."
    }
    Start-Sleep -Milliseconds 300
    $lines = Get-Content -LiteralPath $log
    $lines | ForEach-Object { Write-Host $_ }
    if ($lines.Count -eq 0 -or $lines[0] -ne "PASS") { throw "Autoteste falhou." }
}
finally {
    Get-Process Rhino -ErrorAction SilentlyContinue | Where-Object { $existing -notcontains $_.Id } | ForEach-Object {
        Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    }
    Remove-Item Env:\SMARTSEARCH_SELFTEST_LOG -ErrorAction SilentlyContinue
    Remove-Item Env:\SMARTSEARCH_DATA_DIR -ErrorAction SilentlyContinue
}
