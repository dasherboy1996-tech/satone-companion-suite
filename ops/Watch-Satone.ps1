param(
    [ValidateSet('Watch','Check')][string]$Mode='Watch',
    [Parameter(Mandatory = $true)][string]$GameRoot,
    [string]$VoiceRoot
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameRoot).Path
$env:SATONE_GAME_DIR = $game
$exe = Join-Path $game 'Chill With You.exe'
$runtime = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CoopanionPhone'
$voice = if ($VoiceRoot) { (Resolve-Path -LiteralPath $VoiceRoot).Path } else { $null }
$bridgeConfig = Join-Path $runtime 'autostart.json'
$relay = Join-Path $runtime 'satone-relay'
$schedule = @{}
$status = [ordered]@{}
$watch = $Mode -eq 'Watch'
$shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$bridgeScript = Join-Path $runtime 'Coopanion-Autostart.ps1'
$voiceScript = if ($voice) { Join-Path $voice 'Supervise-SatoneVoice.ps1' }
$client = $direct = $gameProcess = $null
$owned = $false
$attemptGame = $true
$gameRestarts = 0
$nextExternal = [DateTime]::MinValue
$bridgeFailedSince = $null

function Write-Event([string]$Text) {
    if (!$watch) { return }
    $log = Join-Path $root 'health.log'
    if ((Test-Path -LiteralPath $log) -and (Get-Item -LiteralPath $log).Length -gt 2097152) {
        Move-Item -LiteralPath $log -Destination (Join-Path $root 'health.previous.log') -Force
    }
    Add-Content -LiteralPath $log -Encoding UTF8 -Value ('{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date),$Text)
}

function Publish-Status($previous) {
    foreach ($key in $status.Keys) {
        if ($previous[$key] -ne $status[$key]) { Write-Event "$key = $($status[$key])" }
    }
    $value = [ordered]@{ time = [DateTimeOffset]::Now.ToString('o'); checks = $status }
    $json = $value | ConvertTo-Json -Depth 5
    if (!$watch) { $json; return }
    $path = Join-Path $root 'health.json'
    $temp = "$path.tmp"
    [IO.File]::WriteAllText($temp,$json,[Text.UTF8Encoding]::new($false))
    if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp,$path,[NullString]::Value) }
    else { [IO.File]::Move($temp,$path) }
}

function Request-Json($http,[string]$url,[string]$key='') {
    $req = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,$url)
    try {
        if ($key) { $req.Headers.Authorization = [Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$key) }
        $response = $http.SendAsync($req).GetAwaiter().GetResult()
        try {
            $parsed = $null
            if ($response.IsSuccessStatusCode) {
                $parsed = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
            }
            return @{ Code = [int]$response.StatusCode; Data = $parsed }
        } finally { $response.Dispose() }
    } catch { return @{ Code = 0; Data = $null } }
    finally { $req.Dispose() }
}

function Start-Script([string]$script,[string]$extra='') {
    if (!(Test-Path -LiteralPath $script -PathType Leaf)) { return }
    $arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $script + '" ' + $extra
    Start-Process -FilePath $shell -ArgumentList $arguments -WorkingDirectory (Split-Path $script) -WindowStyle Hidden
}

function Can-Try([string]$name,[int]$seconds) {
    $now = [DateTime]::UtcNow
    if (!$watch -or ($schedule.ContainsKey($name) -and $schedule[$name] -gt $now)) { return $false }
    $schedule[$name] = $now.AddSeconds($seconds)
    return $true
}

function Has-Worker($workers,[string]$script) {
    return [bool]($workers | Where-Object { $_.CommandLine -and
        $_.CommandLine.IndexOf($script,[StringComparison]::OrdinalIgnoreCase) -ge 0 } | Select-Object -First 1)
}

function Read-Settings {
    $file = Join-Path $game 'BepInEx\config\com.username.chillaimod.cfg'
    $values = @{}
    if (Test-Path -LiteralPath $file) {
        foreach ($line in (Get-Content -LiteralPath $file -Encoding UTF8)) {
            if ($line -match '^\s*(API_URL|API_Key|ModelName|EnableTTS|Use_Ollama_API)\s*=\s*(.*?)\s*$' -and
                !$values.ContainsKey($Matches[1])) { $values[$Matches[1]] = $Matches[2] }
        }
    }
    return $values
}

