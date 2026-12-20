param([string]$DotNet = 'dotnet')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src/VictoryLauncher.Desktop'
$stage = Join-Path $root ('.local/package-' + [guid]::NewGuid().ToString('N'))
$zip = "$stage.zip"

$options = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '--no-restore',
    '-p:VictoryLocalInstall=false', '-p:DebugType=None', '-p:DebugSymbols=false', "-p:PathMap=$root=/_")
# A previous incremental build can leave absolute PDB paths in referenced assemblies.
& $DotNet build $project @options --no-incremental
if ($LASTEXITCODE) { throw 'Build failed' }
& $DotNet publish $project @options --no-build -o $stage
if ($LASTEXITCODE) { throw 'Publish failed' }

$assets = Get-Content "$project/obj/project.assets.json" -Raw | ConvertFrom-Json
$deps = Get-Content "$stage/VictoryLauncher.Desktop.deps.json" -Raw | ConvertFrom-Json
function Copy-PackageNotice($package, $source, $destination) {
    $keys = @($deps.libraries.PSObject.Properties.Name | Where-Object {
        $_ -like "$package/*" -or $_ -like "runtimepack.$package/*"
    })
    if ($keys.Count -ne 1) { throw "Unexpected dependency $package" }
    $version = $keys[0].Split('/')[-1]
    foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
        $path = Join-Path $folder "$package/$version/$source"
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            Copy-Item -LiteralPath $path -Destination "$stage/$destination"
            return
        }
    }
    throw "Missing $package $source"
}
$core = 'Microsoft.NETCore.App.Runtime.win-x64'
Copy-PackageNotice $core LICENSE.TXT NET.LICENSE.txt
Copy-PackageNotice $core THIRD-PARTY-NOTICES.TXT NET.NOTICES.txt
Copy-PackageNotice Microsoft.WindowsDesktop.App.Runtime.win-x64 LICENSE WPF.LICENSE.txt
Copy-PackageNotice CommunityToolkit.Mvvm License.md MVVM.LICENSE.md
Copy-PackageNotice CommunityToolkit.Mvvm ThirdPartyNotices.txt MVVM.NOTICES.txt

$pin = ([xml](Get-Content "$root/src/PresentMon.props" -Raw)).Project.PropertyGroup.PresentMonHash
if ((Get-FileHash "$stage/PresentMon.exe").Hash -ne $pin) { throw 'Unexpected PresentMon hash' }
if ((Get-FileHash "$stage/PresentMon.LICENSE.txt").Hash -ne (Get-FileHash "$project/PresentMon.LICENSE.txt").Hash) {
    throw 'Unexpected PresentMon license'
}
foreach ($binary in Get-ChildItem $stage -File -Filter 'VictoryLauncher.*') {
    $bytes = [IO.File]::ReadAllBytes($binary.FullName)
    foreach ($encoding in @([Text.Encoding]::UTF8, [Text.Encoding]::Unicode)) {
        if ($encoding.GetString($bytes).IndexOf($root, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "Local build path in $binary"
        }
    }
}
foreach ($item in Get-ChildItem $stage -Force -Recurse) {
    $relative = $item.FullName.Substring($stage.Length + 1)
    if ($item.PSIsContainer) {
        if ($relative -match '^[a-z]{2,3}(-[a-z]{2,4})?$') { continue }
    } elseif ($relative -match '^([^\\/]+\.dll|[a-z]{2,3}(-[a-z]{2,4})?[\\/][^\\/]+\.resources\.dll|VictoryLauncher\.Desktop\.(exe|deps\.json|runtimeconfig\.json)|createdump\.exe|PresentMon\.exe|(PresentMon|NET|WPF|MVVM)\.(LICENSE|NOTICES)\.(txt|md))$') {
        continue
    }
    throw "Unexpected file or directory $relative"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
Get-FileHash $zip | Format-List
