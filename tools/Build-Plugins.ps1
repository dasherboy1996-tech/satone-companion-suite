param(
    [Parameter(Mandatory = $true)][string]$GameRoot,
    [Parameter(Mandatory = $true)][string]$AiChatDir,
    [Parameter(Mandatory = $true)][string]$OutputDir
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameRoot).Path
$aiChat = (Resolve-Path -LiteralPath $AiChatDir).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
$installedPlugins = Join-Path $game 'BepInEx\plugins'
if ($output.TrimEnd('\') -ieq $installedPlugins -or $output.StartsWith($installedPlugins + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose an output directory outside the installed plugins directory.'
}
$source = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\game'
$managed = Join-Path $game 'Chill With You_Data\Managed'
$core = Join-Path $game 'BepInEx\core'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$references = @(
    (Join-Path $core 'BepInEx.dll'), (Join-Path $core '0Harmony.dll'),
    (Join-Path $aiChat 'AIChat.dll'), (Join-Path $aiChat 'Newtonsoft.Json.dll')
)
$references += @('Assembly-CSharp','netstandard','DOTween','UnityEngine','UnityEngine.CoreModule',
    'UnityEngine.AudioModule','UnityEngine.AnimationModule','UnityEngine.IMGUIModule',
    'UnityEngine.InputLegacyModule','UnityEngine.TextRenderingModule','UnityEngine.UnityWebRequestModule',
    'UnityEngine.UnityWebRequestWWWModule','UnityEngine.ScreenCaptureModule','UnityEngine.ImageConversionModule',
    'UnityEngine.PhysicsModule','UnityEngine.UI','UnityEngine.UIModule','VContainer','System.Net.Http') | ForEach-Object { Join-Path $managed "$_.dll" }
foreach ($path in @($compiler) + $references) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing dependency: $path" }
}
New-Item -ItemType Directory -Path $output -Force | Out-Null
$baseArguments = $references | ForEach-Object { "/reference:$_" }

function Build-Plugin([string]$name, [string[]]$additionalFiles = @(), [string[]]$options = @()) {
    $files = @((@("$name.cs") + $additionalFiles) | ForEach-Object { Join-Path $source $_ })
    & $compiler /utf8output /nologo /target:library /optimize+ "/out:$output\$name.dll" @baseArguments @options @files
    if ($LASTEXITCODE) { throw "Build failed: $name" }
}

Build-Plugin LegFit
Build-Plugin SatoneLocationSwitch @('LocationSwitchLogic.cs')
Build-Plugin SatoneActionPreview -options @("/resource:$source\action-preview.tsv,satone-action-index")
$preview = "/reference:$output\SatoneActionPreview.dll"
Build-Plugin CallCameraBridge @('CallGaze.cs','CallSessionFix.cs','CallVideoInteraction.cs') @($preview)
Build-Plugin ChatVoiceCoordinator
Build-Plugin GameStateContext @('SceneActionContext.cs')
Build-Plugin NativeTalkProbe
Build-Plugin NativeTalkContext -options @("/reference:$output\NativeTalkProbe.dll")
Build-Plugin SatoneChatGestures @('SatoneGestureTiming.cs') @($preview)
Build-Plugin SatoneNotebook
Build-Plugin SatonePhoneRelay @('SatoneGameLifePlan.cs')
Build-Plugin SatoneRhythm
Build-Plugin SatoneTouch @('SatoneStoryHitbox.cs','SatoneTouchVisuals.cs')
