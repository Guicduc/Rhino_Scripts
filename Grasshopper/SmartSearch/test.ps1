# Compila e roda os testes do motor de busca (nao precisa do Rhino).
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path ([System.IO.Path]::GetTempPath()) "SmartSearchTests-$PID.exe"

$sources = @(
    "src\SearchEngine.cs",
    "src\Translations.cs",
    "src\Popularity.cs",
    "src\UsageStore.cs",
    "tests\EngineTests.cs"
) | ForEach-Object { Join-Path $root $_ }

& $compiler /nologo /langversion:5 /codepage:65001 /target:exe /out:$out /r:System.dll /r:System.Core.dll $sources
if ($LASTEXITCODE -ne 0) { throw "Falha na compilacao dos testes." }

try {
    & $out
    if ($LASTEXITCODE -ne 0) { throw "Testes falharam." }
}
finally {
    Remove-Item -LiteralPath $out -Force -ErrorAction SilentlyContinue
}
