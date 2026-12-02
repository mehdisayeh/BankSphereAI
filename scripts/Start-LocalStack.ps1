[CmdletBinding()]
param([switch] $EnableDevelopmentAccess)

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$existing = Get-CimInstance Win32_Process -Filter "Name='BankSphere.AppHost.exe'" |
    Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith((Join-Path $repository 'orchestration\BankSphere.AppHost\'), [StringComparison]::OrdinalIgnoreCase) }
if ($existing) {
    Write-Output 'BankSphere AppHost is already running. Find the Gateway HTTPS URL under Resources in the Aspire dashboard.'
    return
}
$null = docker info --format '{{.ServerVersion}}'
if ($LASTEXITCODE -ne 0) { throw 'Start a Docker engine using Linux containers before starting BankSphere.' }

Push-Location $repository
$previousDevelopmentAccess = $env:DevelopmentAccess__Enabled
try {
    if ($EnableDevelopmentAccess) { $env:DevelopmentAccess__Enabled = 'true' }
    $project = 'orchestration/BankSphere.AppHost/BankSphere.AppHost.csproj'
    $configured = dotnet user-secrets list --project $project
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the AppHost user secrets.' }
    $newSecrets = @{}
    $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        foreach ($name in 'sql-password', 'rabbitmq-password') {
            $key = "Parameters:$name"
            $environmentKey = "Parameters__$name"
            if ([Environment]::GetEnvironmentVariable($environmentKey) -or
                ($configured | Where-Object { $_.StartsWith("$key = ", [StringComparison]::Ordinal) })) { continue }
            $bytes = New-Object byte[] 32
            $generator.GetBytes($bytes)
            $newSecrets[$key] = 'Aa1!' + ([BitConverter]::ToString($bytes).Replace('-', ''))
        }
    } finally {
        $generator.Dispose()
    }
    if ($newSecrets.Count) {
        $newSecrets | ConvertTo-Json -Compress | dotnet user-secrets set --project $project | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not save AppHost user secrets.' }
    }
    Write-Output 'The Gateway HTTPS URL appears under banksphere-gateway in Aspire Resources after startup.'
    dotnet run --project $project --launch-profile http
    if ($LASTEXITCODE -ne 0) { throw "AppHost exited with code $LASTEXITCODE." }
} finally {
    $env:DevelopmentAccess__Enabled = $previousDevelopmentAccess
    Pop-Location
}
