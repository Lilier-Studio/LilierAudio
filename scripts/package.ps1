#Requires -Version 7.4
<#
Builds and audits a local portable ZIP. No repository or Release write operations.
See docs/packaging.md for sources, audit scope and verification.
#>
[CmdletBinding()]
param([switch]$UseLocalFeed, [switch]$Offline)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Build on Windows x64.' }
if ($env:CI -and ($Offline -or $UseLocalFeed)) { throw 'CI requires a full online audit and restore.' }
. "$PSScriptRoot/env.ps1"
$projectDir = Split-Path $PSScriptRoot
$version = '0.1.0'
$sdk = '10.0.405'
$nuget = '7.9.1-rc.57119+13555f31c663b9fca05fc48a172e8be68c334d5c.13555f31c663b9fca05fc48a172e8be68c334d5c'
$runtime = '10.0.16'
$hostId = 'Microsoft.NETCore.App.Host.win-x64'
$hostSHA256 = 'AE8F9F4DEAF8CCBCAC32D7513062D3847D14A7B46CBD883BD2EDD6AFA5D49796'
$coreId = 'Microsoft.NETCore.App.Runtime.win-x64'
$desktopId = 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
$brandPins = [ordered]@{
    'lilier.ico' = '2CF1EC7824E7DE24184DB8F9F33DBF1ADF9E70BB0E669737C04EE5F2BC288CE7'
    'mark.xaml' = 'C3A103B72841DFBBC924C11F50AF206A13F06CAB2D0E79F40371466B5F7A2192'
    'splash.png' = '9F8015DD6A03FC05BE86B8ADF0923C615235A00E4F344B7E3F4E58A830D036B2'
    'lilier-white.png' = '66CD689154B33409EE7E29C2F05040349B83ECE2CCF53A0A1409810F5BE08ED6'
}
$nativeName = 'LilierAudio.Ogg.dll'
$nativePath = Join-Path $projectDir ".work/ogg-native/$nativeName"
$vendorPin = '68084F70AE3FF26A0C83DA1CB4FDDB815B79F4E55B2B8356BF4E6DC7AE164A63'
$xiph = @(
    @{ Id='ogg'; Name='libogg'; Version='1.3.6'; SHA256='e347b59c29e8f938bb48b2fda5da02f2d5d97316c004abaa76e171cf4a2fbdd7' }
    @{ Id='vorbis'; Name='libvorbis'; Version='1.3.7'; SHA256='57c8bc92d2741934b8dc939af49c2639edc44b8879cba2ec14ad3189e2814582' }
)
$projectDirs = 'src/LilierAudio.Core','src/LilierAudio.App','tests/LilierAudio.Tests',
    'tests/CaptureProbe','tests/MediaProbe','tests/WindowProbe'
