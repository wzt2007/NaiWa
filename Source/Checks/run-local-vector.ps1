$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out=Join-Path $project 'check-output'
New-Item -ItemType Directory -Path $out -Force | Out-Null
# Isolated runtime only. Do not install into or read the user's shared model cache.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$model=Join-Path $project 'isolated-model'
$engine=Join-Path $project 'local-engine.zip'
if(!(Test-Path -LiteralPath $engine)){
    $exe=Join-Path $project 'NaiwaPet.exe'
    if(!(Test-Path -LiteralPath $exe)){throw 'Build the release first or provide its bundled local-engine.zip'}
    $assembly=[Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($exe))
    $stream=$assembly.GetManifestResourceStream('local.engine')
    if($null -eq $stream){throw 'Release lacks local runtime resource'}
    try{$dest=[IO.File]::Create($engine);try{$stream.CopyTo($dest)}finally{$dest.Dispose()}}finally{$stream.Dispose()}
}
if(!(Test-Path -LiteralPath $model)){[IO.Compression.ZipFile]::ExtractToDirectory($engine,$model)}
if((Get-Item -LiteralPath $model).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Test runtime must not be a link'}
$manifest=Get-Content (Join-Path $project 'Source\LocalEngineManifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
foreach($entry in $manifest.PSObject.Properties){
    $file=[IO.Path]::GetFullPath((Join-Path $model $entry.Name))
    if(!$file.StartsWith($model+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid runtime manifest path'}
    if(!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $entry.Value){throw ('Isolated runtime hash mismatch: '+$entry.Name)}
}
Write-Output 'Bundled runtime manifest verified in isolated test directory.'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$catalog=Get-Content (Join-Path $project 'Source\BuildCatalog.json') -Raw | ConvertFrom-Json
$arguments=@('/nologo','/target:exe','/main:Naiwa.LocalVectorChecks',('/out:'+(Join-Path $out 'LocalVectorChecks.exe')))
foreach($reference in $catalog.references){$file=if($reference.StartsWith('WPF/')){Join-Path (Split-Path -Parent $compiler) $reference}else{$reference};$arguments+=('/r:'+$file)}
foreach($source in Get-ChildItem (Join-Path $project 'Source') -Filter '*.cs') {if($source.Name -notin $catalog.excludeSources){$arguments+=$source.FullName}}
$arguments+=(Join-Path $PSScriptRoot 'LocalVectorChecks.cs')
& $compiler @arguments
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
& (Join-Path $out 'LocalVectorChecks.exe') (Join-Path $env:TEMP ('npv-'+[Guid]::NewGuid().ToString('N'))) (Join-Path $project 'isolated-model') 2>&1 | Tee-Object (Join-Path $out 'run-local-vector-results.txt')
if($LASTEXITCODE -ne 0){throw 'Checks failed'}
