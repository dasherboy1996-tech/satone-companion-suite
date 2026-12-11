param([Parameter(Mandatory)][string]$ArchiveDirectory)
$ErrorActionPreference = 'Stop'
$phone = Join-Path $env:LOCALAPPDATA 'CoopanionPhone'
$source = Join-Path $phone 'satone-xingxi'
$settings = Join-Path $source 'config.json'
$launcherPath = Join-Path $phone 'autostart.json'
$launcher = Get-Content -LiteralPath $launcherPath -Encoding utf8 -Raw | ConvertFrom-Json
$starConfig = Get-Content -LiteralPath (Join-Path $env:USERPROFILE '.dsh/xingxi/config.json') -Encoding utf8 -Raw | ConvertFrom-Json
$archive = (Resolve-Path -LiteralPath (Split-Path -Parent $starConfig.记忆卡)).Path
if ($archive -ne (Resolve-Path -LiteralPath $ArchiveDirectory).Path -or
    (Join-Path $archive '日记') -ne $starConfig.日记) { throw 'Harness archive paths do not match the verified Satone archive.' }
$backup = Join-Path $PSScriptRoot ('backup-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $backup | Out-Null
Copy-Item -LiteralPath @($settings, (Join-Path $launcher.BridgeDir 'satone-xingxi.cjs'),
    (Join-Path $archive 'sync.mjs'), $starConfig.记忆卡, $starConfig.日记) -Destination $backup -Recurse

function Install-File([string]$From, [string]$To) {
    if (Test-Path -LiteralPath $To -PathType Leaf) {
        $staging = $To + '.' + [guid]::NewGuid().ToString('N') + '.new'
        Copy-Item -LiteralPath $From -Destination $staging
        [IO.File]::Move($staging, $To, $true)
    } else { Copy-Item -LiteralPath $From -Destination $To }
}

Install-File (Join-Path $PSScriptRoot 'satone-harness-archive.cjs') (Join-Path $launcher.BridgeDir 'satone-harness-archive.cjs')
Install-File (Join-Path $PSScriptRoot 'satone-xingxi.cjs') (Join-Path $launcher.BridgeDir 'satone-xingxi.cjs')
$config = Get-Content -LiteralPath $settings -Encoding utf8 -Raw | ConvertFrom-Json -AsHashtable
$config.harnessArchive = $archive
$tempConfig = Join-Path $backup 'updated-config.json'
$config | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $tempConfig -Encoding utf8NoBOM
Install-File $tempConfig $settings
Install-File (Join-Path $PSScriptRoot 'sync.mjs') (Join-Path $archive 'sync.mjs')
& $launcher.NodeExe (Join-Path $launcher.BridgeDir 'satone-harness-archive.cjs') $source $archive
if ($LASTEXITCODE) { throw 'Archive backfill failed.' }

Write-Output ('Backup: ' + $backup)