# SDK-generated downloadDependencies are absent from packages.lock.json.
# Pin the actual signed nupkg files, including the restore-only ASP.NET pack.
$packagePins = [ordered]@{
    $coreId = '827548A84EFCC434130D8BE0B4F997783DF862F3133AC344DF53059A76130370BE5AD7D6F3D64E75A35A4AC038E2AE5D289C3112DC72D562A0561250985C56F4'
    $desktopId = 'CA9794A2501CC6ECC2F5BC99EC0AB7BB9FCF91801F29999C177B3FE9AC1BF83EE7DE67CFBEC6392193A89DF1AEF37BD258D5472EB3B515B8F004EB924F67131D'
    'Microsoft.AspNetCore.App.Runtime.win-x64' = '08C7076496A032763811B821B16DC65E81A3E4D55BC6A12928045258F5E7168C99028806AC7B136F474947A8B0244524874D82E43AA1A8DBB5ADBD68679EB99F'
}
$noticePins = @{
    'libogg-1.3.6-COPYING.txt' = 'D2AB5758336489DA61C12CC5BB757DA5339C4AE9001F9BB0562B4370249AF814'
    'libvorbis-1.3.7-COPYING.txt' = 'EC1815DB59FCD302846DF949D7424876CB2E2DC5ED1606C5FB0B36787B1CF43A'
    'Microsoft-NET-Library.html' = '0F69BE2C8AC44C3980047664C3347FF22CBA5842DC9D8B0A88A4F0914645A780'
    'Microsoft-Windows-SDK.html' = '2A52C64E72D2F5D04DEE4B1F018AF75F3929013152EE48CF5B0FC5121A6CFEE0'
    'dotnet-win-x64-LICENSE.txt' = '7F6839A61CE892B79C6549E2DC5A81FDBD240A0B260F8881216B45B7FDA8B45D'
    'dotnet-win-x64-ThirdPartyNotices.txt' = '387F2A4D457D0885D65589C117DAB1BB9F36F2B8E0DFDCF807855078B05F5450'
    'runtime-LICENSE.TXT' = 'D7A68596AB69B06F51CA278A6545148E4269A9381C26D597C13DF5D88E08CF5B'
    'runtime-THIRD-PARTY-NOTICES.TXT' = '30223B42688D7BD349B4DCF0008EE14B4F2364A6A7FC504EE2E4276F873C7E20'
    'windowsdesktop-LICENSE.TXT' = 'A89886665765362EB77E0F8E26602C924520041D1711B2EEDC136434FE4D01AB'
    'winforms-LICENSE.TXT' = 'AE48DF11A335DC1A615F4F938B69CBA73BCF4485C4F97AF49B38EFB0F216353B'
    'winforms-THIRD-PARTY-NOTICES.TXT' = '5A412B38EFAE0B162DC0893B319023F4CD14A8985A0F9F9AE01AC052B37A36EB'
    'wpf-LICENSE.TXT' = 'AE48DF11A335DC1A615F4F938B69CBA73BCF4485C4F97AF49B38EFB0F216353B'
    'wpf-THIRD-PARTY-NOTICES.TXT' = 'D23DBA2FEE20C6B59D8F7088EE9ED372459C952A319B7CA90F3EEC370CC76EB9'
}

