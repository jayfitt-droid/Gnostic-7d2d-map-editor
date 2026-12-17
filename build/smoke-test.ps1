<#
.SYNOPSIS
    Starts the editor and fails if it does not come up cleanly (#219).

.DESCRIPTION
    Run after a Release build. The script starts Gnostic.exe, waits for its main window, then waits a few seconds
    more for the work the window does when it loads. It fails if:
      - the process exits,
      - no main window comes up in time,
      - the main window's title does not start with "Gnostic",
      - the process shows more than one visible top-level window (for example an error dialog),
      - crash.log (%APPDATA%\7D2DMapEditor\crash.log) changed while the editor ran.
    The editor is always stopped by its process ID at the end. It is not closed normally, so it saves no settings.

.PARAMETER ExePath
    The editor to start. The default is the Release build in this checkout.

.PARAMETER WaitSeconds
    How long to wait for the main window. The wait ends as soon as the window comes up. On a local PC it comes up in
    about 1 s, but a slow CI runner can take 10 s or more (#676).

.PARAMETER SettleSeconds
    How long to wait after the main window comes up, for the work done when it loads.

.EXAMPLE
    dotnet build src/MapEditor.App -c Release
    pwsh build/smoke-test.ps1
#>
param(
    [string]$ExePath = (Join-Path $PSScriptRoot '..\src\MapEditor.App\bin\Release\net10.0-windows\Gnostic.exe'),
    [int]$WaitSeconds = 30,
    [int]$SettleSeconds = 5
)

$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class SmokeTestWindows
{
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

    /// <summary>The titles of the visible top-level windows of one process.</summary>
    public static string[] VisibleTitles(int processId)
    {
        var titles = new List<string>();
        EnumWindows((window, data) =>
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner == (uint)processId && IsWindowVisible(window))
            {
                var text = new StringBuilder(512);
                GetWindowText(window, text, text.Capacity);
                titles.Add(text.ToString());
            }
            return true;
        }, IntPtr.Zero);
        return titles.ToArray();
    }
}
'@

function Get-CrashLogLength([string]$Path) {
    if (Test-Path -LiteralPath $Path) { return (Get-Item -LiteralPath $Path).Length }
    return 0
}

$exe = [System.IO.Path]::GetFullPath($ExePath)
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Host "FAIL: the editor was not found at $exe. Build it first: dotnet build src/MapEditor.App -c Release"
    exit 1
}

$crashLog = Join-Path ([Environment]::GetFolderPath('ApplicationData')) '7D2DMapEditor\crash.log'
$logLengthBefore = Get-CrashLogLength $crashLog

$failure = $null
$process = $null
try {
    Write-Host "Starting $exe"
    $process = Start-Process -FilePath $exe -ArgumentList '--smoke-test' -WorkingDirectory (Split-Path $exe) -PassThru

    $started = Get-Date
    $deadline = $started.AddSeconds($WaitSeconds)
    while ($true) {
        $process.Refresh()
        if ($process.HasExited -or $process.MainWindowHandle -ne [IntPtr]::Zero -or (Get-Date) -ge $deadline) { break }
        Start-Sleep -Milliseconds 250
    }

    if ($process.HasExited) {
        $failure = "the editor exited with code $($process.ExitCode) before its main window came up."
    }
    elseif ($process.MainWindowHandle -eq [IntPtr]::Zero) {
        $failure = "the editor's main window did not come up in $WaitSeconds s."
    }
    else {
        $upSeconds = ((Get-Date) - $started).TotalSeconds.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)
        Write-Host "Main window is up after $upSeconds s. Waiting $SettleSeconds s for the work done when it loads."
        Start-Sleep -Seconds $SettleSeconds
        $process.Refresh()
        if ($process.HasExited) {
            $failure = "the editor exited with code $($process.ExitCode) after its main window came up."
        }
        else {
            $title = $process.MainWindowTitle
            $titles = [SmokeTestWindows]::VisibleTitles($process.Id)
            if (-not $title.StartsWith('Gnostic')) {
                $failure = "the main window's title is '$title', not the editor's ('Gnostic ...')."
            }
            elseif ($titles.Count -gt 1) {
                $failure = "the editor shows $($titles.Count) windows, so a dialog is open: '$($titles -join "', '")'."
            }
            else {
                Write-Host "Window: '$title'"
            }
        }
    }
}
finally {
    if ($null -ne $process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
        $process.WaitForExit(10000) | Out-Null
    }
}

$logLengthAfter = Get-CrashLogLength $crashLog
if ($logLengthAfter -ne $logLengthBefore) {
    # A log over 1 MiB is moved aside before a new entry, so a shorter log also means something was written.
    $start = if ($logLengthAfter -gt $logLengthBefore) { $logLengthBefore } else { 0 }
    $stream = [System.IO.File]::Open($crashLog, 'Open', 'Read', 'ReadWrite')
    try {
        $stream.Seek($start, 'Begin') | Out-Null
        $newText = (New-Object System.IO.StreamReader($stream)).ReadToEnd()
    }
    finally {
        $stream.Dispose()
    }
    Write-Host "crash.log ($crashLog) got new entries while the editor ran:"
    Write-Host $newText
    if ($null -eq $failure) { $failure = 'the editor wrote to crash.log.' }
}

if ($null -ne $failure) {
    Write-Host "FAIL: $failure"
    exit 1
}
Write-Host 'PASS: the editor started cleanly.'
exit 0
