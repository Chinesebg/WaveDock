# Run with PowerShell 7 after dotnet publish. Does not install certificates or change trust settings.
param([string]$PublishDir = "artifacts\publish", [switch]$TestSign, [string]$OutputDir)
$ErrorActionPreference = "Stop"
Set-Location (Split-Path $PSScriptRoot -Parent)
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }
$project = [xml](Get-Content -LiteralPath "src\WaveDock\WaveDock.csproj" -Raw)
$sdkVersion = ($project.Project.ItemGroup.PackageReference | Where-Object Include -eq 'Microsoft.Windows.SDK.BuildTools').Version
$sdkBin = ([version]$sdkVersion).ToString(3) + ".0"
$sdk = Join-Path $packages "microsoft.windows.sdk.buildtools\$sdkVersion\bin\$sdkBin\x64"
$manifest = [xml](Get-Content -LiteralPath "$PSScriptRoot\AppxManifest.xml" -Raw)
$version = ([version]$manifest.Package.Identity.Version).ToString(3)
if ($version -ne $project.Project.PropertyGroup.Version) { throw "Project and APPX versions differ." }
$source = (Resolve-Path -LiteralPath $PublishDir).Path
if (!(Test-Path -LiteralPath "$source\WaveDock.exe") -or !(Test-Path -LiteralPath "$source\WaveDock.pri")) { throw "Publish WinUI resources first." }
$stage = Join-Path $env:TEMP ("WaveDock-appx-" + [guid]::NewGuid().ToString("N"))
$destination = if ($OutputDir) { [IO.Path]::GetFullPath($OutputDir, $PWD.Path) } else { Join-Path $PWD "artifacts\packages\$version" }
New-Item -ItemType Directory -Path $destination -Force | Out-Null
New-Item -ItemType Directory -Path "$stage\Assets" -Force | Out-Null
try {
    # Include runtime payloads only. Never copy a folder of recordings or arbitrary user files.
    foreach ($file in Get-ChildItem -LiteralPath $source -File -Recurse) {
        $relative = [IO.Path]::GetRelativePath($source, $file.FullName)
        if ($file.LinkType -or $relative -match '(^|[\\/])Recordings([\\/]|$)') { continue }
        if ($file.Extension -notin '.dll','.exe','.winmd','.pri','.xbf','.mui' -and
            $relative -notmatch '^(WaveDock\.(deps|runtimeconfig)\.json|workloads(\.\w+)?\.json|WindowsAppSDK-(NOTICE|License)\.txt|Microsoft\.UI\.Xaml[\\/]Assets[\\/](map\.html|NoiseAsset_256x256_PNG\.png))$') { continue }
        $target = Join-Path $stage $relative
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
    foreach ($notice in 'NOTICE','license') {
        $runtime = ($project.Project.ItemGroup.PackageReference | Where-Object Include -eq 'Microsoft.WindowsAppSDK').Version
        Copy-Item -LiteralPath "$packages\microsoft.windowsappsdk.runtime\$runtime\$notice.txt" -Destination "$stage\WindowsAppSDK-$notice.txt" -Force
    }
    Copy-Item "$stage\WaveDock.pri" "$stage\resources.pri"
    Copy-Item "$PSScriptRoot\AppxManifest.xml" "$stage\AppxManifest.xml"
    Add-Type -AssemblyName System.Drawing
    $icon = [Drawing.Icon]::new("$PWD\src\WaveDock\WaveDock.ico", 256, 256)
    $bitmap = $icon.ToBitmap()
    foreach($item in @{'Small'=44;'Tile'=150;'StoreLogo'=50}.GetEnumerator()){
        $scaled = [Drawing.Bitmap]::new($bitmap, [int]$item.Value, [int]$item.Value)
        $scaled.Save("$stage\Assets\$($item.Key).png", [Drawing.Imaging.ImageFormat]::Png)
        $scaled.Dispose()
    }
    $bitmap.Dispose()
    $icon.Dispose()
    $appx = "$destination\WaveDock-$version-x64.appx"
    & "$sdk\makeappx.exe" pack /d $stage /p $appx /h SHA256 /o
    if ($LASTEXITCODE -ne 0) { throw "makeappx failed." }
} finally {
    $temp = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')
    if ((Split-Path $stage -Parent) -eq $temp -and (Split-Path $stage -Leaf) -match '^WaveDock-appx-[a-f0-9]{32}$' -and !(Get-Item -LiteralPath $stage).LinkType) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
if (!$TestSign) { return }
# One-time test certificate. No private key is retained or included in the package.
$rsa = [Security.Cryptography.RSA]::Create(3072)
$req = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=WaveDock Local',$rsa,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
$oids = [Security.Cryptography.OidCollection]::new()
[void]$oids.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
$req.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids,$true))
$req.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new([Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature,$true))
$req.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false,$false,0,$true))
$cert = $req.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-10), [DateTimeOffset]::UtcNow.AddYears(2))
$pfx = Join-Path $env:TEMP ("wavedock-" + [guid]::NewGuid().ToString('N') + ".pfx")
try {
    $password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    [IO.File]::WriteAllBytes($pfx, $cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password))
    & "$sdk\signtool.exe" sign /fd SHA256 /f $pfx /p $password $appx
    if ($LASTEXITCODE -ne 0) { throw "Test signing failed." }
    [IO.File]::WriteAllBytes("$destination\WaveDock-$version.cer", $cert.RawData)
    Write-Output ("Test certificate " + $cert.Thumbprint)
} finally {
    if(Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx -Force }
    $cert.Dispose()
    $rsa.Dispose()
}
