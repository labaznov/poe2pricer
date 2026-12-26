# Build both portable distributions from a fresh checkout. No credentials required.
$ErrorActionPreference = 'Stop'
if (Test-Path release) { throw 'Use a fresh checkout without a release directory' }
$version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^(?:[2-9]|\d{2,})\.\d+\.\d+$') { throw 'Invalid release version' }
$stage = New-Item -ItemType Directory -Path 'work/portable' -ErrorAction Stop
$dist = New-Item -ItemType Directory -Path release
foreach ($variant in 'standalone', 'framework-dependent') {
    $out = Join-Path $stage.FullName $variant
    $folder = Join-Path $out 'ExileLens'
    $standalone = $variant -eq 'standalone'
    $suffix = if ($standalone) { '' } else { '-framework-dependent' }
    $zip = Join-Path $dist.FullName "ExileLens-$version-win-x64$suffix.zip"
    dotnet publish src/Poe2Pricer.App -c Release -r win-x64 --self-contained $standalone --no-restore -o $folder -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true -m:1
    if ($LASTEXITCODE) { throw "Publish failed for $variant" }
    $binary = Get-Item -LiteralPath (Join-Path $folder 'ExileLens.exe')
    if ($binary.VersionInfo.ProductName -ne 'Exile Lens') { throw 'Incorrect application identity' }
    if ($binary.VersionInfo.ProductVersion.Split('+')[0] -ne $version) { throw 'Incorrect release version' }
    if (Get-ChildItem -LiteralPath $folder -File -Recurse | Where-Object Name -Match 'ffmpeg|\.pdb$') {
        throw 'Unexpected media wrapper or debug symbols in release'
    }
    Copy-Item -LiteralPath LICENSE, THIRD_PARTY_NOTICES.md -Destination $folder
    [IO.Compression.ZipFile]::CreateFromDirectory($out, $zip)
}
$sums = Get-ChildItem -LiteralPath $dist.FullName -Filter '*.zip' | Sort-Object Name | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
}
[IO.File]::WriteAllText((Join-Path $dist.FullName 'SHA256SUMS.txt'), ($sums -join "`n") + "`n")
$sums
