param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Game, [Parameter(Mandatory)][string]$Framework)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$managed=if ($Version -eq '1.7') {$Game} else {"$Game/RimWorldWin64_Data/Managed"}
$out="$root/$Version/Assemblies"
New-Item -ItemType Directory -Path $out -Force | Out-Null
$names=if ($Version -eq '1.7') {'System.Private.CoreLib','System.Runtime','System.Collections','System.Xml.ReaderWriter','System.Private.Xml','System.Xml.XmlDocument','System.Linq','Waylith.UnityCompat','UnityStubs','mscorlib','netstandard','Assembly-CSharp'} else {'mscorlib','System','System.Core','System.Xml','UnityEngine.CoreModule','Assembly-CSharp','netstandard'}
$refs=foreach($name in $names){if(Test-Path "$managed/$name.dll"){"-r:$managed/$name.dll"}}
$sdk=(dotnet --list-sdks | Select-Object -Last 1) -replace '^(\S+) \[(.+)\]$', '$2/$1'
dotnet "$sdk/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -target:library -optimize+ -deterministic "-out:$out/HaloUNSC.Settings.dll" @refs "-r:$Framework/$Version/Assemblies/0ModSettingsFramework.dll" "$PSScriptRoot/ShieldRecharge.cs"
if ($LASTEXITCODE) {throw "Build failed for $Version"}
