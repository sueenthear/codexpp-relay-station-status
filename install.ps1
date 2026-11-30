$ErrorActionPreference = 'Stop'
$source = $PSScriptRoot
$dest = Join-Path $env:APPDATA 'Codex++\user_scripts\relay-station-status'
$manifest = Join-Path $dest 'codexpp.json'
if (Test-Path -LiteralPath $dest) {
  if (!(Test-Path -LiteralPath $manifest) -or (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).id -ne 'relay-station-status') {
    throw 'The installation path is already in use.'
  }
} else {
  $null = New-Item -Path $dest -ItemType Directory
}
$version = (Get-Content -LiteralPath (Join-Path $source 'codexpp.json') -Raw | ConvertFrom-Json).version
foreach ($file in @('renderer.js', 'backend.mjs', 'suppliers.mjs', 'usage-data.mjs', 'codexpp.json')) {
  $from = Join-Path $source $file
  $to = Join-Path $dest $file
  if (!(Test-Path -LiteralPath $to) -or (Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) {
    Copy-Item -LiteralPath $from -Destination $to
  }
}
$windowExecutable = "details-window-v$version.exe"
Copy-Item -LiteralPath (Join-Path $source 'details-window.exe') -Destination (Join-Path $dest $windowExecutable) -Force
$webview = Join-Path $source '..\webview2'
foreach ($file in @('lib\net462\Microsoft.Web.WebView2.Core.dll', 'lib\net462\Microsoft.Web.WebView2.Wpf.dll',
    'runtimes\win-x64\native\WebView2Loader.dll')) {
  $from = Join-Path $webview $file
  $to = Join-Path $dest (Split-Path $file -Leaf)
  if (!(Test-Path -LiteralPath $to) -or (Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) {
    Copy-Item -LiteralPath $from -Destination $to -Force
  }
}
Copy-Item -LiteralPath (Join-Path $source 'usage-web') -Destination $dest -Recurse -Force
& (Join-Path $source '..\extension-mcp.ps1') -Name reload -TimeoutSeconds 12
