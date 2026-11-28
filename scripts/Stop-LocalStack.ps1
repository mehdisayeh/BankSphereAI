[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$hosts = @(Get-CimInstance Win32_Process -Filter "Name='BankSphere.AppHost.exe'" |
    Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith((Join-Path $repository 'orchestration\BankSphere.AppHost\'), [StringComparison]::OrdinalIgnoreCase) })
foreach ($hostProcess in $hosts) {
    if ($PSCmdlet.ShouldProcess("BankSphere AppHost PID $($hostProcess.ProcessId) in $repository", 'Stop local stack')) {
        Stop-Process -Id $hostProcess.ProcessId
        # DCP monitors this PID and cleans up the application's child processes and proxies.
        $monitor = '--monitor\s+' + $hostProcess.ProcessId + '(?:\s|$)'
        $deadline = [DateTimeOffset]::UtcNow.AddSeconds(30)
        do {
            $controllers = @(Get-CimInstance Win32_Process -Filter "Name='dcp.exe'" |
                Where-Object { $_.CommandLine -match $monitor })
            if ($controllers.Count -eq 0) { break }
            if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'DCP cleanup is still in progress; wait before restarting AppHost.' }
            Start-Sleep -Seconds 1
        } while ($true)
        Write-Output "Stopped BankSphere AppHost $($hostProcess.ProcessId) and waited for its DCP cleanup."
    }
}
if ($hosts.Count -eq 0) { Write-Output 'No AppHost from this repository is running.' }