function Get-Digest([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Assert-EmbeddedBranding([string]$AssemblyPath) {
    # Inspect the published WPF resources without loading or executing the application.
    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($AssemblyPath))
    try {
        $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $base = $pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress
        foreach ($handle in $metadata.ManifestResources) {
            $item = $metadata.GetManifestResource($handle)
            if ($metadata.GetString($item.Name) -cne 'LilierAudio.g.resources') { continue }
            $section = $pe.GetSectionData([int]($base + $item.Offset)).GetReader()
            $data = $section.ReadBytes($section.ReadInt32())
            $reader = [Resources.ResourceReader]::new([IO.MemoryStream]::new($data, $false))
            try {
                foreach ($name in $brandPins.Keys -like '*.png') {
                    $kind = $bytes = $null
                    $reader.GetResourceData("brand/$name", [ref]$kind, [ref]$bytes)
                    # A stream in a .resources file starts with a 4-byte length.
                    if ($kind -ne 'ResourceTypeCode.Stream' -or [BitConverter]::ToInt32($bytes, 0) -ne ($bytes.Length - 4)) {
                        throw "Invalid embedded image resource: $name"
                    }
                    $stream = [IO.MemoryStream]::new($bytes, 4, $bytes.Length - 4, $false)
                    try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
                    finally { $stream.Dispose() }
                    if ($hash -ne $brandPins[$name]) { throw "Embedded branding mismatch: $name" }
                }
            } finally { $reader.Dispose() }
            return
        }
        throw 'Application resource table missing.'
    } finally { $pe.Dispose() }
}

function Read-VerifiedNativeBuild {
    $info = Get-Content -Raw -LiteralPath '.work/ogg-native/build.json' | ConvertFrom-Json
    $key = @($vendorPin, $info.Toolset, $info.Compiler, $info.WindowsSDK,
        (Get-Digest 'native/ogg_bridge.c'), (Get-Digest 'scripts/build-ogg.ps1')) -join ':'
    if ($info.Toolset -notmatch '^14\.44\.\d+$' -or $info.Compiler -notmatch '^19\.44\.\d+(\.\d+)?$' -or
        $info.WindowsSDK -ne '10.0.26100.0' -or ($info.Imports -join ',') -ne 'KERNEL32.dll' -or
        (Get-Digest 'native/vendor.sha256') -ne $vendorPin -or $info.Key -ne $key -or
        (Get-Digest $nativePath) -ne $info.SHA256) {
        throw 'Unexpected native bridge build, inputs, toolchain or imports.'
    }
    return $info
}

function Get-EntryDigest([IO.Compression.ZipArchiveEntry]$Entry) {
    $stream = $Entry.Open()
    try { [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
    finally { $stream.Dispose() }
}

function Assert-PrivateDataAbsent([string]$Text, [string]$Label) {
    # Never echo possible findings to a CI log.
    if ($Text -match '(?i)(?:[a-z]:[\\/]+Users[\\/]+[^\\/\s]+|-----BEGIN (?:[\w ]+ )?PRIVATE KEY-----|gh[pousr]_[a-z0-9]{30,}|github_pat_[a-z0-9_]{30,}|AKIA[A-Z0-9]{16}|sk-[a-z0-9_-]{32,}|(?:api[_-]?key|access[_-]?token|password)\s*[:=]\s*["''][^"'']{8,}["''])') {
        throw "Review possible private data in $Label. Sensitive values suppressed."
    }
}

function Test-Repository {
    if (!(Test-Path -LiteralPath '.git')) {
        if ($env:CI) { throw 'Full Git history required on CI.' }
        Write-Warning 'Source archive without Git history. Check the originating repository before distribution.'
        return 'SKIP (no local Git history)'
    }
    if ((git rev-parse --is-shallow-repository) -ne 'false') { throw 'Shallow history cannot be audited.' }
    $tracked = @(git -c core.quotepath=false ls-files) + @(git -c core.quotepath=false log --all --format= --name-only)
    if ($tracked -match '(?i)(^|/)(?:bin/|obj/|\.work/|dist/|\.env(?:\.|$)|settings\.json$|history\.json$)|\.(?:pem|pfx|key|cer|p12|wav|aac|mp3|m4a|flac|mp4|opus|ogg|dll|exe|nupkg|zip|log|tmp|lilier-part|partial)$') {
        throw 'Forbidden tracked files in repository or history. Investigate without rewriting history.'
    }
    git log --all --no-ext-diff -p -U0 --format='%an %ae %cn %ce %B' | ForEach-Object { Assert-PrivateDataAbsent $_ 'Git history' }
    git diff --cached --no-ext-diff -U0 | ForEach-Object { Assert-PrivateDataAbsent $_ 'Git index' }
    return "Checked $(git rev-list --all --count) commits and index (heuristic scan)"
}

function Test-FrameworkAdvisories {
    # NuGetAudit on PackageReferences alone can miss SDK downloadDependencies.
    Add-Type -Path "$sdkRoot/sdk/$sdk/NuGet.Versioning.dll"
    $target = [NuGet.Versioning.NuGetVersion]::Parse($runtime)
    $index = Invoke-RestMethod -Uri 'https://api.nuget.org/v3/vulnerabilities/index.json' -TimeoutSec 60
    if ($index.Count -lt 1 -or $index.Count -gt 16) { throw 'Invalid NuGet advisory index.' }
    $ranges = 0
    foreach ($page in $index) {
        if ($page.'@id' -notlike 'https://api.nuget.org/v3-vulnerabilities/*') { throw 'Unexpected advisory origin.' }
        $response = Invoke-WebRequest -Uri $page.'@id' -TimeoutSec 60
        $data = $response.Content | ConvertFrom-Json -AsHashtable
        if ($data -isnot [Collections.IDictionary]) { throw 'Invalid NuGet advisory data.' }
        foreach ($id in @($packagePins.Keys) + $hostId) {
            foreach ($item in $data[$id.ToLowerInvariant()]) {
                $ranges++
                if ([NuGet.Versioning.VersionRange]::Parse($item.versions).Satisfies($target)) {
                    throw "NuGet advisory for $id $runtime at $($item.url)"
                }
            }
        }
    }
    if (!$ranges) { throw 'Empty advisory data for known framework IDs.' }
    $dates = @($index | ForEach-Object { ([DateTimeOffset]$_.'@updated').UtcDateTime.ToString('yyyy-MM-ddTHH:mm:ssZ') })
    return "NuGet VulnerabilityInfo ($($index.Count) pages, $ranges ranges, 4 pack IDs) no known match for $runtime. Sources: $($dates -join ', ')"
}

function Get-FrameworkFiles {
    $expected = @{}
    foreach ($id in $coreId, $desktopId) {
        $archive = [IO.Compression.ZipFile]::OpenRead($packages[$id])
        try {
            $reader = [IO.StreamReader]::new($archive.GetEntry('data/RuntimeList.xml').Open())
            try { [xml]$list = $reader.ReadToEnd() } finally { $reader.Dispose() }
            foreach ($file in $list.FileList.File) {
                if ($id -eq $desktopId -and $file.Profile -notmatch '\bWPF\b') { continue }
                $relative = $file.Path -replace '^runtimes/win-x64/(lib/net10\.0|native)/',''
                # Both profiles carry WindowsBase. WPF replaces the Core facade.
                if ($expected.ContainsKey($relative) -and $relative -ne 'WindowsBase.dll') {
                    throw "Duplicate package file $relative"
                }
                $expected[$relative] = @{
                    Source = "$id/$runtime"
                    SHA256 = Get-EntryDigest $archive.GetEntry($file.Path)
                }
            }
        } finally { $archive.Dispose() }
    }
    if ($expected.Count -ne 395) { throw 'Unexpected win-x64 WPF runtime file count.' }
    return $expected
}

function Test-AppHost {
    # A WinExe is the SDK host patched with a DLL name and PE resources.
    # Recreate it from the pinned template independently of obj/apphost.exe.
    $templatePath = "$sdkRoot/packs/$hostId/$runtime/runtimes/win-x64/native/apphost.exe"
    if ((Get-Digest $templatePath) -ne $hostSHA256) { throw 'Unrecognized SDK apphost.' }
    @'
<Project>
  <UsingTask TaskName="Microsoft.NET.Build.Tasks.CreateAppHost" AssemblyFile="$(MSBuildToolsPath)/Sdks/Microsoft.NET.Sdk/tools/net10.0/Microsoft.NET.Build.Tasks.dll" />
  <Target Name="RecreateHost">
    <CreateAppHost AppHostSourcePath="$(TemplatePath)" AppHostDestinationPath="check.exe"
                   AppBinaryName="LilierAudio.dll" IntermediateAssembly="publish/LilierAudio.dll"
                   WindowsGraphicalUserInterface="true" />
  </Target>
</Project>
'@ | Set-Content -LiteralPath "$scratch/check.proj"
    dotnet msbuild "$scratch/check.proj" -nologo -t:RecreateHost "-p:TemplatePath=$templatePath"
    if ((Get-Digest "$scratch/check.exe") -ne (Get-Digest "$publish/LilierAudio.exe")) {
        throw 'Published EXE does not match SDK host and compiled resources.'
    }
}

function Assert-Archive([string]$Path, [hashtable]$Expected) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $seen = @{}
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if ($seen.ContainsKey($name) -or $Expected.Keys -cnotcontains $name) { throw 'Unknown or duplicate ZIP entry.' }
            $seen[$name] = $true
            if ($entry.Length -ne $Expected[$name].Bytes -or (Get-EntryDigest $entry) -ne $Expected[$name].SHA256) {
                throw "ZIP content mismatch for $name"
            }
        }
        if ($seen.Count -ne $Expected.Count) { throw 'Incomplete ZIP.' }
    } finally { $zip.Dispose() }
}

