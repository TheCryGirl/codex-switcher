[CmdletBinding()]
param([switch]$AppOnly)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location -LiteralPath $PSScriptRoot
try {
 $deps=@{
 'Microsoft.Web.WebView2.Core.dll'='50E9C2F516E2F05C4D8EE925018314353B5F8198795F2222A4D433BDDFECE078'
 'Microsoft.Web.WebView2.WinForms.dll'='E0032D422AB2ED28CE411AE00D27BF816D46C4C660B7B6D642AC420983E5BF33'
 'WebView2Loader.dll'='BF2FEFAFF7FD4775EA1E07328CC3142721943948F16D261FB82CBD978B7F99E2'
 }
 $fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
 $target='dist\Codex切换器.exe'
 [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'dist'))
 $flags=@('/nologo','/langversion:5','/codepage:65001','/utf8output','/optimize+','/target:winexe','/platform:x64',
 '/r:System.dll,System.Core.dll,System.Web.Extensions.dll,System.Windows.Forms.dll,System.Drawing.dll,System.Security.dll,Microsoft.CSharp.dll',
 "/r:$fw\WPF\UIAutomationClient.dll","/r:$fw\WPF\UIAutomationTypes.dll","/r:$fw\WPF\WindowsBase.dll",
 '/r:vendor\Microsoft.Web.WebView2.Core.dll','/r:vendor\Microsoft.Web.WebView2.WinForms.dll',
 '/win32manifest:build\app.manifest','/win32icon:assets\Tongke.ico',
 '/resource:build\index.html,App.Ui','/resource:vendor\LICENSE.txt,App.License','/resource:vendor\NOTICE.txt,App.Notice',"/out:$target")
 foreach($name in $deps.Keys){
    if((Get-FileHash -LiteralPath "vendor\$name").Hash -ne $deps[$name]){throw "WebView2 hash mismatch: $name"}
    $flags+="/resource:vendor\$name,$name"
 }
 $html=Get-Content -LiteralPath src\ui.txt -Encoding utf8 -Raw
 $js=Get-Content -LiteralPath src\app.js -Encoding utf8 -Raw
 if(!$html.Contains('<!--APP_SCRIPT-->')){throw 'Missing JS insertion point'}
 [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'build\index.html'),$html.Replace('<!--APP_SCRIPT-->',$js),[Text.UTF8Encoding]::new($false))
 & "$fw\csc.exe" @flags src\Program.cs src\Main.cs src\Demo.cs src\Engine.cs src\Bridge.cs src\Desktop.cs src\TrayExit.cs src\Startup.cs src\LoginAttempt.cs
 if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
 Get-Item -LiteralPath $target | Select-Object FullName,Length
 if(!$AppOnly){ & .\build\installer.ps1 -Verify }
}finally{Pop-Location}
