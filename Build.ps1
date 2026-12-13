# Use PowerShell 7. Without -SDK only build the WinForms manager.
param([string]$SDK,[string]$WTL,[string]$MSBuild,[switch]$PrepareOnly)
$ErrorActionPreference='Stop'
$base=$PSScriptRoot
$cc="$env:windir\Microsoft.NET\Framework\v4.0.30319\csc.exe"
$stage=Join-Path $env:TEMP ('fb2k-audiomarks-'+[guid]::NewGuid())
New-Item -ItemType Directory -Path $stage | Out-Null
$manager=if($SDK){Join-Path $stage 'AudioMarks.exe'}else{Join-Path $base '音频书签.exe'}
& $cc /nologo /optimize+ /target:winexe "/win32manifest:$PSScriptRoot\AudioMarks.manifest" /platform:x86 /codepage:65001 /r:System.Web.Extensions.dll /r:System.Configuration.dll "/out:$manager" "$PSScriptRoot\AudioMarks.cs"
if($LASTEXITCODE -ne 0){throw 'Manager build failed'}
if(!$SDK){return}
if(!$PrepareOnly -and !$MSBuild){
 $finder=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
 $MSBuild=& $finder -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
}
if(!$PrepareOnly -and (!$MSBuild -or !(Test-Path -LiteralPath $MSBuild))){throw 'MSBuild and Win32 Visual C++ tools required'}
Copy-Item -LiteralPath (Resolve-Path -LiteralPath $SDK).Path -Destination "$stage\sdk" -Recurse
$sample=Get-ChildItem "$stage\sdk" -Filter foo_sample.vcxproj -Recurse | Select-Object -First 1
if(!$sample){throw 'Missing foo_sample.vcxproj in SDK'}
$folder=$sample.DirectoryName
$fb=Split-Path $folder -Parent
$include=Split-Path $fb -Parent
if($WTL){
 $WTL=(Resolve-Path -LiteralPath $WTL).Path
 if(!(Test-Path "$WTL\atlapp.h")){throw 'Invalid WTL Include path'}
 foreach($dep in Get-ChildItem "$stage\sdk" -Filter *.vcxproj -Recurse){
  $xml=[IO.File]::ReadAllText($dep.FullName)
  if($dep.Name -eq 'pfc.vcxproj'){$xml=$xml.Replace('Release|Win32','ReleaseStandalone|Win32').Replace('Release FB2K|Win32','Release|Win32')}
  $xml=$xml.Insert($xml.LastIndexOf('</Project>'),('<ItemDefinitionGroup><ClCompile><AdditionalIncludeDirectories>'+[Security.SecurityElement]::Escape($WTL)+';%(AdditionalIncludeDirectories)</AdditionalIncludeDirectories></ClCompile></ItemDefinitionGroup>'))
  [IO.File]::WriteAllText($dep.FullName,$xml)
 }
}
Copy-Item "$PSScriptRoot\foo_audio_bookmarks.cpp" $folder
[xml]$project=Get-Content -LiteralPath $sample.FullName -Raw
$ns=$project.DocumentElement.NamespaceURI
foreach($n in @($project.SelectNodes("//*[local-name()='ItemGroup']/*[local-name()='ClCompile' or local-name()='ResourceCompile' or local-name()='CustomBuild' or local-name()='None' or local-name()='ClInclude']"))){[void]$n.ParentNode.RemoveChild($n)}
foreach($n in @($project.SelectNodes("//*[local-name()='PreBuildEvent' or local-name()='PostBuildEvent' or local-name()='PrecompiledHeader' or local-name()='ModuleDefinitionFile']"))){[void]$n.ParentNode.RemoveChild($n)}
function Add-ProjectNode($parent,$tag,$value=''){
 $node=$project.CreateElement($tag,$ns);if($value){$node.InnerText=$value}
 [void]$parent.AppendChild($node);return $node
}
$files=Add-ProjectNode $project.DocumentElement 'ItemGroup'
$file=Add-ProjectNode $files 'ClCompile'
$file.SetAttribute('Include','foo_audio_bookmarks.cpp')
$defs=Add-ProjectNode $project.DocumentElement 'ItemDefinitionGroup'
$cl=Add-ProjectNode $defs 'ClCompile'
[void](Add-ProjectNode $cl 'PrecompiledHeader' 'NotUsing')
[void](Add-ProjectNode $cl 'LanguageStandard' 'stdcpp17')
[void](Add-ProjectNode $cl 'AdditionalOptions' '/utf-8 %(AdditionalOptions)')
[void](Add-ProjectNode $cl 'AdditionalIncludeDirectories' "$include;$WTL;%(AdditionalIncludeDirectories)")
$link=Add-ProjectNode $defs 'Link'
[void](Add-ProjectNode $link 'AdditionalDependencies' 'user32.lib;shell32.lib;gdi32.lib;ole32.lib;advapi32.lib;%(AdditionalDependencies)')
$linkOptions=Add-ProjectNode $link 'AdditionalOptions' '/PDBALTPATH:%_PDB% %(AdditionalOptions)'
$project.Save($sample.FullName)
if($PrepareOnly){Write-Output $sample.FullName;return}
& $MSBuild $sample.FullName /p:PlatformToolset=v143 /m:3 /t:Build /p:Configuration=Release /p:Platform=Win32 "/p:SolutionDir=$fb/" "/p:OutDir=$stage/out/" /p:BuildProjectReferences=true
if($LASTEXITCODE -ne 0){throw "Native build failed. Inspect $stage"}
$binary=Get-ChildItem $stage -Filter foo_sample.dll -Recurse | Where-Object {$_.LastWriteTime -ge $sample.LastWriteTime} | Select-Object -First 1
if(!$binary){throw "No newly built component DLL. Inspect $stage"}
$pe=[IO.File]::ReadAllBytes($binary.FullName)
if([BitConverter]::ToUInt16($pe,[BitConverter]::ToInt32($pe,60)+4) -ne 332 -or ![Text.Encoding]::ASCII.GetString($pe).Contains('foobar2000_get_interface')){throw 'Invalid Win32 foobar2000 DLL'}
$pkg=Join-Path $stage 'package'
New-Item -ItemType Directory -Path $pkg|Out-Null
Copy-Item $binary.FullName "$pkg\foo_audio_bookmarks.dll"
Copy-Item $manager "$pkg\AudioMarks.exe"
$out=Join-Path (Join-Path $base "dist") 'foo_audio_bookmarks-0.2.2.fb2k-component'
New-Item -ItemType Directory -Force -Path (Split-Path $out -Parent) | Out-Null
[IO.Compression.ZipFile]::CreateFromDirectory($pkg,$out)
Write-Output $out
