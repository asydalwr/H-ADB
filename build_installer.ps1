$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.19041.0\x64\signtool.exe'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $signtool)) { throw "signtool.exe not found at $signtool" }
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

Write-Host '[1/6] Building H-ADB application (Release)...'
dotnet build 'H-ADB.csproj' -c Release --source 'C:\Users\HAYDER\.nuget\packages' -v minimal
if ($LASTEXITCODE -ne 0) { throw 'dotnet build H-ADB failed' }

Remove-Item -Recurse -Force 'publish\app' -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path 'publish\app' | Out-Null
Copy-Item -Path 'bin\Release\net10.0-windows\*' -Destination 'publish\app' -Recurse -Force
Remove-Item 'publish\app\*.pdb','publish\app\*_test_report.txt' -Force -ErrorAction SilentlyContinue

Write-Host '[2/6] Ensuring Authenticode Code Signing certificate...'
$certSubject = 'CN=H-ADB Software Publisher, O=H-ADB, C=IQ'
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Subject -eq $certSubject } | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $certSubject -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(5)
}

New-Item -ItemType Directory -Force -Path 'dist' | Out-Null
$cerPath = Join-Path $root 'dist\H-ADB-Publisher.cer'
Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null

function Sign-Binary([string]$filePath) {
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $filePath | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $filePath" }
}

Write-Host '[3/6] Signing H-ADB binaries...'
Sign-Binary (Join-Path $root 'publish\app\H-ADB.exe')
Sign-Binary (Join-Path $root 'publish\app\H-ADB.dll')

Write-Host '[4/6] Packing payload zip...'
New-Item -ItemType Directory -Force -Path 'installer\payload' | Out-Null
$zipPath = Join-Path $root 'installer\payload\H-ADB-Payload.zip'
Remove-Item -Force $zipPath -ErrorAction SilentlyContinue
Compress-Archive -Path 'publish\app\*' -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host '[5/6] Compiling standalone single-file H-ADB-Setup.exe...'
$setupOut = Join-Path $root 'dist\H-ADB-Setup.exe'
$icoPath = Join-Path $root 'assets\app.ico'
$srcPath = Join-Path $root 'installer\SingleFileSetup.cs'
Remove-Item -Force $setupOut -ErrorAction SilentlyContinue

& $csc /nologo /target:winexe /platform:x64 /optimize+ "/win32icon:$icoPath" "/out:$setupOut" `
    /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
    /reference:Microsoft.CSharp.dll `
    "/resource:$zipPath,H_ADB_Setup.Payload.zip" "$srcPath"
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $setupOut)) { throw 'csc build failed for H-ADB-Setup.exe' }

Write-Host '[6/6] Signing and verifying H-ADB-Setup.exe...'
Sign-Binary $setupOut
$sig = Get-AuthenticodeSignature $setupOut
$sig | Format-List Status, StatusMessage, SignerCertificate
if ($sig.Status -eq 'NotSigned') { throw 'Signature missing on H-ADB-Setup.exe' }
Get-Item $setupOut | Select-Object Name, Length
