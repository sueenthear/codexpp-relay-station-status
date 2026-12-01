param([switch]$CheckUsageTabs)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$names = @(
  'WPF\PresentationCore.dll',
  'WPF\PresentationFramework.dll',
  'WPF\WindowsBase.dll',
  'System.Xaml.dll',
  'System.Windows.Forms.dll',
  'System.Drawing.dll',
  'System.Security.dll',
  'System.Web.Extensions.dll'
)
$references = $names | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$webview = Join-Path $PSScriptRoot '..\webview2\lib\net462'
$references += @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll') |
  ForEach-Object { '/reference:' + (Join-Path $webview $_) }
$entry = if ($CheckUsageTabs) { 'CheckUsageTabs.cs' } else { 'DetailsWindow.cs' }
$exeName = if ($CheckUsageTabs) { 'check-usage-tabs.exe' } else { 'details-window.exe' }
$output = '/out:' + (Join-Path $PSScriptRoot $exeName)
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 $output @references `
  (Join-Path $PSScriptRoot $entry) (Join-Path $PSScriptRoot 'SupplierPanel.cs') `
  (Join-Path $PSScriptRoot 'UsagePane.cs') (Join-Path $PSScriptRoot 'WindowLifetime.cs')
if ($LASTEXITCODE -ne 0) { throw 'Details window compilation failed.' }
if (!$CheckUsageTabs) {
  $version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'codexpp.json') -Raw | ConvertFrom-Json).version
  Copy-Item -LiteralPath (Join-Path $PSScriptRoot $exeName) -Destination (Join-Path $PSScriptRoot "details-window-v$version.exe") -Force
}
if ($CheckUsageTabs) {
  foreach ($name in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll')) {
    Copy-Item -LiteralPath (Join-Path $webview $name) -Destination $PSScriptRoot -Force
  }
  Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\webview2\runtimes\win-x64\native\WebView2Loader.dll') -Destination $PSScriptRoot -Force
}