function Test-ComponentFormat([string]$file,[bool]$native) {
    if ((Get-Item -LiteralPath $file).Length -eq 0) { return $false }
    switch ([IO.Path]::GetExtension($file).ToLowerInvariant()) {
        '.dll' {
            if ($native) {
                $bytes = [IO.File]::ReadAllBytes($file)
                if ($bytes.Length -lt 64 -or $bytes[0] -ne 77 -or $bytes[1] -ne 90) { return $false }
                $header = [BitConverter]::ToInt32($bytes,60)
                return $header -ge 64 -and $header -le $bytes.Length-4 -and [BitConverter]::ToInt32($bytes,$header) -eq 17744
            }
            try { [void][Reflection.AssemblyName]::GetAssemblyName($file); return $true }
            catch { return $false }
        }
        '.json' {
            try { [void](Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json); return $true }
            catch { return $false }
        }
        '.gif' {
            $handle = [IO.File]::OpenRead($file)
            try {
                $header = New-Object byte[] 6
                return $handle.Read($header,0,6) -eq 6 -and [Text.Encoding]::ASCII.GetString($header) -in @('GIF87a','GIF89a')
            } finally { $handle.Dispose() }
        }
        '.ps1' {
            $tokens = $errors = $null
            [void][Management.Automation.Language.Parser]::ParseFile($file,[ref]$tokens,[ref]$errors)
            return !$errors
        }
        '.cjs' {
            $node = Join-Path $env:ProgramFiles 'nodejs\node.exe'
            if (!(Test-Path -LiteralPath $node)) { return $true }
            $info = [Diagnostics.ProcessStartInfo]::new($node, ('--check "' + $file + '"'))
            $info.UseShellExecute = $false
            $info.CreateNoWindow = $true
            $info.RedirectStandardError = $true
            $process = [Diagnostics.Process]::Start($info)
            try {
                if (!$process.WaitForExit(3000)) { $process.Kill(); return $true }
                return $process.ExitCode -eq 0
            } finally { $process.Dispose() }
        }
        default { return $true }
    }
}

function Get-ComponentHash([string]$file) {
    $reader = [IO.File]::OpenRead($file)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha.ComputeHash($reader)).Replace('-','') }
        finally { $sha.Dispose() }
    } finally { $reader.Dispose() }
}

