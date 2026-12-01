param(
    [string]$Reader = (Join-Path $PSScriptRoot '..\..\FloatLeaf.exe'),
    [switch]$DedicatedDesktop,
    [switch]$HoldOnly
)
$ErrorActionPreference = 'Stop'
$tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$work = Join-Path $tempRoot ('FloatLeaf-Hold-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Copy-Item -LiteralPath $Reader -Destination (Join-Path $work 'FloatLeaf.exe')
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $test = Join-Path $work 'HoldTest.exe'
    $wpf = Join-Path (Split-Path $csc) 'WPF'
    & $csc /nologo /langversion:5 /codepage:65001 "/out:$test" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll "/reference:$wpf\WindowsBase.dll" "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" (Join-Path $PSScriptRoot 'HoldTest.cs') (Join-Path $PSScriptRoot 'LocalDesktop.cs')
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    $env:FLOATLEAF_TEST_HOLD_ONLY = if ($HoldOnly) { '1' } else { '0' }
    if ($DedicatedDesktop) {
        & $test --dedicated-input-desktop
    } else {
        & $test --local-input-desktop
    }
    $result = $LASTEXITCODE
    $log = Join-Path $work 'local-test.log'
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Encoding UTF8 }
    exit $result
} finally {
    $owned = Get-Item -LiteralPath $work
    if ($owned.Parent.FullName -eq $tempRoot -and $owned.Name -match '^FloatLeaf-Hold-[0-9a-f]{32}$' -and
        -not ($owned.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $owned.FullName -Recurse -Force
    }
}
