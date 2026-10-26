param([Parameter(Mandatory=$true)][string]$Package,[Parameter(Mandatory=$true)][string]$PublicCertificate,[Parameter(Mandatory=$true)][string]$SignTool,[Parameter(Mandatory=$true)][string]$BuildState)
$ErrorActionPreference='Stop'
$store=[Security.Cryptography.X509Certificates.X509Store]::new('My','CurrentUser')
$store.Open('ReadWrite')
try{
 $cert=$null
 if(Test-Path -LiteralPath $BuildState){
  $thumb=(Get-Content -LiteralPath $BuildState -Raw).Trim()
  $cert=$store.Certificates | Where-Object {$_.Thumbprint -eq $thumb} | Select-Object -First 1
 }
 if(!$cert -or $cert.NotAfter -lt (Get-Date).AddDays(30)){
  $rsa=[Security.Cryptography.RSA]::Create(2048)
  $request=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=XiaoluToolbox Local',$rsa,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
  $usages=[Security.Cryptography.OidCollection]::new();$usages.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3')) | Out-Null
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($usages,$false))
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new([Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature,$true))
  $temporary=$request.CreateSelfSigned([DateTimeOffset]::Now.AddMinutes(-5),[DateTimeOffset]::Now.AddYears(2))
  $password=[Guid]::NewGuid().ToString('N')
  $bytes=$temporary.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,$password)
  $flags=[Security.Cryptography.X509Certificates.X509KeyStorageFlags]::UserKeySet -bor [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::PersistKeySet
  $cert=[Security.Cryptography.X509Certificates.X509Certificate2]::new($bytes,$password,$flags)
  $store.Add($cert);[Array]::Clear($bytes,0,$bytes.Length);$temporary.Dispose();$rsa.Dispose()
  Set-Content -LiteralPath $BuildState -Value $cert.Thumbprint -Encoding ASCII
 }
 [IO.File]::WriteAllBytes($PublicCertificate,$cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
 & $SignTool sign /fd SHA256 /sha1 $cert.Thumbprint /s My $Package
 if($LASTEXITCODE -ne 0){throw 'Shell package signing failed'}
}finally{$store.Close()}
