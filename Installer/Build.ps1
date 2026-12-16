# Build a per-user Windows x64 package with the SDK, MakeCab and Windows Installer.
# Run after dotnet restore. No installer extensions or global tools required.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = (New-Item -ItemType Directory -Force "$root/obj/setup-$([guid]::NewGuid().ToString('N'))").FullName
$pub = "$work/app"
$dotnet = Split-Path (Get-Command dotnet.exe).Source
$version = (Get-ChildItem "$dotnet/shared/Microsoft.NETCore.App" -Directory |
    Where-Object Name -Match '^10\.0\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1).Name
if (!$version -or !(Test-Path "$dotnet/packs/Microsoft.NETCore.App.Host.win-x64")) { throw 'Use the .NET 10 Windows x64 SDK.' }
dotnet publish "$root/src/MiniDSPSharp.Desktop" -c Release --no-restore --self-contained false -o $pub `
    -p:AppHostRelativeDotNet=runtime -p:AppHostDotNetSearch=AppRelative -p:DebugType=None `
    -p:IncludeSourceRevisionInInformationalVersion=false -v:q
if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
$appVersion = (Get-Item "$pub/MiniDSPSharp.Desktop.exe").VersionInfo.ProductVersion.Split('+')[0]
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part release version.' }
$name = "DansMiniDSP-$appVersion-win-x64.msi"
$package = "$work/$name"
Copy-Item "$root/LICENSE" "$pub/LICENSE.txt"
Copy-Item "$dotnet/LICENSE.txt","$dotnet/ThirdPartyNotices.txt" -Destination $work
$notices = @("Dan's miniDSP - adapted from Mathieu Rene's minidsp-rs (Apache-2.0)",'https://github.com/mrene/minidsp-rs','')
$deps = Get-Content "$pub/MiniDSPSharp.Desktop.deps.json" -Raw | ConvertFrom-Json
$cache = (Get-Content "$root/src/MiniDSPSharp.Desktop/obj/project.assets.json" -Raw | ConvertFrom-Json).packageFolders.PSObject.Properties.Name
foreach ($lib in $deps.libraries.PSObject.Properties) {
    if ($lib.Value.type -ne 'package') { continue }
    $path = $cache | ForEach-Object { Join-Path $_ $lib.Value.path } | Where-Object { Test-Path $_ } | Select-Object -First 1
    [xml]$spec = Get-Content (Get-ChildItem $path -Filter '*.nuspec' | Select-Object -First 1).FullName -Raw
    $meta = $spec.package.metadata
    $notices += @($lib.Name, $meta.authors, $meta.copyright, $meta.license.InnerText, $meta.licenseUrl, $meta.projectUrl, '')
}
$notices | Set-Content "$pub/Dependencies.txt" -Encoding utf8

$engine = New-Object -ComObject WindowsInstaller.Installer
$db = $engine.OpenDatabase($package, 3)
function Write-MsiTable($table, $columns, $types, $key, $rows) {
    $lines = @($columns, $types, "$table;$key") + $rows
    ($lines | ForEach-Object { $_.Replace(';',"`t").Replace('!',';') }) | Set-Content "$work/$table.idt" -Encoding ascii
    try { $db.Import($work,"$table.idt") } catch { throw "Failed to import $table. $_" }
}
function New-MsiGuid { [guid]::NewGuid().ToString('B').ToUpperInvariant() }
$upgrade = '{BC9BD864-548E-42EC-AC10-FD2AA13CC1F1}'
$summary = $db.SummaryInformation(20)
$summary.Property(2) = 'Installation Database'
$summary.Property(3) = "Dan's miniDSP"
$summary.Property(4) = 'Danie Barnardo'
$summary.Property(7) = 'x64;1033'
$summary.Property(9) = New-MsiGuid
$summary.Property(14) = 500
$summary.Property(15) = 10
$summary.Persist()
Write-MsiTable Property 'Property;Value' 's72;l0' Property @(
    "ProductCode;$(New-MsiGuid)", "UpgradeCode;$upgrade", "ProductName;Dan's miniDSP",
    "ProductVersion;$appVersion", 'ProductLanguage;1033', 'Manufacturer;Danie Barnardo',
    'ARPNOMODIFY;1', 'SecureCustomProperties;OLDPRODUCTS!NEWERPRODUCT'
)
Write-MsiTable Upgrade 'UpgradeCode;VersionMin;VersionMax;Language;Attributes;Remove;ActionProperty' 's38;S20;S20;S255;i4;S255;s72' 'UpgradeCode;VersionMin;VersionMax;Language;Attributes' @(
    "$upgrade;;$appVersion;;512;;OLDPRODUCTS", "$upgrade;$appVersion;;;2;;NEWERPRODUCT")
Write-MsiTable LaunchCondition 'Condition;Description' 's255;l255' Condition @(
    'NOT NEWERPRODUCT;A newer version is already installed.', 'VersionNT64;Windows x64 is required.')
Write-MsiTable Directory 'Directory;Directory_Parent;DefaultDir' 's72;S72;l255' Directory @(
    'TARGETDIR;;SourceDir','LocalAppDataFolder;TARGETDIR;.','Programs;LocalAppDataFolder;Programs',
    'APP;Programs;DANSDSP|DansMiniDSP','ProgramMenuFolder;TARGETDIR;.',
    'RT;APP;runtime','HostDir;RT;host','Fxr;HostDir;fxr',"FxrVer;Fxr;$version",
    'Shared;RT;shared','NetCore;Shared;NETCORE|Microsoft.NETCore.App',"NetVer;NetCore;$version",
    'Native;APP;runtimes','X64;Native;win-x64','WinLib;X64;native')
$folders = [ordered]@{
    APP = $pub
    WinLib = "$pub/runtimes/win-x64/native"
    RT = $work
    FxrVer = "$dotnet/host/fxr/$version"
    NetVer = "$dotnet/shared/Microsoft.NETCore.App/$version"
}
$ddf = @('.Set CabinetNameTemplate=app.cab','.Set DiskDirectoryTemplate=.','.Set CompressionType=MSZIP',
    '.Set MaxDiskSize=0','.Set MaxCabinetSize=0','.Set MaxCabinetFiles=0','.Set Cabinet=on','.Set Compress=on')
$files = @()
$components = @()
$features = @()
foreach ($folder in $folders.Keys) {
    $entries = Get-ChildItem $folders[$folder] -File | Where-Object {
        $_.Extension -notin '.pdb','.version' -and ($folder -ne 'RT' -or $_.Extension -eq '.txt')
    } | Sort-Object Name
    if (!$entries) { throw "Missing payload for $folder" }
    foreach ($entry in $entries) {
        $n = $files.Count + 1
        $id = "F$n"
        $short = "M$n" + $entry.Extension.Substring(0,[Math]::Min(4,$entry.Extension.Length))
        $files += "$id;C$n;$short|$($entry.Name);$($entry.Length);;;512;$n"
        $components += "C$n;$(New-MsiGuid);$folder;256;;$id"
        $features += "Main;C$n"
        $ddf += '"'+$entry.FullName+'" '+$id
        if ($entry.Name -eq 'MiniDSPSharp.Desktop.exe') { $exe = $id; $main = "C$n" }
    }
}
$ddf | Set-Content "$work/files.ddf" -Encoding ascii
Push-Location $work
try {
    makecab.exe /F files.ddf > build.log
    if ($LASTEXITCODE) { throw (Get-Content build.log -Tail 5) }
} finally { Pop-Location }
Write-MsiTable File 'File;Component_;FileName;FileSize;Version;Language;Attributes;Sequence' 's72;s72;l255;i4;S72;S20;I2;i4' File $files
Write-MsiTable Component 'Component;ComponentId;Directory_;Attributes;Condition;KeyPath' 's72;S38;s72;i2;S255;S72' Component $components
Write-MsiTable Feature 'Feature;Feature_Parent;Title;Description;Display;Level;Directory_;Attributes' 's38;S38;L64;L255;I2;i2;S72;i2' Feature @("Main;;Dan's miniDSP;;1;1;APP;0")
Write-MsiTable FeatureComponents 'Feature_;Component_' 's38;s72' 'Feature_;Component_' $features
Write-MsiTable Media 'DiskId;LastSequence;DiskPrompt;Cabinet;VolumeLabel;Source' 'i2;i4;L64;S255;S32;S72' DiskId @("1;$n;;#app.cab;;")
Write-MsiTable Shortcut 'Shortcut;Directory_;Name;Component_;Target;Arguments;Description;Hotkey;Icon_;IconIndex;ShowCmd;WkDir' 's72;s72;l128;s72;s72;S255;L255;I2;S72;I2;I2;S72' Shortcut @(
    "Start;ProgramMenuFolder;DANSDSP|Dan's miniDSP;$main;[#$exe];;USB controller;;;;1;APP",
    "Demo;ProgramMenuFolder;DANDEMO|Dan's miniDSP Demo;$main;[#$exe];--demo;Simulator without USB;;;;1;APP")
$record = $engine.CreateRecord(2)
$record.StringData(1) = 'app.cab'
$record.SetStream(2,"$work/app.cab")
$view = $db.OpenView('INSERT INTO `_Streams` (`Name`,`Data`) VALUES (?,?)')
$view.Execute($record)
$view.Close()
$cost = @('CostInitialize;;800','FileCost;;900','CostFinalize;;1000')
$early = @('FindRelatedProducts;;25','LaunchConditions;;100') + $cost
$sequence = $early + @('InstallValidate;;1400','InstallInitialize;;1500','RemoveExistingProducts;OLDPRODUCTS;1510',
    'ProcessComponents;;1600','UnpublishFeatures;;1800','RemoveShortcuts;;3200','RemoveFiles;;3500',
    'InstallFiles;;4000','CreateShortcuts;;4500','RegisterUser;;6000','RegisterProduct;;6100',
    'PublishFeatures;;6300','PublishProduct;;6400','InstallFinalize;;6600')
$admin = $cost + @('InstallValidate;;1400','InstallInitialize;;1500','InstallAdminPackage;;3900','InstallFiles;;4000','InstallFinalize;;6600')
foreach ($table in 'InstallExecuteSequence','AdminExecuteSequence','InstallUISequence','AdminUISequence') {
    $steps = switch ($table) {
        InstallExecuteSequence { $sequence }
        AdminExecuteSequence { $admin }
        InstallUISequence { $early + 'ExecuteAction;;1300' }
        AdminUISequence { $cost + 'ExecuteAction;;1300' }
    }
    Write-MsiTable $table 'Action;Condition;Sequence' 's72;S255;I2' Action $steps
}
$db.Commit()
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary) | Out-Null
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($view) | Out-Null
[Runtime.InteropServices.Marshal]::FinalReleaseComObject($db) | Out-Null
Copy-Item $package "$PSScriptRoot/$name" -Force
$hash = (Get-FileHash "$PSScriptRoot/$name").Hash.ToLowerInvariant()
"$hash  $name" | Set-Content "$PSScriptRoot/$name.sha256" -Encoding ascii
Write-Output "Built $name with $n files and .NET $version"