function File-Status($entry,[bool]$repair) {
    $saved = Join-Path (Join-Path $root 'recovery') $entry.Copy
    $file = $entry.Target
    if (Test-Path -LiteralPath $file -PathType Leaf) {
        if ((Get-ComponentHash $file) -eq $entry.SHA256) { return 'ok' }
        if (Test-ComponentFormat $file ($entry.Native -eq $true)) { return 'different version' }
        if (!$repair) { return 'damaged' }
    } elseif (!$repair) { return 'missing' }
    if (!(Test-Path -LiteralPath $saved -PathType Leaf) -or (Get-ComponentHash $saved) -ne $entry.SHA256) {
        return 'backup unavailable'
    }
    $dir = Split-Path $file
    if (!(Test-Path -LiteralPath $dir -PathType Container)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    if (Test-Path -LiteralPath $file) {
        $temp = "$file.satone-recovery"
        if (Test-Path -LiteralPath $temp) { return 'operator check required' }
        Copy-Item -LiteralPath $saved -Destination $temp
        [IO.File]::Replace($temp,$file,("$file.satone-damaged-" + (Get-Date -Format 'yyyyMMddHHmmssfff')))
    } else { Copy-Item -LiteralPath $saved -Destination $file }
    if ((Get-ComponentHash $file) -ne $entry.SHA256) { return 'restore verification failed' }
    Write-Event "Restored $($entry.Copy) from verified local copy."
    return 'ok'
}

function Probe-External($settings,$config) {
    $uri = $null
    $status['Image model'] = 'not verified'
    if (![Uri]::TryCreate($settings.API_URL,[UriKind]::Absolute,[ref]$uri) -or $uri.UserInfo) {
        $status['Chat API'] = 'configuration missing or invalid'
    } elseif ($uri.Scheme -eq 'https' -and $uri.Host -eq 'api.deepseek.com' -and $uri.IsDefaultPort) {
        if (!$settings.API_Key) { $status['Chat API'] = 'key missing' }
        else {
            $models = Request-Json $direct 'https://api.deepseek.com/models' $settings.API_Key
            $found = $models.Data.data | Where-Object id -EQ $settings.ModelName | Select-Object -First 1
            $status['Chat API'] = if ($models.Code -eq 200 -and $found) {'ready'} elseif ($models.Code -eq 200) {'model absent'} else {"HTTP $($models.Code)"}
            $status['Image model'] = if ($found -and $found.input_modalities -contains 'image') {'available'} else {'not verified'}
        }
    } elseif ($uri.IsLoopback -and $uri.Scheme -in @('http','https')) {
        $port = $uri.Port
        $open = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -EQ $port
        $status['Chat API'] = if ($open) {'local port listening'} else {'local port unavailable'}
    } else { $status['Chat API'] = 'custom endpoint configured, not authenticated by monitor' }
    $origin = $null
    if ($config -and [Uri]::TryCreate($config.Origin,[UriKind]::Absolute,[ref]$origin) -and
        $origin.Scheme -eq 'https' -and $origin.Host.EndsWith('.ts.net',[StringComparison]::OrdinalIgnoreCase) -and !$origin.UserInfo) {
        $route = Request-Json $direct ($origin.GetLeftPart([UriPartial]::Authority) + '/session')
        $status['Private phone route'] = if ($route.Code -eq 200) {'reachable on this PC'} else {"unreachable from this PC (HTTP $($route.Code))"}
    } else { $status['Private phone route'] = 'not configured' }
}

function Check-System {
    $gameNow = Get-Process -Name 'Chill With You' -ErrorAction SilentlyContinue | Where-Object Path -EQ $exe | Select-Object -First 1
    if ($script:gameProcess -and $script:gameProcess.HasExited) {
        if ($script:gameProcess.ExitCode -ne 0 -and $script:gameRestarts -lt 1) {
            $script:gameRestarts++
            $script:attemptGame = $true
            Write-Event 'Game exited abnormally. One recovery launch is allowed this sign-in.'
        }
        $script:gameProcess = $null
    }
    $workers = Get-CimInstance Win32_Process -Filter "Name='powershell.exe' OR Name='pwsh.exe' OR Name='node.exe'"
    $config = if (Test-Path -LiteralPath $bridgeConfig) { Get-Content -LiteralPath $bridgeConfig -Raw -Encoding UTF8 | ConvertFrom-Json }
    $settings = Read-Settings
    $bridge = Request-Json $client 'http://127.0.0.1:8877/session'
    $voiceStatus = if ($settings.EnableTTS -ne 'false') { Request-Json $client 'http://127.0.0.1:9880/openapi.json' }
    $manifest = Get-Content -LiteralPath (Join-Path $root 'recovery.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $issues = foreach ($entry in $manifest) {
        $repair = $watch -and ($entry.Group -ne 'Game' -or !$gameNow) -and
            ($entry.Group -ne 'Bridge' -or $bridge.Code -ne 200)
        try { $value = File-Status $entry $repair }
        catch [Management.Automation.CommandNotFoundException] { $value = 'missing command: ' + $_.Exception.CommandName }
        catch { $value = 'file check failed (' + $_.FullyQualifiedErrorId + ')' }
        if ($value -ne 'ok') { "$($entry.Copy): $value" }
    }
    $status['Component files'] = if ($issues) { @($issues) -join '; ' } else { 'verified' }

    if ($gameNow) {
        if (!$script:gameProcess) { $script:gameProcess = $gameNow }
        $script:attemptGame = $false
    } elseif ($script:attemptGame -and (Test-Path -LiteralPath $exe -PathType Leaf) -and (Can-Try 'game' 180)) {
        $script:attemptGame = $false
        $script:gameProcess = Start-Process -FilePath $exe -WorkingDirectory $game -PassThru
        Write-Event 'Started game.'
    }
    $status['Game'] = if ($gameNow) {'running'} elseif ($script:gameProcess) {'starting'} else {'closed'}
    $heartbeat = Get-Item -LiteralPath (Join-Path $relay 'heartbeat') -ErrorAction SilentlyContinue
    $status['Game relay'] = if ($gameNow -and $heartbeat -and ((Get-Date)-$heartbeat.LastWriteTime).TotalSeconds -lt 8) {'ready'} elseif ($gameNow) {'waiting for fresh heartbeat'} else {'game closed'}
    $log = Join-Path $game 'BepInEx\LogOutput.log'
    $status['Scene and timer'] = 'not verified'
    $status['Game features'] = if ($gameNow -and (Test-Path -LiteralPath $log)) {
        $startup = Get-Content -LiteralPath $log -TotalCount 100 -Encoding UTF8
        if ($startup -match 'First game state snapshot written') {
            $snapshot = Get-Content -LiteralPath (Join-Path $game 'BepInEx\satone-game-state.json') -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($snapshot.pomodoro.status -and $snapshot.scenery) { $status['Scene and timer'] = 'reading game state' }
            elseif ($snapshot.pomodoro.status) { $status['Scene and timer'] = 'timer ready, scenery unavailable' }
        }
        $expected = @('Satone Touch','Satone Call Camera','Satone Chat Gestures','Satone Shared Notebook','Satone Daily Rhythm','Satone Game State')
        $missing = @($expected | Where-Object { -not ($startup -match ('Loading \[' + [regex]::Escape($_))) })
        if ($missing.Count) { 'missing load confirmation: ' + ($missing -join ', ') } else { 'touch, call, actions, notebook, rhythm and scene plugins loaded' }
    } else { 'game closed' }
    if ($bridge.Code -eq 200) { $script:bridgeFailedSince = $null }
    elseif (!$script:bridgeFailedSince) { $script:bridgeFailedSince = [DateTime]::UtcNow }
    elseif ($config -and ([DateTime]::UtcNow - $script:bridgeFailedSince).TotalSeconds -ge 90 -and (Can-Try 'hung bridge' 180)) {
        $node = $workers | Where-Object { $_.Name -eq 'node.exe' -and $_.ExecutablePath -eq $config.NodeExe -and
            $_.CommandLine -match '(?i)(?:[/\\]|")bridge\.cjs(?=[\s"]|$)' -and
            $_.CommandLine.Contains($config.Origin) -and $_.CommandLine -match '(?:^|\s)8877(?:\s|$)' } | Select-Object -First 1
        if ($node) {
            $running = Get-Process -Id $node.ProcessId -ErrorAction SilentlyContinue
            if ($running -and $running.Path -eq $config.NodeExe) {
                $running.Kill()
                [void]$running.WaitForExit(3000)
                Write-Event 'Recycled the known phone bridge after a sustained outage.'
            }
        }
    }
    if ($bridge.Code -ne 200 -and $config -and !(Has-Worker $workers $bridgeScript) -and
        !(Has-Worker $workers (Join-Path $config.BridgeDir 'bridge.cjs')) -and (Can-Try 'bridge' 90)) {
        Start-Script $bridgeScript '-Mode Run'
        Write-Event 'Requested phone bridge startup.'
    }
    $status['Phone bridge'] = if ($bridge.Code -eq 200) {'ready'} else {"HTTP $($bridge.Code)"}
    $catalog = Join-Path $relay 'stickers\catalog.json'
    $status['Phone stickers'] = if (Test-Path -LiteralPath $catalog) {
        $entries = (Get-Content -LiteralPath $catalog -Raw -Encoding UTF8 | ConvertFrom-Json).PSObject.Properties
        $valid = @($entries | Where-Object { $_.Name -match '^s[0-9]{2}$' -and (Test-Path -LiteralPath (Join-Path (Split-Path $catalog) ($_.Name+'.gif'))) }).Count
        "$valid GIFs available"
    } else {'catalog missing'}
    if ($voiceScript -and $settings.EnableTTS -ne 'false' -and !(Has-Worker $workers $voiceScript) -and (Can-Try 'voice' 120)) {
        Start-Script $voiceScript
        Write-Event 'Requested voice supervisor startup.'
    }
    $status['Speech synthesis'] = if ($settings.EnableTTS -eq 'false') {'disabled'} elseif ($voiceStatus.Data.paths.'/tts') {'endpoint ready'} else {'endpoint unavailable'}
    $status['Speech recognition'] = if ($settings.EnableTTS -eq 'false') {'voice service skipped'} elseif ($voiceStatus.Data.paths.'/asr') {'endpoint ready'} else {'endpoint unavailable'}
    $memoryConfig = Join-Path $runtime 'satone-xingxi\config.json'
    $status['Xingxi'] = if (!(Test-Path -LiteralPath $memoryConfig)) {'configuration missing'} elseif ((Get-Content -LiteralPath $memoryConfig -Raw -Encoding UTF8 | ConvertFrom-Json).enabled) {
        $saved = Get-Item -LiteralPath (Join-Path (Split-Path $memoryConfig) 'auto-memory.json') -ErrorAction SilentlyContinue
        if ($saved -and $saved.LastWriteTime.Date -eq (Get-Date).Date) {'digest written today'} else {'scheduled; awaiting next successful digest'}
    } else {'disabled'}
    $status['Music recognition'] = if ($config) {
        $extension = Join-Path $config.AppDir 'data\extensions\packages\cortico-world-persistent-screen-watch'
        $musicPath = Join-Path $config.AppDir 'data\home\companion\music-watch.json'
        $audioPath = Join-Path $config.AppDir 'data\home\companion\system-audio.json'
        if (!(Test-Path -LiteralPath (Join-Path $extension 'music\song-watch.js')) -or !(Test-Path -LiteralPath (Join-Path $extension 'audio\Loopback.exe'))) {'extension or loopback missing'}
        elseif (!(Test-Path -LiteralPath $musicPath) -or !(Test-Path -LiteralPath $audioPath)) {'configuration missing'}
        else {
            $music = Get-Content -LiteralPath $musicPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $audio = Get-Content -LiteralPath $audioPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($music.enabled -and $music.online -and $music.consent -eq 'shazam-fingerprint-v1' -and $audio.enabled) {'metadata and fingerprint configured'}
            else {'fingerprint is not enabled'}
        }
    } else {'phone setup unavailable'}
    if ([DateTime]::UtcNow -ge $script:nextExternal) {
        Probe-External $settings $config
        $script:nextExternal = [DateTime]::UtcNow.AddMinutes(10)
    }
}

try {
    if ($watch) {
        $lock = [Threading.Mutex]::new($false,'Local\SatoneSuiteSupervisor')
        try { $owned = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned = $true }
        if (!$owned) { return }
        Write-Event 'Satone suite supervisor started.'
        Start-Sleep -Seconds 12
    }
    Add-Type -AssemblyName System.Net.Http
    $localHandler = [Net.Http.HttpClientHandler]::new()
    $localHandler.UseProxy = $false
    $localHandler.AllowAutoRedirect = $false
    $client = [Net.Http.HttpClient]::new($localHandler)
    $client.Timeout = [TimeSpan]::FromSeconds(2)
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $direct = [Net.Http.HttpClient]::new($handler)
    $direct.Timeout = [TimeSpan]::FromSeconds(5)
    do {
        $previous = @{}
        foreach ($name in $status.Keys) { $previous[$name] = $status[$name] }
        try { Check-System; $status['Supervisor'] = 'ready' }
        catch { $status['Supervisor'] = 'check failed: ' + $_.Exception.GetBaseException().GetType().Name }
        Publish-Status $previous
        if ($watch) { Start-Sleep -Seconds 20 }
    } while ($watch)
} finally {
    if ($direct) { $direct.Dispose() }
    if ($client) { $client.Dispose() }
    if ($owned) { $lock.ReleaseMutex() }
    if ($lock) { $lock.Dispose() }
}
