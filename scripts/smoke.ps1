#Requires -Version 7.4
# Interactive Windows smoke test of the packaged executable. No recording, no microphone.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$dist = Join-Path $repo 'dist'
$name = 'LilierAudio-v0.1.0-win-x64-portable.zip'
$hash = Get-FileHash (Join-Path $dist $name) -Algorithm SHA256
if (!(Get-Content (Join-Path $dist 'SHA256SUMS.txt') | Where-Object { $_ -eq "$($hash.Hash)  $name" })) {
    throw 'Unexpected portable archive digest.'
}
$folder = Join-Path $repo ('.work/隔离启动 ' + [Guid]::NewGuid().ToString('N'))
[IO.Compression.ZipFile]::ExtractToDirectory($hash.Path, $folder)
$files = Import-Csv (Join-Path $dist 'FILES.csv')
foreach ($row in $files) {
    $file = Join-Path $folder $row.Path
    if ((Get-FileHash -LiteralPath $file).Hash -ne $row.SHA256) { throw "Wrong extracted hash: $($row.Path)" }
}
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $folder 'LilierAudio.exe'))
$start.WorkingDirectory = $folder
$start.UseShellExecute = $false
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$start.Environment['PATH'] = "$env:WINDIR\System32;$env:WINDIR"
$start.Environment['DOTNET_ROOT'] = Join-Path $folder 'missing'
$start.Environment['DOTNET_ROOT_X64'] = $start.Environment['DOTNET_ROOT']
$start.Environment['DOTNET_MULTILEVEL_LOOKUP'] = '0'
$process = [Diagnostics.Process]::Start($start)
try {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $splash = $null
    $workspace = $null
    while ($clock.ElapsedMilliseconds -lt 20000) {
        $process.Refresh()
        if ($process.HasExited) { throw 'EXE exited during startup.' }
        $title = $process.MainWindowTitle
        if ($title -in 'Lilier Audio · 启动页','Lilier Audio · Splash' -and $null -eq $splash) { $splash = $clock.ElapsedMilliseconds }
        if ($title -eq 'Lilier Audio') { $workspace = $clock.ElapsedMilliseconds; break }
        Start-Sleep -Milliseconds 35
    }
    if ($null -eq $splash -or $null -eq $workspace) { throw 'Missing splash or main window.' }
    Write-Host "Observed splash at $splash ms, workspace at $workspace ms."
    Start-Sleep -Seconds 3
    $process.Refresh()
    if ($process.HasExited) { throw "EXE exited prematurely. Code $($process.ExitCode)" }
    $modules = @($process.Modules)
    foreach ($library in 'coreclr.dll','hostfxr.dll','hostpolicy.dll','PresentationNative_cor3.dll','wpfgfx_cor3.dll','LilierAudio.Ogg.dll') {
        $loaded = @($modules | Where-Object ModuleName -eq $library)
        if (!$loaded -or $loaded[0].FileName -ne (Join-Path $folder $library)) {
            throw "Missing or external runtime: $library"
        }
        Write-Host "App-local module verified: $library"
    }
    if (!$process.Responding) { throw 'Window is not responding.' }
    Write-Host "Verified $($files.Count) file hashes and app-local runtime startup with restricted PATH."
} finally {
    if (!$process.HasExited) {
        if (!$process.CloseMainWindow() -or !$process.WaitForExit(8000)) {
            # No recording was initiated by the test. Never terminate other application instances.
            throw "The smoke-test window did not close. Inspect PID $($process.Id)."
        }
        if ($process.ExitCode -ne 0) { throw "Exit code $($process.ExitCode)" }
    }
    $process.Dispose()
}
Write-Host 'Clean exit. The isolated extraction is retained under .work for inspection.'
