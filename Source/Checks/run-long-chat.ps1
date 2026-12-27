$ErrorActionPreference='Stop'
$project=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out=Join-Path $project 'check-output'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$catalog=Get-Content (Join-Path $project 'Source\BuildCatalog.json') -Raw | ConvertFrom-Json
$arguments=@('/nologo','/target:exe','/main:Naiwa.LongChatChecks',('/out:'+(Join-Path $out 'LongChatChecks.exe')))
$arguments+=('/win32manifest:'+(Join-Path $project 'Source\app.manifest'))
$arguments+=('/resource:'+(Join-Path $project 'Source\app.ico')+',app.ico')
foreach($reference in $catalog.references){$file=if($reference.StartsWith('WPF/')){Join-Path (Split-Path -Parent $compiler) $reference}else{$reference};$arguments+=('/r:'+$file)}
foreach($source in Get-ChildItem (Join-Path $project 'Source') -Filter '*.cs') {if($source.Name -notin $catalog.excludeSources){$arguments+=$source.FullName}}
$arguments+=(Join-Path $PSScriptRoot 'LongChatChecks.cs')
& $compiler @arguments
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
& (Join-Path $out 'LongChatChecks.exe') (Join-Path $out ('data-'+[Guid]::NewGuid().ToString('N'))) 2>&1 | Tee-Object (Join-Path $out 'run-long-chat-results.txt')
if($LASTEXITCODE -ne 0){throw 'Checks failed'}


