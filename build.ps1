# Builds HdrSnip.exe with the C# compiler that ships with Windows.
param([string]$Out = (Join-Path $PSScriptRoot 'HdrSnip.exe'))
$ErrorActionPreference = 'Stop'
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = Get-ChildItem (Join-Path $PSScriptRoot 'src\*.cs') | ForEach-Object { $_.FullName }
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /unsafe /warn:4 /codepage:65001 "/out:$Out" `
    "/win32manifest:$(Join-Path $PSScriptRoot 'src\app.manifest')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll `
    "/r:$fx\WPF\PresentationCore.dll" "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\WindowsBase.dll" $src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built $Out"
