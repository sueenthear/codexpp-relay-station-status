$ErrorActionPreference = 'Stop'
$manager = Join-Path $PSScriptRoot '..\CodexPlusPlus-2.9.0\apps\codex-plus-manager'
foreach ($file in @('usage-page.html', 'usage-page.tsx', 'usage-panel.css', 'usage-vite.config.mts')) {
  Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $manager
}
Push-Location -LiteralPath $manager
try {
  & npm.cmd exec -- vite build --config usage-vite.config.mts
  if ($LASTEXITCODE -ne 0) { throw 'Usage view bundle failed.' }
} finally {
  Pop-Location
}
Copy-Item -LiteralPath (Join-Path $manager '..\..\LICENSE') -Destination (Join-Path $PSScriptRoot 'usage-web\LICENSE')
