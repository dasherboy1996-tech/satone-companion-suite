param([Parameter(Mandatory)][string]$GameRoot)
$ErrorActionPreference='Stop'
foreach($style in 'Shorts','Skirt','Denim','Bloomers','Stripe','Liner','CuffTall','LegTall'){
    python "$PSScriptRoot/pack.py" $style
    if($LASTEXITCODE){throw "Model generation failed for $style"}
}
node "$PSScriptRoot/stocking-model.cjs"
if($LASTEXITCODE){throw 'Footwear generation failed'}
python "$PSScriptRoot/skirt.py"
if($LASTEXITCODE){throw 'Noel skirt generation failed'}
$managed=Join-Path $GameRoot 'Chill With You_Data/Managed'
$refs=@('Assembly-CSharp','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.TextRenderingModule','UnityEngine.AnimationModule','UnityEngine.PhysicsModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.ImageConversionModule','VContainer','UniTask')|ForEach-Object{ '/reference:'+(Join-Path $managed "$_.dll") }
$refs+='/reference:'+(Join-Path $GameRoot 'BepInEx/core/BepInEx.dll')
$refs+='/reference:'+(Join-Path $GameRoot 'BepInEx/core/0Harmony.dll')
$csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$pieces=@("LegTall","LegWhite","LegContinuousBare","CuffTall","CuffWhite","CuffContinuousBare","Stripe","Liner","Denim","Bloomers") | ForEach-Object { "/resource:$PSScriptRoot\$_.bin,$_" }
& $csc /utf8output /nologo /target:library /optimize+ "/out:$PSScriptRoot\SatoneShorts.dll" "/resource:$PSScriptRoot\Shorts.bin,shorts-model" "/resource:$PSScriptRoot\Bottom.bind,bottom-bind" "/resource:$PSScriptRoot\Skirt.bin,skirt-model" "/resource:$PSScriptRoot\NoelSkirt,NoelSkirt" @pieces @refs "$PSScriptRoot\Festival.cs" "$PSScriptRoot\SatoneShorts.cs" "$PSScriptRoot\WhiteHosieryMaterial.cs" "$PSScriptRoot\PenguinSuit.cs"
if($LASTEXITCODE){throw 'Shorts build failed'}
