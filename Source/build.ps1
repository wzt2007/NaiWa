$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (!(Test-Path -LiteralPath $compiler)) { throw '请安装 .NET Framework 4.8。' }
$manual = Join-Path $project '奶蛙-Windows-完整使用手册.md'
if (!(Test-Path -LiteralPath $manual)) { throw '缺少完整使用手册，禁止生成没有内置说明的分享版本。' }
$versionMatch = [regex]::Match((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AgentTools.cs') -Raw), 'Build="([^"]+)"')
if (!$versionMatch.Success -or !(Get-Content -LiteralPath $manual -Raw).Contains('适用版本：' + $versionMatch.Groups[1].Value)) { throw '手册版本与程序不一致；请更新使用说明后构建。' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'release.config') -Destination (Join-Path $project 'NaiwaPet.exe.config') -Force
$localEngine=Join-Path $project 'local-engine.zip'
if (!(Test-Path -LiteralPath $localEngine)) {
    $previous=Join-Path $project 'NaiwaPet.exe'
    if (!(Test-Path -LiteralPath $previous)) { throw '缺少 local-engine.zip；请从完整成品与源码包解压本地模型运行包。' }
    $assembly=[Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($previous))
    $stream=$assembly.GetManifestResourceStream('local.engine')
    if ($null -eq $stream) { throw '旧程序不包含本地模型，请使用 112 或更新的完整包。' }
    try { $output=[IO.File]::Create($localEngine);try{$stream.CopyTo($output)}finally{$output.Dispose()} } finally {$stream.Dispose()}
}
# Keep the bundled worker synchronized when rebuilding from source.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$manifestPath=Join-Path $PSScriptRoot 'LocalEngineManifest.json'
$engineManifest=Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$workerPath=Join-Path $PSScriptRoot 'LocalEmbeddingWorker.py'
$workerHash=(Get-FileHash -LiteralPath $workerPath -Algorithm SHA256).Hash.ToLowerInvariant()
if($engineManifest.'LocalEmbeddingWorker.py' -ne $workerHash){
    $archive=[IO.Compression.ZipFile]::Open($localEngine,[IO.Compression.ZipArchiveMode]::Update)
    try{$entry=$archive.GetEntry('LocalEmbeddingWorker.py');if($entry){$entry.Delete()};[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$workerPath,'LocalEmbeddingWorker.py') | Out-Null}finally{$archive.Dispose()}
    $engineManifest.'LocalEmbeddingWorker.py'=$workerHash
    $engineManifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
}
$helper = Join-Path $project 'UpgradeInstaller.exe'
& $compiler /nologo /target:winexe /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/out:$helper" "$PSScriptRoot\UpgradeInstaller.cs" "$PSScriptRoot\UpgradeSourceTree.cs"
if ($LASTEXITCODE -ne 0) { throw '独立安装器编译失败。' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sourceBundle = Join-Path $project 'release-source.zip'
if (Test-Path -LiteralPath $sourceBundle) { Remove-Item -LiteralPath $sourceBundle }
[System.IO.Compression.ZipFile]::CreateFromDirectory($PSScriptRoot, $sourceBundle)
$catalog=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'BuildCatalog.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$compilerArgs=@('/nologo','/target:winexe','/platform:anycpu','/optimize+',"/out:$project\NaiwaPet.exe","/win32icon:$PSScriptRoot\app.ico","/win32manifest:$PSScriptRoot\app.manifest")
foreach($entry in $catalog.resources.PSObject.Properties){
    $file=switch($entry.Value){ '$source' {$sourceBundle}; '$installer' {$helper}; '$manual' {$manual}; '$engine' {$localEngine}; default {Join-Path $PSScriptRoot $entry.Value} }
    if(!(Test-Path -LiteralPath $file)){throw ('Missing build resource: '+$entry.Name)}
    $compilerArgs+=('/resource:'+ $file +','+$entry.Name)
}
foreach($reference in $catalog.references){$file=if($reference.StartsWith('WPF/')){Join-Path (Split-Path -Parent $compiler) $reference}else{$reference};$compilerArgs+=('/r:'+$file)}
foreach($source in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name){if($source.Name -notin $catalog.excludeSources){$compilerArgs+=$source.FullName}}
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
Write-Host "编译完成：$project\NaiwaPet.exe"
