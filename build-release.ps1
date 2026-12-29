$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$project = Join-Path $root "src\FortniteCinematicSettings\FortniteCinematicSettings.csproj"
$testProject = Join-Path $root "tests\FortniteCinematicSettings.Tests\FortniteCinematicSettings.Tests.csproj"
$publish = Join-Path $root "publish"
$release = Join-Path $root "release"
$iscc = Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"
if (!(Test-Path $iscc)) {
    $iscc = Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"
}

$assets = Join-Path $release "GitHubAssets"
foreach ($folder in @($publish, $release, $assets)) {
    if (Test-Path -LiteralPath $folder) {
        $existing = Get-Item -LiteralPath $folder -Force
        if (!$existing.PSIsContainer -or $existing.FullName -ne [IO.Path]::GetFullPath($folder) -or
            $existing.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing to publish to an unexpected directory: $folder"
        }
    }
}
New-Item -ItemType Directory -Force -Path $publish, $release, $assets | Out-Null

dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { throw "Application build failed." }

dotnet run --project $testProject -c Release
if ($LASTEXITCODE -ne 0) { throw "Application tests failed." }

dotnet publish $project -c Release -r win-x64 --self-contained true -o $publish
if ($LASTEXITCODE -ne 0) { throw "Application publish failed." }
$publishedExe = Get-Item -LiteralPath (Join-Path $publish "FortniteGraphicsMasterUtility.exe")
if ($publishedExe.Length -ge 100MB) { throw "Standalone executable is too large for the GitHub folder." }

if (!(Test-Path $iscc)) {
    throw "Inno Setup compiler not found at $iscc"
}

& $iscc (Join-Path $root "installer\FortniteCinematicSettings.iss")
if ($LASTEXITCODE -ne 0) { throw "Installer build failed." }

$setup = Get-Item -LiteralPath (Join-Path $release "FortniteGraphicsMasterUtility-Setup.exe")
$version = ([xml](Get-Content -Raw -LiteralPath $project)).Project.PropertyGroup.Version
$manifestVersion = ([xml](Get-Content -Raw -LiteralPath (Join-Path (Split-Path $project) "app.manifest"))).assembly.assemblyIdentity.version
if ($setup.VersionInfo.FileVersion.Trim() -ne $version -or $publishedExe.VersionInfo.FileVersion -ne "$version.0" -or
    $manifestVersion -ne "$version.0") { throw "The app, manifest and installer versions must match." }

$packages = [ordered]@{
    "FortniteGraphicsMasterUtility-SETUP.exe" = $setup.FullName
    "FortniteGraphicsMasterUtility-STANDALONE.exe" = $publishedExe.FullName
}
$sums = foreach ($item in $packages.GetEnumerator()) {
    $target = Join-Path $assets $item.Key
    Copy-Item -LiteralPath $item.Value -Destination $target -Force
    $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($item.Key)"
}
[IO.File]::WriteAllLines((Join-Path $assets "SHA256SUMS.txt"), [string[]]$sums, [Text.Encoding]::ASCII)
Write-Host "GitHub release assets for v$version : $assets"
Write-Host "Release executable: $publish\FortniteGraphicsMasterUtility.exe"
Write-Host "Installer: $release\FortniteGraphicsMasterUtility-Setup.exe"
