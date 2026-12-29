[CmdletBinding()]
param(
    [string] $AppPath = (Join-Path $PSScriptRoot '..\dist\Codex切换器.exe'),
    [string] $IconPath = (Join-Path $PSScriptRoot '..\assets\Tongke.ico'),
    [string] $OutPath = (Join-Path $PSScriptRoot '..\dist\Codex切换器-安装包.exe'),
    [switch] $Verify
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$inputApp = Get-Item -LiteralPath $AppPath
$icon = Get-Item -LiteralPath $IconPath
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutPath)
if ($target -eq $inputApp.FullName -or [IO.Path]::GetFileName($target) -ne 'Codex切换器-安装包.exe') {
    throw 'Use a distinct output named Codex切换器-安装包.exe.'
}
$dest = [IO.Path]::GetDirectoryName($target)
if (Test-Path -LiteralPath $target) {
    $old = Get-Item -LiteralPath $target
    if (($old.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $old.VersionInfo.ProductName -ne 'Codex切换器' -or $old.VersionInfo.FileDescription -ne 'Codex切换器-安装包') {
        throw 'Refusing to overwrite an unrecognized file.'
    }
}
$null = [IO.Directory]::CreateDirectory($dest)
$staging = Join-Path $dest ('.tk-build-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $staging
try {
    $installer = Join-Path $PSScriptRoot 'Installer.cs'
    $startup = Join-Path $PSScriptRoot '..\src\Startup.cs'
    $payload = Join-Path $staging 'payload.exe'
    $remove = Join-Path $staging 'Uninstall.exe'
    $output = Join-Path $staging 'Codex切换器-安装包.exe'
    $hashes = Join-Path $staging 'Digests.cs'
    $manifest = Join-Path $staging 'application.manifest'
    [IO.File]::Copy($inputApp.FullName, $payload)
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($payload))
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw 'Input does not have an MZ header.' }
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
            throw 'Input must be a Windows x64 executable.'
        }
    } finally { $reader.Dispose() }
    $xml = @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <assemblyIdentity version="0.2.2.0" processorArchitecture="amd64" name="CodexSwitcher.Setup" type="win32"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges>
    <requestedExecutionLevel level="asInvoker" uiAccess="false"/>
  </requestedPrivileges></security></trustInfo>
  <dependency><dependentAssembly><assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0" processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/></dependentAssembly></dependency>
</assembly>
'@
    [IO.File]::WriteAllText($manifest, $xml, [Text.Encoding]::UTF8)
    $flags = @('/nologo','/target:winexe','/codepage:65001','/utf8output','/optimize+','/langversion:5',
        '/platform:x64','/warnaserror+','/reference:System.Windows.Forms.dll,System.Drawing.dll,System.Core.dll,Microsoft.CSharp.dll',
        "/win32icon:$($icon.FullName)","/win32manifest:$manifest")
    & $compiler @flags "/out:$remove" $installer $startup
    if ($LASTEXITCODE -ne 0) { throw "Compiling uninstaller failed: $LASTEXITCODE" }
    $appHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $payload).Hash
    $removeHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $remove).Hash
    $compiled = 'internal static class Digests { public const string MainFile="' + $appHash + '", Remover="' + $removeHash + '"; }'
    [IO.File]::WriteAllText($hashes, $compiled, [Text.Encoding]::ASCII)
    & $compiler @flags '/define:INSTALLER' "/out:$output" "/resource:$payload,CodexSwitcher.App" "/resource:$remove,CodexSwitcher.Remove" $installer $hashes
    if ($LASTEXITCODE -ne 0) { throw "Compiling setup failed: $LASTEXITCODE" }
    # Verification is mandatory even if the caller does not explicitly pass -Verify.
    $check = Start-Process -FilePath $output -ArgumentList '--verify' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode -ne 0) { throw "Invalid embedded files: $($check.ExitCode)" }
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $inputApp.FullName).Hash -ne $appHash) {
        throw 'The input executable changed during packaging.'
    }
    if (Test-Path -LiteralPath $target) {
        [IO.File]::Replace($output, $target, (Join-Path $staging 'previous.exe'))
    } else { [IO.File]::Move($output, $target) }
    [PSCustomObject]@{ Installer=$target; AppSHA256=$appHash; InstallerSHA256=(Get-FileHash -Algorithm SHA256 -LiteralPath $target).Hash }
} finally {
    $item = Get-Item -LiteralPath $staging -Force
    if ($item.Parent.FullName -eq [IO.Path]::GetFullPath($dest).TrimEnd('\') -and
        $item.Name -match '^\.tk-build-[0-9a-f]{32}$' -and -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $item.FullName -Recurse -Force
    }
}
