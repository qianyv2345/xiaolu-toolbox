param([switch]$Install,[switch]$Remove,[switch]$TrustMachine,[switch]$UntrustMachine,[string]$CertificatePath,[string]$ExpectedThumbprint)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$ProgressPreference='SilentlyContinue'
function Open-TrustStore([string]$mode='ReadOnly'){
 $store=[Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople','LocalMachine');$store.Open($mode);return $store
}
# Only this certificate is changed by the elevated helper. Package registration stays with the launching user.
if($TrustMachine -or $UntrustMachine){
 try{
  $cert=[Security.Cryptography.X509Certificates.X509Certificate2]::new($CertificatePath)
  if($cert.Thumbprint -ne $ExpectedThumbprint -or $cert.Subject -ne 'CN=XiaoluToolbox Local'){throw 'Certificate identity mismatch'}
  $store=Open-TrustStore 'ReadWrite'
  try{if($TrustMachine){$store.Add($cert)}else{foreach($item in $store.Certificates){if($item.Thumbprint -eq $cert.Thumbprint){$store.Remove($item)}}}}finally{$store.Close()}
  exit 0
 }catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
}
function Change-MachineTrust([string]$cer,[string]$thumb,[bool]$add){
 $action=if($add){'-TrustMachine'}else{'-UntrustMachine'}
 $scriptPath=$PSCommandPath
 $arguments='-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "'+$scriptPath+'" '+$action+' -CertificatePath "'+$cer+'" -ExpectedThumbprint "'+$thumb+'"'
 $process=Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
 if($process.ExitCode -ne 0){throw '管理员操作未完成，未确认组件证书已安装。'}
}
$packageName='XiaoluToolbox.ExplorerImport'
$stateFolder=Join-Path $env:LOCALAPPDATA 'XiaoluToolbox\explorer-menu'
$statePath=Join-Path $stateFolder 'install.json'
$previous=$null
if(Test-Path -LiteralPath $statePath){$previous=Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json}
try{
 if($Remove){
  Get-AppxPackage -Name $packageName | Remove-AppxPackage
  if($previous -and $previous.TrustAdded){Change-MachineTrust $previous.Certificate $previous.Thumbprint $false}
  if(Test-Path -LiteralPath $statePath){Remove-Item -LiteralPath $statePath}
  Write-Output '已移除第一层右键菜单';exit 0
 }
 if(!$Install){throw '请选择安装或移除。'}
 if([Environment]::OSVersion.Version.Build -lt 22000){throw '第一层右键菜单需要 Windows 11。'}
 $applicationRoot=Split-Path -Parent $PSScriptRoot
 $package=Join-Path $PSScriptRoot 'XiaoluExplorer.msix'
 $cerPath=Join-Path $PSScriptRoot 'XiaoluExplorer.cer'
 $cert=[Security.Cryptography.X509Certificates.X509Certificate2]::new($cerPath)
 if($cert.Subject -ne 'CN=XiaoluToolbox Local' -or $cert.NotAfter -lt (Get-Date)){throw '随包的本地签名证书无效。'}
 $store=Open-TrustStore
 try{$existing=$store.Certificates | Where-Object {$_.Thumbprint -eq $cert.Thumbprint};$trustAdded=!$existing}finally{$store.Close()}
 if($trustAdded){Change-MachineTrust $cerPath $cert.Thumbprint $true}
 $removed=$false
 try{
  $current=Get-AppxPackage -Name $packageName
  if($current){$current | Remove-AppxPackage;$removed=$true}
  Add-AppxPackage -Path $package -ExternalLocation $applicationRoot -ErrorAction Stop
  $installed=Get-AppxPackage -Name $packageName
  if(!$installed -or $installed.Status -ne 'Ok'){throw 'Windows 未确认右键组件注册成功。'}
 }catch{
  if($trustAdded){try{Change-MachineTrust $cerPath $cert.Thumbprint $false}catch{Write-Warning '请在移除菜单时清理组件证书。'}}
  if($removed -and $previous -and (Test-Path -LiteralPath $previous.Package)){
   try{Add-AppxPackage -Path $previous.Package -ExternalLocation $previous.Root -ErrorAction Stop}catch{Write-Warning ('旧菜单恢复失败：'+$_)}
  }
  throw
 }
 $keepTrust=$trustAdded -or ($previous -and $previous.Thumbprint -eq $cert.Thumbprint -and $previous.TrustAdded)
 New-Item -ItemType Directory -Path $stateFolder -Force | Out-Null
 $savedCertificate=Join-Path $stateFolder ('trust-'+$cert.Thumbprint+'.cer')
 [IO.File]::WriteAllBytes($savedCertificate,$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
 @{Root=$applicationRoot;Package=$package;Certificate=$savedCertificate;Thumbprint=$cert.Thumbprint;TrustAdded=$keepTrust} | ConvertTo-Json | Set-Content -LiteralPath $statePath -Encoding UTF8
 Write-Output '已注册 Windows 11 第一层右键菜单。'
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
