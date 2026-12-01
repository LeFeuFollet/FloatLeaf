param(
    [string]$Reader = (Join-Path $PSScriptRoot '..\..\FloatLeaf.exe'),
    [switch]$DedicatedDesktop
)
$ErrorActionPreference = 'Stop'
$hosted = $env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_OS -eq 'Windows' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted'
if (-not $hosted -and -not $DedicatedDesktop) {
    throw 'This test sends real keyboard and wheel input. Run it on a hosted Windows runner or pass -DedicatedDesktop on a dedicated test desktop.'
}
if (Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'FloatLeaf')) {
    throw 'Use a fresh Windows test profile. An existing FloatLeaf data folder was found.'
}
$tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$work = Join-Path $tempRoot ('FloatLeaf-Hold-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Copy-Item -LiteralPath $Reader -Destination (Join-Path $work 'FloatLeaf.exe')
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $test = Join-Path $work 'HoldTest.exe'
    $wpf = Join-Path (Split-Path $csc) 'WPF'
    & $csc /nologo /langversion:5 /codepage:65001 "/out:$test" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll "/reference:$wpf\WindowsBase.dll" "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" (Join-Path $PSScriptRoot 'HoldTest.cs')
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & $test --dedicated-input-desktop
    exit $LASTEXITCODE
} finally {
    $owned = Get-Item -LiteralPath $work
    if ($owned.Parent.FullName -eq $tempRoot -and $owned.Name -match '^FloatLeaf-Hold-[0-9a-f]{32}$' -and
        -not ($owned.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $owned.FullName -Recurse -Force
    }
}
