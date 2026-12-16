$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent (Split-Path -Parent $root)
$sdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
$bt = Join-Path $sdk 'build-tools\36.0.0'
$platformJar = Join-Path $sdk 'platforms\android-35\android.jar'
$aapt2 = Join-Path $bt 'aapt2.exe'
$d8 = Join-Path $bt 'd8.bat'
$zipalign = Join-Path $bt 'zipalign.exe'
$apksigner = Join-Path $bt 'apksigner.bat'

$buildDir = Join-Path $root 'build'
Remove-Item -Recurse -Force $buildDir -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "$buildDir\gen","$buildDir\classes","$buildDir\dex" | Out-Null

Write-Host '[1/5] Linking AndroidManifest.xml with aapt2...'
$unaligned = Join-Path $buildDir 'unaligned.apk'
& $aapt2 link -I $platformJar --manifest (Join-Path $root 'AndroidManifest.xml') --java "$buildDir\gen" -o $unaligned --auto-add-overlay
if ($LASTEXITCODE -ne 0) { throw 'aapt2 link failed' }

Write-Host '[2/5] Compiling Java sources (target 1.8 for Android 5-17)...'
$javaFiles = Get-ChildItem -Path (Join-Path $root 'src'), "$buildDir\gen" -Filter '*.java' -Recurse | ForEach-Object { $_.FullName }
& javac --release 8 -cp $platformJar -d "$buildDir\classes" $javaFiles
if ($LASTEXITCODE -ne 0) { throw 'javac failed' }

Write-Host '[3/5] Converting bytecode to DEX with d8...'
$classFiles = Get-ChildItem -Path "$buildDir\classes" -Filter '*.class' -Recurse | ForEach-Object { $_.FullName }
& $d8 --min-api 21 --lib $platformJar --output "$buildDir\dex" $classFiles
if ($LASTEXITCODE -ne 0) { throw 'd8 failed' }

Write-Host '[4/5] Packaging classes.dex and aligning APK...'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($unaligned, [System.IO.Compression.ZipArchiveMode]::Update)
[System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$buildDir\dex\classes.dex", 'classes.dex', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
$zip.Dispose()

$aligned = Join-Path $buildDir 'aligned.apk'
& $zipalign -f 4 $unaligned $aligned
if ($LASTEXITCODE -ne 0) { throw 'zipalign failed' }

Write-Host '[5/5] Signing H-ADB-Helper.apk...'
$keystore = Join-Path $root 'hadb-helper.jks'
if (-not (Test-Path $keystore)) {
    & keytool -genkeypair -v -keystore $keystore -storepass hadb1234 -keypass hadb1234 -alias hadb -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=H-ADB Helper, O=asydalwr, C=IQ' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'keytool failed' }
}

$outDir = Join-Path $repoRoot 'tools\companion'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$finalApk = Join-Path $outDir 'H-ADB-Helper.apk'
& $apksigner sign --ks $keystore --ks-pass pass:hadb1234 --key-pass pass:hadb1234 --out $finalApk $aligned
if ($LASTEXITCODE -ne 0) { throw 'apksigner failed' }

& $apksigner verify --print-certs $finalApk
Get-Item $finalApk | Select-Object Name, Length
