# Run in a fresh GitHub-hosted runner from the repository root.
param([Parameter(Mandatory)][string]$Rid)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/windows-package.ps1"
. "$PSScriptRoot/windows-licenses.ps1"
. "$PSScriptRoot/windows-ruv1.ps1"

$asset, $digest = switch ($Rid) {
    'win-arm64' { 'windows-arm64-desktop'; 'acc25498500fb2a1f44d93e266d42850dc2f8a86b84dd09f03da49086cb5a6c1' }
    'win-x86' { 'windows-86-desktop'; '7a4d09030c6dbf918e4f73ab270c96d44ad2b2820024893aaf02dbf557353f9e' }
    'linux-x64' { 'linux-64'; '7f1b35e01ea59fd418fedb11b81ca1346bdcb3aa8121b628561f9d59c6f3a205' }
    'linux-arm64' { 'linux-arm64'; '2a53be434b0c5a0d3852247a69b9e710c1fc2bfef7cb3a8566a41a6f2d4fc502' }
    'osx-arm64' { 'macos-arm64'; 'b68f35ad7897eef2c5feaf076feca81fc375083745dabd2312793d8e4f9c8862' }
    default { throw "Unknown target $Rid" }
}
$revision = git rev-parse HEAD
if ($revision -ne $env:GITHUB_SHA -or (git status --porcelain)) { throw 'Expected a clean checkout' }
$version = ([xml](Get-Content v2rayN/Directory.Build.props -Raw)).Project.PropertyGroup.Version | Where-Object { $_ }
if ($version -ne '7.25.6') { throw 'Refresh upstream package pins' }
$project = './v2rayN/v2rayN.Desktop'
$work = (New-Item -ItemType Directory "$env:RUNNER_TEMP/work-$Rid").FullName
$dist = (New-Item -ItemType Directory "$env:RUNNER_TEMP/dist").FullName
$name = "v2rayN-QoL-RU-$version-qol+$($revision.Substring(0,8))-$Rid"
$stage = "$work/app"
dotnet publish "$project/v2rayN.Desktop.csproj" -c Release -r $Rid --self-contained true -o $stage `
    "-p:PathMap=$PWD=/_/v2rayN-qol" "-p:SourceRevisionId=$revision" -p:ContinuousIntegrationBuild=true `
    -p:DebugType=none -p:DebugSymbols=false -p:EnableSourceLink=false
Get-ChildItem $stage -File -Filter '*.pdb' -Recurse | Remove-Item

$url = "https://github.com/2dust/v2rayN/releases/download/$version/v2rayN-$asset.zip"
Invoke-WebRequest -Uri $url -OutFile "$work/base.zip" -TimeoutSec 300
if ((Get-FileHash "$work/base.zip").Hash -ne $digest) { throw "Unexpected SHA-256: $asset" }
Assert-CleanZip "$work/base.zip"
[IO.Compression.ZipFile]::ExtractToDirectory("$work/base.zip", "$work/base")
$tools = @(Get-ChildItem "$work/base" -Recurse -File | Where-Object Name -in 'AmazTool','AmazTool.exe')
if ($tools.Count -ne 1) { throw 'Expected one AmazTool' }
$assets = $tools[0].DirectoryName
Copy-Item $tools[0].FullName $stage
Copy-Item "$assets/bin" $stage -Recurse
foreach ($file in 'EnableLoopback.exe','geoip-only-cn-private.dat','srss/geoip-cn.srs','srss/geosite-cn.srs','srss/geosite-geolocation-cn.srs') {
    [IO.File]::Delete("$stage/bin/$file")
}
Add-BundledRussianRules "$stage/bin" $work ''
$null = New-Item -ItemType Directory "$stage/licenses"
Copy-Item LICENSE "$stage/licenses"
Copy-Item THIRD-PARTY.md "$stage/licenses/LICENSE-ThirdPartySources.txt"
"$url`nSHA-256: $digest" | Set-Content "$stage/licenses/LICENSE-PlatformSource.txt"
$driver = ''
if (Test-Path "$stage/bin/xray/wintun.dll") {
    $driver = if ($Rid -eq 'win-arm64') { 'arm64' } else { 'x86' }
}
Write-WindowsPackageLicenses $stage "$project/obj/project.assets.json" $driver
foreach ($item in Get-ChildItem $stage -Recurse -Force) {
    Assert-PackagePath $item.FullName.Substring($stage.Length + 1)
    if ($item.LinkType -or $item.Extension -in '.ps1','.bat','.cmd','.pdb') { throw "Unexpected file: $item" }
}
$ext = if ($IsWindows) { '.exe' } else { '' }
$programs = 'v2rayN','AmazTool','bin/xray/xray','bin/sing_box/sing-box'
foreach ($program in $programs) {
    $path = "$stage/$program$ext"
    if (!(Test-Path $path -PathType Leaf)) { throw "Missing $program" }
    if (!$IsWindows) { chmod 755 $path; file $path }
    else {
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($path))
        try {
            $reader.BaseStream.Position = 60
            $reader.BaseStream.Position = $reader.ReadInt32() + 4
            $expected = if ($Rid -eq 'win-arm64') { 43620 } else { 332 }
            if ($reader.ReadUInt16() -ne $expected) { throw "Wrong architecture: $program" }
        } finally { $reader.Dispose() }
    }
}
if (!$IsWindows) {
    Get-ChildItem "$stage/bin" -File -Recurse | Where-Object Extension -eq '' | ForEach-Object { chmod 755 $_.FullName }
}
if ($IsLinux -and $Rid -eq 'osx-arm64') {
    foreach ($program in $programs) {
        $info = file -b "$stage/$program"
        if ($info -notmatch 'Mach-O.*arm64') { throw "Expected Mach-O ARM64: $program ($info)" }
    }
    Write-Warning 'Cross-build: portable macOS ZIP only. No codesign, DMG or execution.'
} elseif ($IsMacOS -and (uname -m) -ne 'arm64') {
    foreach ($program in $programs) { lipo -verify_arch arm64 "$stage/$program" }
    Write-Warning 'Intel host: ARM64 executables inspected only.'
} else {
    & "$stage/bin/xray/xray$ext" version
    & "$stage/bin/sing_box/sing-box$ext" version
}
if ($IsMacOS) {
    bash scripts/package-macos.sh $stage $dist $name $version
} else {
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, "$dist/$name.zip")
    Assert-CleanZip "$dist/$name.zip" -RequireApp:$IsWindows
    if ($Rid -like 'linux-*') { bash scripts/package-linux.sh $stage $dist $name $version $Rid }
    if ($Rid -eq 'osx-arm64') {
        unzip -q "$dist/$name.zip" -d "$work/check"
        /usr/bin/diff -qr $stage "$work/check"
        foreach ($program in $programs) { /usr/bin/test -x "$work/check/$program" }
    }
}