function New-ComponentInventory([string]$ZipSHA256) {
    $components = @(
        @{
            type='library'; name='LilierAudio.Core'; version=$version; 'bom-ref'='core'
            hashes=@(@{alg='SHA-256'; content=$expected['LilierAudio.Core.dll'].SHA256})
        }
        @{
            type='library'; name=$nativeName; version=$version; 'bom-ref'='ogg-bridge'
            description='Local x64 bridge. The two Xiph components and release CRT are linked into this DLL.'
            hashes=@(@{alg='SHA-256'; content=$expected[$nativeName].SHA256})
            properties=@(
                @{name='lilier:source'; value='native/ogg_bridge.c'}
                @{name='lilier:sourceSHA256'; value=Get-Digest 'native/ogg_bridge.c'}
                @{name='lilier:vendorManifestSHA256'; value=$vendorPin}
                @{name='lilier:compiler'; value="MSVC $($nativeBuild.Compiler) /MT"}
                @{name='lilier:imports'; value=($nativeBuild.Imports -join ',')}
            )
        }
        foreach ($lib in $xiph) {
            $slug = "$($lib.Name)-$($lib.Version)"
            @{
                type='library'; name=$lib.Name; version=$lib.Version; 'bom-ref'=$lib.Id
                publisher='Xiph.org Foundation'
                licenses=@(@{license=@{id='BSD-3-Clause'}})
                properties=@(@{name='lilier:source';value="native/vendor/$slug"})
                externalReferences=@(
                    @{type='vcs'; url="https://github.com/xiph/$($lib.Id)/tree/v$($lib.Version)"}
                    @{
                        type='source-distribution'; url="https://downloads.xiph.org/releases/$($lib.Id)/$slug.zip"
                        hashes=@(@{alg='SHA-256';content=$lib.SHA256})
                    }
                )
            }
        }
        @{
            type='library'; name='Microsoft Visual C++ CRT'; version=$nativeBuild.Toolset; 'bom-ref'='msvc-crt'
            publisher='Microsoft'
            description='Static release CRT startup and VCRuntime from the x64 MSVC v143 toolset.'
            licenses=@(@{license=@{name='Microsoft Visual Studio license terms';url='https://visualstudio.microsoft.com/license-terms/'}})
            externalReferences=@(@{type='documentation'; url='https://learn.microsoft.com/en-us/cpp/c-runtime-library/crt-library-features?view=msvc-170'})
        }
        @{
            type='library'; name='Microsoft Universal CRT'; version=$nativeBuild.WindowsSDK; 'bom-ref'='windows-ucrt'
            publisher='Microsoft'
            description='Static release UCRT from the x64 Windows SDK.'
            licenses=@(@{license=@{name='Microsoft Windows SDK';url='https://learn.microsoft.com/en-us/legal/windows-sdk/license'}})
        }
        foreach ($id in $coreId, $desktopId, $hostId) {
            $licenseNames = @(@{license=@{id='MIT'}})
            if ($id -ne $hostId) {
                $licenseNames += @{license=@{name='Microsoft .NET Library'; url='https://dotnet.microsoft.com/en-us/dotnet_library_license.htm'}}
            }
            if ($id -eq $desktopId) {
                $licenseNames += @{license=@{name='Microsoft Windows SDK'; url='https://learn.microsoft.com/en-us/legal/windows-sdk/license'}}
            }
            $component = @{
                type='framework'; 'bom-ref'=$id; name=$id; version=$runtime; publisher='Microsoft'
                licenses=$licenseNames; purl="pkg:nuget/$id@$runtime"
            }
            if ($id -eq $hostId) {
                $component.properties = @(@{name='lilier:hostTemplateSHA256';value=$hostSHA256})
            } else {
                $component.hashes = @(@{alg='SHA-512'; content=$packagePins[$id]})
            }
            $component
        }
    )
    $bill = [ordered]@{
        bomFormat='CycloneDX'; specVersion='1.6'; serialNumber="urn:uuid:$([guid]::NewGuid())"; version=1
        metadata=@{
            timestamp=[DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
            component=@{
                type='application'; name='Lilier Audio'; 'bom-ref'='app'; version=$version
                hashes=@(@{alg='SHA-256'; content=$ZipSHA256})
            }
        }
        components=$components
        dependencies=@(
            @{ref='app'; dependsOn=@('core',$desktopId,$hostId,$coreId)}
            @{ref='core'; dependsOn=@($coreId,'ogg-bridge')}
            @{ref='ogg-bridge'; dependsOn=@('ogg','vorbis','msvc-crt','windows-ucrt')}
            @{ref='vorbis'; dependsOn=@('ogg')}
            @{ref='ogg'; dependsOn=@()}
            @{ref='msvc-crt'; dependsOn=@('windows-ucrt')}
            @{ref='windows-ucrt'; dependsOn=@()}
            @{ref=$desktopId; dependsOn=@($coreId)}
            @{ref=$hostId; dependsOn=@($coreId)}
            @{ref=$coreId; dependsOn=@()}
        )
        vulnerabilities=@(
            foreach ($id in 'CVE-2026-137078','CVE-2026-137079') {
                @{
                    id=$id
                    source=@{name='Debian Security Tracker';url="https://security-tracker.debian.org/tracker/$id"}
                    affects=@(@{ref='vorbis'})
                    analysis=@{
                        state='not_affected'; justification='code_not_present'
                        detail='This build excludes lib/vorbisfile.c and the vorbisfile API. Applies only to this compiled subset.'
                    }
                }
            }
        )
    }
    return $bill
}

Push-Location $projectDir
try {
    if ((dotnet --version) -ne $sdk) { throw "Requires the pinned .NET SDK $sdk." }
    if ((dotnet nuget --version) -ne $nuget) { throw "Requires NuGet supplied by SDK $sdk." }
    $sdkRoot = Split-Path (Get-Command dotnet.exe).Source
    foreach ($name in $brandPins.Keys) {
        if ((Get-Digest "assets/brand/$name") -ne $brandPins[$name]) {
            throw "Unreviewed branding input: $name. Verify the original asset and rights statement."
        }
    }
    $history = Test-Repository
    Write-Host $history
    $restore = @('restore','LilierAudio.slnx','--configfile','NuGet.Config','--locked-mode','--force','-warnaserror')
    if ($UseLocalFeed -or $Offline) {
        foreach ($id in $packagePins.Keys) {
            $sourcePath = ".work/feed/$id.$runtime.nupkg".ToLowerInvariant()
            if ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA512).Hash -ne $packagePins[$id]) {
                throw "Unexpected local feed content for $id"
            }
        }
        $restore += '--source','.work/feed'
    }
    if ($Offline) {
        $restore += '-p:NuGetAudit=false'
        $advisories = 'SKIP online vulnerability audit and certificate recheck. INTERNAL TEST ONLY.'
        Write-Warning $advisories
    } else {
        $restore += '-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low'
    }
    [xml]$solution = Get-Content -Raw -LiteralPath 'LilierAudio.slnx'
    $projects = @($projectDirs | ForEach-Object { "$_/$(Split-Path -Leaf $_).csproj" })
    if (Compare-Object $projects $solution.Solution.Project.Path) { throw 'Unexpected solution projects.' }
    foreach ($dir in $projectDirs) {
        if (!(Test-Path -LiteralPath "$dir/packages.lock.json")) { throw "Missing lock file for $dir" }
        $references = @('LilierAudio.Core')
        if ($dir -eq 'tests/WindowProbe') { $references += 'LilierAudio' }
        $lock = Get-Content -Raw -LiteralPath "$dir/packages.lock.json" | ConvertFrom-Json -AsHashtable
        foreach ($target in $lock.dependencies.Values) {
            foreach ($dependency in $target.GetEnumerator()) {
                if ($dependency.Value.type -ne 'Project' -or $dependency.Key -notin $references) {
                    throw "Unreviewed lock file entry in $dir"
                }
            }
        }
    }
    dotnet @restore
    $downloads = @{}
    foreach ($dir in $projectDirs) {
        $assets = Get-Content -LiteralPath "$dir/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        $references = @("LilierAudio.Core/$version")
        if ($dir -eq 'tests/WindowProbe') { $references += "LilierAudio/$version" }
        foreach ($lib in $assets.libraries.GetEnumerator()) {
            if ($lib.Value.type -ne 'project' -or $lib.Key -notin $references) {
                throw "Unreviewed dependency in $dir"
            }
        }
        foreach ($framework in $assets.project.frameworks.Values) {
            foreach ($download in $framework.downloadDependencies) {
                if (!$packagePins.Contains($download.name) -or $download.version -ne "[$runtime, $runtime]") {
                    throw 'Unreviewed SDK download dependency.'
                }
                $downloads[$download.name] = $true
            }
        }
    }
    $packages = @{}
    foreach ($id in $packagePins.Keys) {
        $path = Join-Path $env:NUGET_PACKAGES "$id/$runtime/$id.$runtime.nupkg".ToLowerInvariant()
        if (!$downloads.ContainsKey($id) -or (Get-FileHash -LiteralPath $path -Algorithm SHA512).Hash -ne $packagePins[$id]) {
            throw "Unexpected SDK pack content or version for $id"
        }
        $packages[$id] = $path
    }
    if (!$Offline) {
        $files = @($packages.Values)
        dotnet nuget verify --all @files --configfile NuGet.Config
        $advisories = Test-FrameworkAdvisories
        Write-Host $advisories
    }

    $expected = Get-FrameworkFiles
    $scratch = Join-Path $projectDir ".work/package-$([guid]::NewGuid().ToString('N'))"
    $publish = Join-Path $scratch 'publish'
    $output = Join-Path $scratch 'output'
    $archiveName = "LilierAudio-v$version-win-x64-portable.zip"
    New-Item -ItemType Directory -Path $output | Out-Null
    # Rebuild before managed compilation so a previous native artifact cannot be reused as the baseline.
    & "$PSScriptRoot/build-ogg.ps1" -Force
    $nativeBuild = Read-VerifiedNativeBuild
    dotnet build LilierAudio.slnx -c Release --no-restore --no-incremental -p:DebugType=None -warnaserror
    if ((Get-Digest "src/LilierAudio.App/bin/Release/net10.0-windows/win-x64/$nativeName") -ne $nativeBuild.SHA256) {
        throw 'Application build does not contain the verified native bridge.'
    }
    dotnet tests/LilierAudio.Tests/bin/Release/net10.0-windows/LilierAudio.Tests.dll
    dotnet tests/CaptureProbe/bin/Release/net10.0-windows/CaptureProbe.dll --synthetic
    dotnet tests/MediaProbe/bin/Release/net10.0-windows/MediaProbe.dll
    dotnet publish src/LilierAudio.App/LilierAudio.App.csproj -c Release --no-build --no-restore -p:DebugType=None -o $publish
    Test-AppHost
    Assert-EmbeddedBranding "$publish/LilierAudio.dll"
    if ((Read-VerifiedNativeBuild).SHA256 -ne $nativeBuild.SHA256) { throw 'Native bridge changed during build or test.' }
    $deps = Get-Content -Raw -LiteralPath "$publish/LilierAudio.deps.json" | ConvertFrom-Json -AsHashtable
    $ids = @("LilierAudio/$version","LilierAudio.Core/$version","runtimepack.$coreId/$runtime","runtimepack.$desktopId/$runtime")
    if (Compare-Object $ids @($deps.libraries.Keys)) { throw 'Unexpected application dependency manifest.' }
    $config = Get-Content -Raw -LiteralPath "$publish/LilierAudio.runtimeconfig.json" | ConvertFrom-Json
    $frameworks = @($config.runtimeOptions.includedFrameworks | ForEach-Object { "$($_.name)/$($_.version)" })
    if (Compare-Object @("Microsoft.NETCore.App/$runtime","Microsoft.WindowsDesktop.App/$runtime") $frameworks) {
        throw 'Unexpected framework versions or non-self-contained build.'
    }
    $ownFiles = @{
        $nativeName=$nativePath
        'LilierAudio.Core.dll'='src/LilierAudio.Core/obj/Release/net10.0-windows/LilierAudio.Core.dll'
        'LilierAudio.dll'='src/LilierAudio.App/obj/Release/net10.0-windows/win-x64/LilierAudio.dll'
        'LilierAudio.exe'="$scratch/check.exe"
        'LilierAudio.deps.json'='src/LilierAudio.App/bin/Release/net10.0-windows/win-x64/LilierAudio.deps.json'
        'LilierAudio.runtimeconfig.json'='src/LilierAudio.App/bin/Release/net10.0-windows/win-x64/LilierAudio.runtimeconfig.json'
    }
    foreach ($name in $ownFiles.Keys) {
        $source = if ($name -eq 'LilierAudio.exe') { "$hostId/$runtime + LilierAudio/$version" } else { "LilierAudio/$version" }
        if ($name -eq $nativeName) {
            $source = "LilierAudio.Ogg/$version + libogg/1.3.6 + libvorbis/1.3.7 + MSVC CRT/$($nativeBuild.Toolset) + UCRT/$($nativeBuild.WindowsSDK) (static)"
        }
        $expected[$name] = @{ Source=$source; SHA256=Get-Digest $ownFiles[$name] }
    }
    if ($expected[$nativeName].SHA256 -ne $nativeBuild.SHA256) { throw 'Native bridge baseline mismatch.' }
    New-Item -ItemType Directory -Path "$publish/licenses" | Out-Null
    foreach ($name in $noticePins.Keys) {
        $source = if ($name -like 'lib*-COPYING.txt') { 'Xiph.org Foundation / BSD-3-Clause' } else { 'Microsoft / .NET upstream notices' }
        $expected["licenses/$name"] = @{ Source=$source; SHA256=$noticePins[$name] }
        Copy-Item -LiteralPath "licenses/$name" -Destination "$publish/licenses/$name"
    }
    foreach ($name in 'README_ZH.md','README_EN.md','THIRD_PARTY_NOTICES.md','ASSET_LICENSE.md') {
        Copy-Item -LiteralPath $name -Destination "$publish/$name"
        $expected[$name] = @{ Source='Lilier Audio documentation'; SHA256=Get-Digest $name }
    }
    foreach ($file in Get-ChildItem -LiteralPath $publish -Force -Recurse) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Reparse point in publish tree.' }
        if ($file.PSIsContainer) { continue }
        $name = [IO.Path]::GetRelativePath($publish,$file.FullName).Replace('\','/')
        if ($expected.Keys -cnotcontains $name) { throw 'Unreviewed file in publish tree.' }
        if ((Get-Digest $file.FullName) -ne $expected[$name].SHA256) { throw "Origin mismatch for $name" }
        $expected[$name].Bytes = $file.Length
        if ($ownFiles.ContainsKey($name) -or $name.EndsWith('.md') -or $name.StartsWith('licenses/')) {
            $bytes = [IO.File]::ReadAllBytes($file.FullName)
            Assert-PrivateDataAbsent ([Text.Encoding]::UTF8.GetString($bytes)) $name
            Assert-PrivateDataAbsent ([Text.Encoding]::Unicode.GetString($bytes)) $name
            Assert-PrivateDataAbsent ([Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1)) $name
        }
    }
    $rows = foreach ($name in $expected.Keys | Sort-Object) {
        $item = $expected[$name]
        if (!$item.Bytes) { throw "Missing or empty file $name" }
        [pscustomobject]@{ Path=$name; Bytes=$item.Bytes; SHA256=$item.SHA256; Source=$item.Source }
    }
    $rows | Export-Csv -LiteralPath "$output/FILES.csv" -NoTypeInformation
    [IO.Compression.ZipFile]::CreateFromDirectory($publish, "$output/$archiveName")
    Assert-Archive "$output/$archiveName" $expected
    New-ComponentInventory (Get-Digest "$output/$archiveName") | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$output/SBOM.cdx.json"
    $runtimeBytes = ($rows | Where-Object Source -Like 'Microsoft.*.Runtime.*' | Measure-Object Bytes -Sum).Sum
    @(
        "Lilier Audio $version Windows x64 portable build audit"
        "UTC: $([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))"
        "SDK $sdk / NuGet $nuget / Framework $runtime / win-x64"
        "PackageReference count (direct and transitive, including tests): 0"
        foreach ($name in $brandPins.Keys -like '*.png') { "Verified source and embedded brand/$name SHA256: $($brandPins[$name])" }
        "Native codec source components: 2 (libogg 1.3.6, libvorbis 1.3.7, BSD-3-Clause). Vendor manifest SHA256: $vendorPin"
        "Static release CRT: MSVC $($nativeBuild.Toolset), cl $($nativeBuild.Compiler), Windows SDK $($nativeBuild.WindowsSDK) /MT"
        "$nativeName bytes: $($expected[$nativeName].Bytes) / SHA256: $($nativeBuild.SHA256) / imports: $($nativeBuild.Imports)"
        'Native CVE review is separate from NuGet. CVE-2026-137078 and CVE-2026-137079 concern vorbisfile.c, excluded from this build.'
        "Runtime bytes (excluding patched apphost): $runtimeBytes"
        "ZIP entries: $($rows.Count) / expanded bytes: $(($rows | Measure-Object Bytes -Sum).Sum)"
        "ZIP bytes: $((Get-Item -LiteralPath "$output/$archiveName").Length)"
        $history
        $advisories
        'Verified pack hashes, apphost reproduction, all license hashes, ZIP names, lengths and SHA256.'
    ) | Set-Content -LiteralPath "$output/AUDIT.txt"
    $sums = foreach ($file in Get-ChildItem -File -LiteralPath $output | Sort-Object Name) {
        "$(Get-Digest $file.FullName)  $($file.Name)"
    }
    $sums | Set-Content -LiteralPath "$output/SHA256SUMS.txt"
    $dist = Join-Path $projectDir 'dist'
    [IO.Directory]::CreateDirectory($dist) | Out-Null
    if ((Get-Item -LiteralPath $dist).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Invalid dist directory.' }
    # Keep unrelated files untouched. Commit the sums last.
    foreach ($name in $archiveName,'SBOM.cdx.json','FILES.csv','AUDIT.txt','SHA256SUMS.txt') {
        [IO.File]::Move("$output/$name","$dist/$name",$true)
    }
    Assert-Archive "$dist/$archiveName" $expected
    Get-Content -LiteralPath "$dist/AUDIT.txt","$dist/SHA256SUMS.txt"
} finally {
    Pop-Location
}
