[CmdletBinding()]
param([switch]$WithChrome,[switch]$CheckCurrentUsage,[switch]$CheckLoginLink)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location -LiteralPath (Join-Path $PSScriptRoot '..')
try {
 $fw=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
 $opts=@('/nologo','/codepage:65001','/platform:x64','/langversion:5','/r:System.dll,System.Core.dll,System.Security.dll,System.Web.Extensions.dll,System.Windows.Forms.dll',"/r:$fw\WPF\UIAutomationClient.dll","/r:$fw\WPF\UIAutomationTypes.dll","/r:$fw\WPF\WindowsBase.dll")
 function Invoke-SwitcherFixture([string]$name,[string[]]$sources,[string[]]$cliArgs=@()){
     $exe="build\$name.exe"
     & "$fw\csc.exe" @opts "/out:$exe" @sources "tests\$name.cs"
     if($LASTEXITCODE){throw "Failed to compile $name"}
     & ".\$exe" @cliArgs
     if($LASTEXITCODE){throw "Check exited $LASTEXITCODE ($name)"}
 }
 $desktop=@('src\Desktop.cs','src\TrayExit.cs')
 Invoke-SwitcherFixture 'DesktopTests' $desktop @('--inspect')
 Invoke-SwitcherFixture 'DesktopLiveTests' $desktop
 Invoke-SwitcherFixture 'BridgeTests' @('src\Bridge.cs','/define:BRIDGE_TESTS')
 Invoke-SwitcherFixture 'EngineTests' @('src\Engine.cs','src\LoginAttempt.cs','/define:ENGINE_TESTS')
 Invoke-SwitcherFixture 'StartupTests' @('src\Startup.cs','/r:Microsoft.CSharp.dll')
 if($WithChrome){node .\tests\ui.cjs; if($LASTEXITCODE){throw 'UI tests failed'}}
 $stage=Join-Path (Resolve-Path 'build').Path ('verify-'+[guid]::NewGuid().ToString('N'))
 $install=(Resolve-Path 'dist\Codex切换器-安装包.exe').Path
 $p=Start-Process -FilePath $install -ArgumentList ('--extract "' + $stage + '"') -WindowStyle Hidden -PassThru -Wait
 if($p.ExitCode -ne 0){throw "Installer extract failed: $($p.ExitCode)"}
 $app=Join-Path $stage 'Codex切换器.exe'
 if((Get-FileHash -LiteralPath $app).Hash -ne (Get-FileHash -LiteralPath 'dist\Codex切换器.exe').Hash){throw 'Extracted EXE mismatch'}
 $p=Start-Process -FilePath $app -WorkingDirectory $stage -ArgumentList '--self-test' -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit(60000) -or $p.ExitCode -ne 0){throw "WebView2 self-test failed"}
 foreach($f in 'ui-selftest.png','sync-selftest.png','settings-selftest.png','login-selftest.png'){
   $image=Get-Item -LiteralPath (Join-Path $stage $f)
   if($image.Length -lt 5000){throw 'Unexpected empty screenshot'}
   Copy-Item -LiteralPath $image.FullName -Destination (Join-Path 'build' $f)
 }
 $p=Start-Process -FilePath $app -WorkingDirectory $stage -ArgumentList '--self-test --startup' -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit(60000) -or $p.ExitCode -ne 0){throw "Startup tray test failed"}
 Write-Output 'PASS: installer and digest, WebView2, tray, demo, sync, switch, settings, login link, failure, cancel, retry, exit, startup, manual reopen'
 if($CheckLoginLink){Invoke-SwitcherFixture 'LoginLinkTests' ($desktop+@('src\Bridge.cs')) @('--cancel-only')}
 if($CheckCurrentUsage){Invoke-SwitcherFixture 'UsageCheck' ($desktop+@('src\Engine.cs','src\Bridge.cs','src\LoginAttempt.cs')) @('--refresh-only')}
}finally { Pop-Location }
