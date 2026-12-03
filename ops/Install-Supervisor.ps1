param(
    [Parameter(Mandatory = $true)][string]$GameRoot,
    [string]$VoiceRoot
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameRoot).Path
$state = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'SatoneSuiteSupervisor'
$phone = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CoopanionPhone'
$config = if (Test-Path -LiteralPath (Join-Path $phone 'autostart.json')) {
    Get-Content -LiteralPath (Join-Path $phone 'autostart.json') -Raw -Encoding UTF8 | ConvertFrom-Json
}
if (!(Test-Path -LiteralPath (Join-Path $game 'Chill With You.exe') -PathType Leaf)) { throw 'Select the installed game folder.' }
if ($VoiceRoot) { $VoiceRoot = (Resolve-Path -LiteralPath $VoiceRoot).Path }
$cache = Join-Path $state 'recovery'
New-Item -Path $cache -ItemType Directory -Force | Out-Null
$files = New-Object 'System.Collections.Generic.List[object]'

function Add-Recovery([string]$group,[string]$file) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { return }
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    $name = $group + '-' + $hash.Substring(0,12) + '-' + [IO.Path]::GetFileName($file)
    $copy = Join-Path $cache $name
    if (!(Test-Path -LiteralPath $copy)) { Copy-Item -LiteralPath $file -Destination $copy }
    if ((Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash -ne $hash) { throw "Recovery checksum mismatch: $name" }
    $files.Add(@{ Group=$group; Target=$file; Copy=$name; SHA256=$hash; Native=$false })
}

foreach ($name in 'CallCameraBridge','ChatVoiceCoordinator','GameStateContext','NativeTalkContext','NativeTalkProbe','SatoneActionPreview','SatoneChatGestures','SatoneNotebook','SatonePhoneRelay','SatoneRhythm','SatoneTouch') {
    Add-Recovery Game (Join-Path $game ('BepInEx\plugins\' + $name + '.dll'))
}
if (!$files.Count) { throw 'Install the game plugins before installing the supervisor.' }
if ($config -and $config.BridgeDir) {
    foreach ($name in 'bridge.cjs','app.js','index.html','style.css','phone-voice.cjs','satone-phone.cjs','satone-companion.cjs','satone-xingxi.cjs','satone-life.cjs','satone-life-desktop.cjs','satone-life-desktop.html','satone-life-desktop.css','satone-life-desktop.js') {
        Add-Recovery Bridge (Join-Path $config.BridgeDir $name)
    }
    Add-Recovery Bridge (Join-Path $phone 'Coopanion-Autostart.ps1')
}
if ($VoiceRoot) { Add-Recovery Voice (Join-Path $VoiceRoot 'Supervise-SatoneVoice.ps1') }
foreach ($relative in @('satone-relay\stickers','satone-relay\stickers\compact')) {
    Get-ChildItem -LiteralPath (Join-Path $phone $relative) -File -ErrorAction SilentlyContinue |
        Where-Object Name -Match '^(s[0-9]{2}\.gif|catalog\.json)$' | ForEach-Object { Add-Recovery Stickers $_.FullName }
}
$manifest = Join-Path $state 'recovery.json'
$temp = $manifest + '.pending'
ConvertTo-Json -InputObject @($files.ToArray()) -Depth 5 | Set-Content -LiteralPath $temp -Encoding UTF8
if (Test-Path -LiteralPath $manifest) {
    [IO.File]::Replace($temp,$manifest,[NullString]::Value)
} else { [IO.File]::Move($temp,$manifest) }
$script = Join-Path $state 'Watch-Satone.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Watch-Satone.ps1') -Destination $script -Force
$shell = New-Object -ComObject WScript.Shell
$startup = [Environment]::GetFolderPath('Startup')
$link = $shell.CreateShortcut((Join-Path $startup 'Satone Suite Supervisor.lnk'))
$link.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$link.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $script + '" -Mode Watch -GameRoot "' + $game + '"'
if ($VoiceRoot) { $link.Arguments += ' -VoiceRoot "' + $VoiceRoot + '"' }
$link.WorkingDirectory = $state
$link.WindowStyle = 7
$link.Save()
Write-Output "Satone sign-in watcher installed. Recovery files: $($files.Count)."
