param([Parameter(Mandatory)][string]$GameRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$managed=Join-Path $GameRoot 'Chill With You_Data/Managed'
$refs=@('Assembly-CSharp','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.AnimationModule','UnityEngine.AudioModule','UnityEngine.InputLegacyModule','UnityEngine.TextRenderingModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.ImageConversionModule')|ForEach-Object{ '/reference:'+(Join-Path $managed "$_.dll") }
$refs+=@('BepInEx/core/BepInEx.dll','BepInEx/core/0Harmony.dll','BepInEx/plugins/AIChat/AIChat.dll','BepInEx/plugins/AIChat/Newtonsoft.Json.dll')|ForEach-Object{'/reference:'+(Join-Path $GameRoot $_)}
$csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
New-Item -ItemType Directory -Force $OutputDirectory|Out-Null
foreach($name in 'ShoeFitting','DailyWardrobe','SatoneFreecamChinese','SatoneGazeFollow'){
    $sources=@((Join-Path $PSScriptRoot "$name.cs"))
    if($name -eq "ShoeFitting"){$sources+=Join-Path $PSScriptRoot "bottoms/WhiteHosieryMaterial.cs"}
    & $csc /utf8output /nologo /target:library /optimize+ ("/out:"+(Join-Path $OutputDirectory "$name.dll")) @refs @sources
    if($LASTEXITCODE){throw "Build failed for $name"}
}
