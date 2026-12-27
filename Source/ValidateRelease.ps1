param([Parameter(Mandatory=$true)][string]$Root)
$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1') -ErrorAction Stop
$Root=[IO.Path]::GetFullPath($Root)
$source=Join-Path $Root 'Source'
if(!(Test-Path -LiteralPath $source)){throw 'Source directory is missing.'}
if(Test-Path -LiteralPath (Join-Path $source 'Source')){throw 'Nested Source/Source is forbidden.'}
$files=@(Get-ChildItem -LiteralPath $source -Recurse -File)
if($files.Count -eq 0){throw 'Source directory is empty.'}
if(Get-ChildItem -LiteralPath $source -Recurse | Where-Object {($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0}){throw 'Source links are forbidden.'}
$version=[regex]::Match([IO.File]::ReadAllText((Join-Path $source 'AgentTools.cs')), 'Build="([^"]+)"').Groups[1].Value
$manual=Join-Path $Root '奶蛙-Windows-完整使用手册.md'
if(!$version -or ![IO.File]::ReadAllText($manual).Contains('适用版本：'+$version)){throw 'Manual version mismatch.'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Check-Zip([string]$Name,[hashtable]$Expected){
 $zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $Root $Name))
 try {
  if($zip.Entries.Count -ne $Expected.Count){throw ('Archive inventory count mismatch: '+$Name)}
  $seen=@{}
  foreach($entry in $zip.Entries){
   if(!$Expected.ContainsKey($entry.FullName) -or $seen.ContainsKey($entry.FullName)){throw ('Unexpected or duplicate archive entry: '+$entry.FullName)}
   $seen[$entry.FullName]=$true
   $stream=$entry.Open();$hash=[Security.Cryptography.SHA256]::Create()
   try{$actual=[BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose();$hash.Dispose()}
   if($actual -ne (Get-FileHash -LiteralPath $Expected[$entry.FullName] -Algorithm SHA256).Hash){throw ('Archive content mismatch: '+$entry.FullName)}
  }
 }finally{$zip.Dispose()}
}
$base=@{};$full=@{}
foreach($name in @('NaiwaPet.exe','NaiwaPet.exe.config','奶蛙-Windows-完整使用手册.md')){$base[$name]=Join-Path $Root $name;$full['NaiwaPetWindows/'+$name]=Join-Path $Root $name}
foreach($file in $files){$relative=$file.FullName.Substring($source.Length+1).Replace('\','/');$full['NaiwaPetWindows/Source/'+$relative]=$file.FullName}
Check-Zip 'NaiwaPet.zip' $base
Check-Zip '奶蛙-Windows-成品与源码.zip' $full
Write-Output ('PASS release inventory and content: '+$version+'; source files='+$files.Count+'; share entries='+$full.Count)
