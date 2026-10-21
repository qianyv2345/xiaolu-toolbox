param(
    [string]$ObsPath = "$env:LOCALAPPDATA\XiaoluToolbox\obs-recording\32.2.2\bin\64bit\obs64.exe",
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
$target = [IO.Path]::GetFullPath($ObsPath)
if ([IO.Path]::GetFileName($target) -ne 'obs64.exe' -or $target -notlike '*\XiaoluToolbox\obs-recording\32.2.2\bin\64bit\obs64.exe') {
    throw 'Unexpected OBS path; no firewall rules were changed.'
}
if ($CheckOnly) { Write-Output "Block external inbound only: $target"; exit 0 }
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $command = "& '" + $PSCommandPath.Replace("'", "''") + "' -ObsPath '" + $target.Replace("'", "''") + "'"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $child = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-EncodedCommand',$encoded) -PassThru -Wait
    exit $child.ExitCode
}
$sha = [Security.Cryptography.SHA256]::Create()
try { $suffix = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($target.ToLowerInvariant())))).Replace('-','').Substring(0,12) }
finally { $sha.Dispose() }
$name = "XiaoluToolbox-OBS-LocalOnly-$suffix"
if (-not (Get-NetFirewallRule -Name $name -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -Name $name -DisplayName 'Xiaolu Toolbox OBS - block external inbound' -Group 'XiaoluToolbox Recording' -Direction Inbound -Action Block -Profile Any -Program $target | Out-Null
}
$rule = Get-NetFirewallRule -Name $name
if ($rule.Enabled -ne 'True' -or $rule.Action -ne 'Block') { throw 'Existing rule is inactive; check Windows Firewall.' }
Write-Output 'Configured. Local recording remains available; external inbound access is blocked.'
