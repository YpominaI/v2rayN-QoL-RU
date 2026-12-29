# Read-only integration check. Run elevated inside the test VM after a reboot
# or after reconnecting the selected adapter. Never starts the scheduled task.
param(
    [Parameter(Mandatory)][Guid]$AdapterId,
    [ValidateRange(1,600)][int]$TimeoutSeconds = 150,
    [switch]$RequireNextRun
)

$ErrorActionPreference = 'Stop'
$task = 'v2rayN QoL RU - Zapret adapter'
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
$after = if ($RequireNextRun) { Get-Date } else { $boot }
$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
$pattern = '(?i)(?<=\s)--wf-(?:iface=|raw-filter=ifIdx=)([1-9]\d*)(?=\s|$)'

function Get-BoundIndex([string]$Command) {
    $bindings = [regex]::Matches($Command, $pattern)
    if ($bindings.Count -eq 1) { return [int]$bindings[0].Groups[1].Value }
    return 0
}

do {
    $adapter = Get-NetAdapter -Physical | Where-Object { [Guid]$_.InterfaceGuid -eq $AdapterId }
    $service = Get-CimInstance Win32_Service -Filter "Name='zapret'"
    $process = if ($service.ProcessId -gt 0) {
        Get-CimInstance Win32_Process -Filter "ProcessId=$($service.ProcessId)"
    }
    $scheduled = Get-ScheduledTask -TaskPath '\' -TaskName $task
    $info = $scheduled | Get-ScheduledTaskInfo
    $configured = Get-BoundIndex $service.PathName
    $running = Get-BoundIndex $process.CommandLine
    $status = [pscustomobject]@{
        Boot = $boot
        AdapterState = $adapter.Status
        Index = $adapter.ifIndex
        ServiceState = $service.State
        ProcessId = $service.ProcessId
        ConfiguredIndex = $configured
        ProcessIndex = $running
        LastRun = $info.LastRunTime
        Result = $info.LastTaskResult
    }
    if ($adapter.Status -eq 'Up' -and $adapter.ifIndex -gt 0 -and
        $service.State -eq 'Running' -and $process.Name -match '^winws2?\.exe$' -and
        $configured -eq $adapter.ifIndex -and $running -eq $configured -and
        $scheduled.State -eq 'Ready' -and $info.LastRunTime -ge $after -and $info.LastTaskResult -eq 0) {
        $status
        return
    }
    Start-Sleep -Seconds 2
} while ([DateTime]::UtcNow -lt $deadline)

throw "Binding did not converge: $($status | ConvertTo-Json -Compress)"
