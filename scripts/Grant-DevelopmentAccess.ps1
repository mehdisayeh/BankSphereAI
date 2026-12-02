[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)] [ValidateNotNullOrEmpty()] [string] $Email,
    [Parameter(Mandatory)]
    [ValidateSet('BankingReader', 'BankingOperator', 'FraudInvestigator', 'FraudReviewer',
        'CreditAnalyst', 'ComplianceOfficer', 'TransactionSimulator', 'ReadOnlyWithoutGrants')]
    [string] $Persona,
    [hashtable] $Read = @{},
    [hashtable] $Write = @{},
    [guid[]] $ApproveCase = @(),
    [switch] $List,
    [switch] $Revoke,
    [switch] $All,
    [switch] $DryRun
)

$ErrorActionPreference = 'Stop'
if ($env:DOTNET_ENVIRONMENT -cne 'Development' -or $env:ASPNETCORE_ENVIRONMENT -cne 'Development' -or
    $env:DevelopmentAccess__Enabled -ine 'true' -or
    ($env:Authentication__Mode -and $env:Authentication__Mode -cne 'BankSphere')) {
    throw 'Set both environments to Development and explicitly enable DevelopmentAccess in BankSphere authentication mode.'
}
if ($All -and -not $Revoke) { throw '-All requires -Revoke.' }
if (($List -or $All) -and ($Read.Count -or $Write.Count -or $ApproveCase.Count)) {
    throw '-List and -All take no exact grant selections.'
}
if ($List -and $Revoke) { throw 'Choose either discovery or revocation.' }
if ([string]::IsNullOrWhiteSpace($Email)) { throw 'Select an existing user by email.' }

$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $env:BANKSPHERE_DEVELOPMENT_SQL) { throw 'Set BANKSPHERE_DEVELOPMENT_SQL to the local development SQL connection.' }
$sql = New-Object System.Data.SqlClient.SqlConnectionStringBuilder -ArgumentList $env:BANKSPHERE_DEVELOPMENT_SQL
if (($sql['Data Source'].Split(',')[0] -cnotin @('localhost', '127.0.0.1', '(local)\SQLEXPRESS', '.\SQLEXPRESS')) -or
    $sql['AttachDbFilename'] -or $sql['Failover Partner']) {
    throw 'The development SQL connection must use a supported local listener.'
}

$baseReads = @('Customers', 'Accounts', 'Transactions', 'FraudCases', 'CreditApplications')
$fraudReads = @('Customers', 'Accounts', 'Transactions', 'FraudCases', 'FraudHistories')
$personas = @{
    BankingReader = @{ Read = $baseReads; Write = @() }
    BankingOperator = @{ Read = $baseReads; Write = @('Customers', 'Transactions') }
    FraudInvestigator = @{ Read = @('Customers', 'Accounts', 'Transactions', 'FraudCases'); Write = @('Transactions', 'FraudCases') }
    FraudReviewer = @{ Read = $fraudReads; Write = @('FraudCases') }
    CreditAnalyst = @{ Read = @('Customers', 'CreditApplications'); Write = @() }
    ComplianceOfficer = @{ Read = @('Customers', 'ComplianceCases'); Write = @('Customers') }
    TransactionSimulator = @{ Read = @('Customers', 'Accounts', 'Transactions'); Write = @('Accounts') }
    ReadOnlyWithoutGrants = @{ Read = @(); Write = @() }
}
$Persona = @($personas.Keys | Where-Object { $_ -ieq $Persona })[0]
$services = @{
    Customers = 'Customers'; Accounts = 'Accounts'; Transactions = 'Transactions'
    FraudCases = 'FraudInvestigation'; FraudHistories = 'Transactions'
    CreditApplications = 'CreditAssessment'; ComplianceCases = 'Compliance'
}

function ConvertTo-ExactIds($values) {
    foreach ($value in $values) {
        $id = [guid]::Empty
        if (-not [guid]::TryParseExact([string]$value, 'D', [ref]$id) -or $id -eq [guid]::Empty) {
            throw 'Grants require exact, non-empty GUIDs in standard hyphenated form.'
        }
        $id.ToString('D')
    }
}

