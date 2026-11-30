param(
    [string] $Kubeconfig,
    [int] $WaitSeconds = 120,
    [string] $ExpectedIssuer
)

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $Kubeconfig) {
    $hostProcess = Get-CimInstance Win32_Process -Filter "Name='BankSphere.AppHost.exe'" |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith((Join-Path $repository 'orchestration\BankSphere.AppHost\'), [StringComparison]::OrdinalIgnoreCase) } |
        Select-Object -First 1
    if (-not $hostProcess) { throw 'Start BankSphere.AppHost before running this check.' }
    $monitor = '--monitor\s+' + $hostProcess.ProcessId + '(?:\s|$)'
    $controller = Get-CimInstance Win32_Process -Filter "Name='dcp.exe'" |
        Where-Object { $_.CommandLine -match $monitor -and $_.CommandLine -match '--kubeconfig' } |
        Select-Object -First 1
    if (-not $controller -or $controller.CommandLine -notmatch '--kubeconfig\s+(?:"([^"]+)"|(\S+))') {
        throw 'DCP has not started its API server yet. Retry after AppHost initialization.'
    }
    $Kubeconfig = if ($Matches[1]) { $Matches[1] } else { $Matches[2] }
}

# Read only the scalar fields needed for this local probe. Never print credentials
# or executable specifications, which can contain inherited environment secrets.
$configuration = Get-Content -LiteralPath $Kubeconfig -Raw
if ($configuration -notmatch '(?m)^\s*server:\s*(\S+)') { throw 'Missing DCP server address.' }
$server = $Matches[1].Trim([char]34).Trim([char]39)
if ($configuration -notmatch '(?m)^\s*token:\s*(\S+)') { throw 'Missing DCP authentication token.' }
$token = $Matches[1].Trim([char]34).Trim([char]39)
$headers = @{ Authorization = "Bearer $token" }
$deadline = [DateTimeOffset]::UtcNow.AddSeconds($WaitSeconds)
$expected = ([xml](Get-Content (Join-Path $repository 'orchestration\BankSphere.AppHost\BankSphere.AppHost.csproj') -Raw)).SelectNodes('//ProjectReference').Count

do {
    $services = (Invoke-RestMethod -Uri "$server/apis/usvc-dev.developer.microsoft.com/v1/services" -Headers $headers -TimeoutSec 10).items |
        Where-Object { $_.metadata.name.StartsWith('banksphere-') }
    $results = @(
        foreach ($service in $services) {
            $name = $service.metadata.name
            $scheme = if ($name -in @('banksphere-identity-api', 'banksphere-gateway')) { 'https' } else { 'http' }
            $url = '{0}://{1}:{2}' -f $scheme, $service.status.effectiveAddress, $service.status.effectivePort
            $status = 0
            $body = $service.status.state
            if ($service.status.state -eq 'Ready') {
                try {
                    $response = Invoke-WebRequest -UseBasicParsing -Uri "$url/health/ready" -TimeoutSec 10
                    $status = [int]$response.StatusCode
                    $body = $response.Content.Trim()
                } catch { $body = $_.Exception.Message }
            }
            [pscustomobject]@{ Service = $name; Url = $url; Status = $status; Body = $body }
        }
    )
    $unhealthy = @($results | Where-Object { $_.Status -ne 200 -or $_.Body -ne 'Healthy' })
    if ($results.Count -eq $expected -and $unhealthy.Count -eq 0) { break }
    if ([DateTimeOffset]::UtcNow -ge $deadline) {
        $results | Format-Table -AutoSize
        throw 'The complete BankSphere stack did not become healthy within the verification deadline.'
    }
    Start-Sleep -Seconds 2
} while ($true)

$identity = ($results | Where-Object Service -eq 'banksphere-identity-api').Url
$discovery = Invoke-RestMethod -Uri "$identity/.well-known/openid-configuration" -TimeoutSec 10
if (-not $ExpectedIssuer) { $ExpectedIssuer = $identity }
if ($discovery.issuer.TrimEnd('/') -ne $ExpectedIssuer.TrimEnd('/') -or -not $discovery.jwks_uri.StartsWith('https://')) {
    throw 'Identity discovery has an unexpected issuer or insecure JWKS URI.'
}
$keys = (Invoke-RestMethod -Uri $discovery.jwks_uri -TimeoutSec 10).keys
if (-not $keys -or @($keys | Where-Object { $_.kty -ne 'RSA' -or $_.PSObject.Properties.Name -contains 'd' }).Count -gt 0) {
    throw 'Expected public RSA keys from Identity discovery.'
}

$identifier = [guid]::NewGuid().ToString()
$protectedRoutes = @{
    'banksphere-customers-api' = "/customers/$identifier/eligibility"
    'banksphere-accounts-api' = "/accounts/$identifier"
    'banksphere-transactions-api' = "/transactions/$identifier"
    'banksphere-fraudinvestigation-api' = "/investigations/$identifier"
    'banksphere-compliance-api' = "/compliance-cases/$identifier"
    'banksphere-creditassessment-api' = "/credit-applications/$identifier/status"
}
foreach ($name in $protectedRoutes.Keys) {
    $url = ($results | Where-Object Service -eq $name).Url + $protectedRoutes[$name]
    $status = 0
    try { $status = [int](Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 10).StatusCode }
    catch { if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode } }
    if ($status -ne 401) { throw "$name failed its anonymous-access check: HTTP $status." }
}

$gateway = ($results | Where-Object Service -eq 'banksphere-gateway').Url
$gatewayDiscovery = Invoke-RestMethod -Uri "$gateway/.well-known/openid-configuration" -TimeoutSec 10
$gatewayAi = Invoke-RestMethod -Uri "$gateway/api/ai" -TimeoutSec 10
if ($gatewayDiscovery.issuer -ne $discovery.issuer -or $gatewayAi.service -ne 'BankSphere AI') {
    throw 'Gateway failed to forward Identity discovery or the AI diagnostic.'
}
foreach ($route in $protectedRoutes.Values) {
    $status = 0
    try { $status = [int](Invoke-WebRequest -UseBasicParsing -Uri ($gateway + $route) -TimeoutSec 10).StatusCode }
    catch { if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode } }
    if ($status -ne 401) { throw "Gateway failed its anonymous-access check: HTTP $status." }
}

$reportDirectory = Join-Path $repository '.local'
[IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
[pscustomobject]@{
    VerifiedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    Services = $results
    Issuer = $discovery.issuer
    AnonymousBankingEndpointsRejected = $protectedRoutes.Count
    GatewayAnonymousBankingEndpointsRejected = $protectedRoutes.Count
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $reportDirectory 'stack-health.json') -Encoding UTF8
$results | Sort-Object Service | Format-Table -AutoSize
Write-Output 'Verified Identity discovery/public RSA keys and HTTP 401 enforcement in all six banking APIs. Verified Gateway forwarding to Identity and AI and Gateway enforcement on all six banking routes.'
