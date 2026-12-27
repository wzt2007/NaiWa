
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$out=Join-Path $project 'work\budget-checks'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework=Split-Path -Parent $compiler
$refs=@('System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Security.dll','System.Web.Extensions.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll') | ForEach-Object { '/r:'+$_ }
foreach($assembly in @('UIAutomationClient.dll','UIAutomationTypes.dll','WindowsBase.dll')){ $refs+=('/r:'+(Join-Path $framework ('WPF\'+$assembly))) }
$sources=@(Get-ChildItem -LiteralPath (Join-Path $project 'Source') -Filter '*.cs' | ForEach-Object FullName)
$target=Join-Path $out 'BudgetChecks.exe'
& $compiler /nologo /target:exe /main:Naiwa.BudgetChecks "/out:$target" "/resource:$project\Source\app.ico,app.ico" $refs $sources (Join-Path $PSScriptRoot 'BudgetChecks.cs')
if($LASTEXITCODE -ne 0){throw 'MCP检查程序编译失败'}
$data=Join-Path $out ('data-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
& $target $data $project 2>&1 | Tee-Object -FilePath (Join-Path $PSScriptRoot 'budget-results.txt')
if($LASTEXITCODE -ne 0){throw 'MCP回归检查失败'}