function Invoke-DevelopmentTool([string] $service, [string] $command, [bool] $apply = $false) {
    $project = Join-Path $repository "src/Services/$service/BankSphere.$service.Api"
    $sql['Initial Catalog'] = "BankSphere_$service"
    $environment = @{
        ConnectionStrings__Banking = $sql.ToString()
        DevelopmentAccess__Email = $Email
        DevelopmentAccess__Persona = $Persona
        DevelopmentAccess__ApplyRoles = $apply.ToString()
        DevelopmentAccess__Revoke = ([bool]$Revoke).ToString()
    }
    $previous = @{}
    try {
        foreach ($key in $environment.Keys) {
            $previous[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $environment[$key])
        }
        $ErrorActionPreference = 'Continue'
        $output = @(& dotnet run --project $project --no-build --no-launch-profile -- $command 2>&1)
        $exitCode = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        $result = @($output | Where-Object { ([string]$_).StartsWith('DEVELOPMENT_ACCESS_RESULT ') })
        if ($exitCode -ne 0 -or $result.Count -ne 1) {
            throw "$service development tooling failed. Check the development database, selected account roles and Debug build."
        }
        $decoded = ([string]$result[0]).Substring('DEVELOPMENT_ACCESS_RESULT '.Length) | ConvertFrom-Json
        foreach ($record in $decoded) { $record }
    } finally {
        foreach ($key in $previous.Keys) {
            [Environment]::SetEnvironmentVariable($key, $previous[$key])
        }
    }
}

$selected = @{ Read = [ordered]@{}; Write = [ordered]@{} }
foreach ($direction in 'Read', 'Write') {
    $inputGrants = if ($direction -eq 'Read') { $Read } else { $Write }
    foreach ($key in $inputGrants.Keys) {
        $resource = @($personas[$Persona][$direction] | Where-Object { $_ -ieq $key })
        if ($resource.Count -ne 1) { throw "$direction access to $key is outside the selected persona." }
        $ids = @(ConvertTo-ExactIds $inputGrants[$key] | Sort-Object -Unique)
        if (-not $ids.Count) { throw "Provide at least one exact ID for $key." }
        $selected[$direction][$resource[0]] = $ids
    }
}
$approvals = @(ConvertTo-ExactIds $ApproveCase | Sort-Object -Unique)
if ($approvals.Count -and $Persona -ne 'FraudReviewer') { throw 'Explicit AI approval grants require the FraudReviewer persona.' }
if ($Revoke -and -not ($All -or $Read.Count -or $Write.Count -or $approvals.Count)) {
    throw 'Select exact grants to revoke or specify -All.'
}

