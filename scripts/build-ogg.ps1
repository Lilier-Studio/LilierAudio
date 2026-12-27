#Requires -Version 7.4
# Build a local x64 DLL from the pinned Xiph sources. No network or installer.
[CmdletBinding()]
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
$vendor = Join-Path $root 'native/vendor'
$work = Join-Path $root '.work/ogg-native'
$manifest = Join-Path $root 'native/vendor.sha256'
$library = 'LilierAudio.Ogg.dll'
$target = Join-Path $work $library
$stamp = Join-Path $work 'build.json'
$bridge = Join-Path $root 'native/ogg_bridge.c'
$pin = '68084F70AE3FF26A0C83DA1CB4FDDB815B79F4E55B2B8356BF4E6DC7AE164A63'
if ((Get-FileHash -LiteralPath $manifest).Hash -ne $pin) { throw 'Unexpected Xiph source lock.' }

$units = foreach ($line in Get-Content -LiteralPath $manifest) {
    $sum, $path = $line -split '  ', 2
    $inputFile = Join-Path $vendor $path
    if ($path -match 'vorbisfile' -or (Get-FileHash -LiteralPath $inputFile).Hash -ne $sum) {
        throw "Unverified Ogg source file: $path"
    }
    if ($path.EndsWith('.c')) { $inputFile }
}
if ($units.Count -ne 23 -or @(Get-ChildItem -LiteralPath $vendor -File -Force -Recurse).Count -ne 72) {
    throw 'Unexpected files in the Xiph source tree.'
}
foreach ($dir in 'libogg-1.3.6','libvorbis-1.3.7') {
    if ((Get-FileHash "$vendor/$dir/COPYING").Hash -ne (Get-FileHash "$root/licenses/$dir-COPYING.txt").Hash) {
        throw "Unexpected $dir license text."
    }
}

$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio/Installer/vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Build requires Visual Studio 2022 C++ x64 build tools.' }
$vs = & $vswhere -latest -products '*' -version '[17.0,18.0)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'MSVC v143 x64 tools could not be located.' }
$tools = Get-ChildItem "$vs/VC/Tools/MSVC" -Directory -Filter '14.44.*' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$tools) { throw 'Build requires MSVC v143 14.44.' }
$bin = Join-Path $tools.FullName 'bin/Hostx64/x64'
$kit = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits/10'
$sdk = '10.0.26100.0'
if (!(Test-Path "$kit/Lib/$sdk/um/x64/kernel32.lib")) { throw "Build requires Windows SDK $sdk." }
$version = (Get-Item "$bin/cl.exe").VersionInfo.FileVersion
$key = @($pin, $tools.Name, $version, $sdk, (Get-FileHash $bridge).Hash, (Get-FileHash $PSCommandPath).Hash) -join ':'
[IO.Directory]::CreateDirectory($work) | Out-Null
if ((Get-Item -LiteralPath $work).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Invalid build directory.' }
if (!$Force -and (Test-Path -LiteralPath $stamp) -and (Test-Path -LiteralPath $target)) {
    $old = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json
    if ($old.Key -eq $key -and $old.SHA256 -eq (Get-FileHash -LiteralPath $target).Hash) { return }
}

# Keep the compiler's headers, input libraries and output directory independent of developer shell state.
$dir = Join-Path $work ([guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($dir) | Out-Null
$saved = @{}
foreach ($name in 'CL','_CL_','LINK','_LINK_','LIB','INCLUDE','PATH') {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}
Push-Location $dir
try {
    $env:CL = $env:_CL_ = $env:LINK = $env:_LINK_ = $null
    $env:PATH = "$bin;$env:SystemRoot\System32;$env:SystemRoot"
    $env:INCLUDE = "$($tools.FullName)\include;$kit\Include\$sdk\ucrt;$kit\Include\$sdk\shared;$kit\Include\$sdk\um"
    $env:LIB = "$($tools.FullName)\lib\x64;$kit\Lib\$sdk\ucrt\x64;$kit\Lib\$sdk\um\x64"
    $options = @('/nologo','/std:c17','/utf-8','/O2','/GS','/guard:cf','/MT','/WX',
        '/D_CRT_SECURE_NO_WARNINGS','/D_CRT_NONSTDC_NO_DEPRECATE','/D_USE_MATH_DEFINES',
        "/I$vendor/libogg-1.3.6/include","/I$vendor/libvorbis-1.3.7/include","/I$vendor/libvorbis-1.3.7/lib")
    # Unmodified Xiph C routines and tables use implicit numeric conversions.
    # Limit the two MSVC narrowing diagnostics to our own adapter. All other
    # enabled warnings, including all /W4 diagnostics on the adapter, are fatal.
    & "$bin/cl.exe" @options /W2 /wd4244 /wd4305 /c @units
    $objects = @($units | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) + '.obj' })
    & "$bin/cl.exe" @options /W4 /LD $bridge @objects /link /Brepro /INCREMENTAL:NO /OPT:REF /OPT:ICF /GUARD:CF /DYNAMICBASE /NXCOMPAT /MACHINE:X64 "/OUT:$library"
    $imports = & "$bin/dumpbin.exe" /nologo /dependents $library
    $dlls = @($imports | ForEach-Object { if ($_ -match '^\s+(\S+\.dll)\s*$') { $Matches[1] } })
    if ($dlls.Count -ne 1 -or $dlls[0] -ne 'kernel32.dll') { throw "Unexpected native imports: $dlls" }
    $exports = & "$bin/dumpbin.exe" /nologo /exports $library
    foreach ($entry in 'la_reader_open','la_reader_close','la_read','la_writer_open','la_writer_close','la_write') {
        if (!($exports -match "\s$entry\s*$")) { throw "Missing export $entry" }
    }
    $output = Join-Path $dir $library
    $info = [ordered]@{
        Toolset = $tools.Name
        Compiler = $version
        WindowsSDK = $sdk
        SHA256 = (Get-FileHash $output).Hash
        Imports = $dlls
        Key = $key
    }
    $info | ConvertTo-Json | Set-Content "$dir/build.json" -Encoding utf8NoBOM
    [IO.File]::Move($output, $target, $true)
    [IO.File]::Move("$dir/build.json", $stamp, $true)
    Write-Host "Verified $library (MSVC $version, $dlls)"
} finally {
    Pop-Location
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
}