Push-Location $repository
try {
    $identity = Invoke-DevelopmentTool 'Identity' '--development-access-identity'
    $subject = ([guid]$identity.subject).ToString('D')
    if (-not $Revoke) {
        $catalog = @{}
        $resources = if ($List) { @($personas[$Persona].Read + $personas[$Persona].Write) }
            else { @($selected.Read.Keys) + @($selected.Write.Keys) + @(if ($approvals.Count) { 'FraudCases' }) }
        foreach ($resource in ($resources | Sort-Object -Unique)) {
            $service = $services[$resource]
            if (-not $catalog.ContainsKey($service)) {
                $catalog[$service] = @(Invoke-DevelopmentTool $service '--development-access-catalog')
                if ($resource -eq 'FraudCases') {
                    if (-not $catalog.ContainsKey('Transactions')) {
                        $catalog.Transactions = @(Invoke-DevelopmentTool 'Transactions' '--development-access-catalog')
                    }
                    $anchors = @{}
                    foreach ($transaction in $catalog.Transactions) { $anchors[$transaction.Id] = $transaction }
                    $catalog[$service] = @($catalog[$service] | Where-Object {
                        $anchor = $anchors[[string]$_.TransactionId]
                        $anchor -and $anchor.CustomerId -ceq $_.CustomerId -and $anchor.AccountId -ceq $_.AccountId
                    })
                }
            }
            if ($List) {
                [pscustomobject]@{ Resource = $resource; Records = @($catalog[$service]) }
                continue
            }
            $ids = @($selected.Read[$resource]) + @($selected.Write[$resource])
            if ($resource -eq 'FraudCases') { $ids += $approvals }
            foreach ($id in $ids) {
                if ($id -and $id -cnotin @($catalog[$service].Id)) { throw "$resource ID $id was not verified as a local synthetic record." }
            }
        }
        if ($List) { return }
    }

    $directory = Join-Path $repository '.local'
    $path = Join-Path $directory 'development-access.json'
    $preview = $DryRun -or $WhatIfPreference
    $fileLock = $null
    try {
        if (-not $preview) {
            $null = [IO.Directory]::CreateDirectory($directory)
            $fileLock = [IO.File]::Open("$path.lock", 'OpenOrCreate', 'ReadWrite', 'None')
        }
        $subjects = [ordered]@{}
        if (Test-Path -LiteralPath $path) {
            $existing = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
            foreach ($entry in $existing.Subjects.PSObject.Properties) { $subjects[$entry.Name] = $entry.Value }
        }
        $old = $subjects[$subject]
        if ($old -and $old.Persona -cne $Persona) { throw 'The user is already managed under another persona.' }

        if ($All) {
            $subjects.Remove($subject)
        } elseif (-not $Revoke -or $old) {
            $updated = [ordered]@{ Persona = $Persona; Read = [ordered]@{}; Write = [ordered]@{}; Approvals = @() }
            foreach ($direction in 'Read', 'Write') {
                $previousGrants = $old.$direction
                $change = $selected[$direction]
                $keys = @($previousGrants.PSObject.Properties.Name) + @($change.Keys)
                foreach ($key in ($keys | Sort-Object -Unique)) {
                    if (-not $key) { continue }
                    $current = @($previousGrants.$key | Where-Object { $_ })
                    $ids = if ($Revoke) { @($current | Where-Object { $_ -cnotin $change[$key] }) }
                        else { $current + @($change[$key] | Where-Object { $_ }) }
                    if (@($ids | Where-Object { $_ }).Count) {
                        $updated[$direction][$key] = @($ids | Sort-Object -Unique)
                    }
                }
            }
            $previousApprovals = @($old.Approvals | Where-Object { $_ })
            $caseReads = $updated.Read['FraudCases']
            if (-not $Revoke -and @($approvals | Where-Object { $_ -cnotin $caseReads }).Count) {
                throw 'Each explicit approval requires an exact FraudCases read grant for the same subject.'
            }
            $updated.Approvals = @(
                if ($Revoke) { $previousApprovals | Where-Object { $_ -cnotin $approvals -and $_ -cin $caseReads } }
                else { ($previousApprovals + $approvals) | Sort-Object -Unique }
            )
            if (@($updated.Approvals | Where-Object { $_ -cin $updated.Write['FraudCases'] }).Count) {
                throw 'Use separate development subjects for a case write grant and its AI approval grant.'
            }
            $subjects[$subject] = $updated
        }
        [pscustomobject]@{
            Subject = $subject; Persona = $Persona; Roles = @($identity.roles)
            RolesToAdd = @(if (-not $Revoke) { $identity.missing })
            ProposedGrants = $subjects[$subject]; Preview = $preview
        }
        if ($preview -or -not $PSCmdlet.ShouldProcess($subject, 'Apply development persona and exact grants')) { return }
        if (-not $Revoke -and @($identity.missing).Count) {
            $null = Invoke-DevelopmentTool 'Identity' '--development-access-identity' $true
        }
        $json = [ordered]@{ Subjects = $subjects } | ConvertTo-Json -Depth 10
        if ((Test-Path -LiteralPath $path) -and $json -ceq (Get-Content -LiteralPath $path -Raw)) { return }
        if ($Revoke -and -not $old) { return }
        $temporary = "$path.$([guid]::NewGuid().ToString('N')).tmp"
        try {
            [IO.File]::WriteAllText($temporary, $json, (New-Object Text.UTF8Encoding($false)))
            if (Test-Path -LiteralPath $path) {
                [IO.File]::Replace($temporary, $path, [NullString]::Value)
            } else {
                [IO.File]::Move($temporary, $path)
            }
        } finally {
            if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
        }
        Write-Host 'Restart the opt-in development AppHost to apply the updated resource grants.'
    } finally {
        if ($fileLock) { $fileLock.Dispose() }
    }
} finally {
    Pop-Location
}
