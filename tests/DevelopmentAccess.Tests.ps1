$ErrorActionPreference = 'Stop'
$directory = Join-Path ([IO.Path]::GetTempPath()) "banksphere-access-$([guid]::NewGuid().ToString('N'))"
$scripts = Join-Path $directory 'scripts'
$null = [IO.Directory]::CreateDirectory($scripts)
$script = Join-Path $scripts 'Grant-DevelopmentAccess.ps1'
[IO.File]::Copy((Join-Path $PSScriptRoot '../scripts/Grant-DevelopmentAccess.ps1'), $script)
$file = Join-Path $directory '.local/development-access.json'
$fixtures = @{
    'operator@example.test' = @{ Id = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'; Applied = 0 }
    'reviewer@example.test' = @{ Id = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb'; Applied = 0 }
}
$customer = 'cccccccc-cccc-cccc-cccc-cccccccccccc'
$case = 'dddddddd-dddd-dddd-dddd-dddddddddddd'
$wrongParentCase = 'ffffffff-ffff-ffff-ffff-ffffffffffff'
$old = @{}
$environment = @{
    DOTNET_ENVIRONMENT = 'Production'; ASPNETCORE_ENVIRONMENT = 'Production'
    DevelopmentAccess__Enabled = 'true'; BANKSPHERE_DEVELOPMENT_SQL = 'Server=localhost;Integrated Security=true'
    Authentication__Mode = 'BankSphere'
}

function dotnet {
    $global:LASTEXITCODE = 0
    if ($args[-1] -eq '--development-access-identity') {
        $fixture = $fixtures[$env:DevelopmentAccess__Email]
        if ($env:DevelopmentAccess__ApplyRoles -eq 'true') { $fixture.Applied++ }
        $roleResult = @{ subject = $fixture.Id; roles = @('banking-reader'); missing = @() }
        if (-not $fixture.Applied) { $roleResult.missing = @('banking-reader') }
        "DEVELOPMENT_ACCESS_RESULT $($roleResult | ConvertTo-Json -Compress)"
    } elseif ($args[2] -match 'FraudInvestigation') {
        'DEVELOPMENT_ACCESS_RESULT [{"Id":"' + $case + '","TransactionId":"' + $customer + '","CustomerId":"' + $customer +
            '","AccountId":"' + $customer + '"},{"Id":"' + $wrongParentCase + '","TransactionId":"' + $customer +
            '","CustomerId":"' + $customer + '","AccountId":"' + $wrongParentCase + '"}]'
    } elseif ($args[2] -match 'Transactions') {
        'DEVELOPMENT_ACCESS_RESULT [{"Id":"' + $customer + '","CustomerId":"' + $customer + '","AccountId":"' + $customer +
            '"},{"Id":"eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee","CustomerId":"' + $customer + '","AccountId":"' + $customer + '"}]'
    } else {
        'DEVELOPMENT_ACCESS_RESULT [{"Id":"' + $customer + '"}]'
    }
}

function Assert($condition, [string] $message) {
    if (-not $condition) { throw $message }
}

function ExpectFailure([scriptblock] $action, [string] $pattern) {
    try { & $action; throw 'Expected an error.' }
    catch { Assert ($_.Exception.Message -like $pattern) "Unexpected error. $($_.Exception.Message)" }
}

$operator = @{ Email = 'operator@example.test'; Persona = 'BankingOperator' }
$reviewer = @{ Email = 'reviewer@example.test'; Persona = 'FraudReviewer' }
try {
    foreach ($key in $environment.Keys) {
        $old[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, $environment[$key])
    }
    ExpectFailure { & $script @operator } '*Development*'
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:Authentication__Mode = 'Entra'
    ExpectFailure { & $script @operator } '*BankSphere*'
    $env:Authentication__Mode = 'BankSphere'
    ExpectFailure { & $script @operator -Read @{ Customers = '*' } } '*exact*GUID*'
    ExpectFailure { & $script @operator -Read @{ Customers = 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee' } } '*not verified*'
    ExpectFailure { & $script @reviewer -Read @{ FraudCases = $wrongParentCase } } '*not verified*'
    $listedCases = (& $script @reviewer -List | Where-Object Resource -eq 'FraudCases').Records
    Assert (@($listedCases).Count -eq 1 -and $listedCases.Id -eq $case) 'Fraud catalog did not verify the actual transaction parents.'
    ExpectFailure { & $script @reviewer -ApproveCase $case } '*requires an exact*'
    $null = & $script @operator -Read @{ Customers = $customer } -DryRun
    $null = & $script @operator -Read @{ Customers = $customer } -WhatIf
    Assert (-not (Test-Path -LiteralPath $file)) 'Dry run created the grant file.'
    $null = & $script @operator -Read @{ Customers = $customer }
    $initial = [IO.File]::ReadAllText($file)
    $null = & $script @operator -Read @{ Customers = $customer }
    Assert ($initial -ceq [IO.File]::ReadAllText($file)) 'Repeated provisioning changed the file.'
    Assert ($fixtures[$operator.Email].Applied -eq 1) 'Repeated provisioning applied roles again.'
    $null = & $script @operator -Write @{ Customers = $customer }
    $null = & $script @reviewer -Read @{ FraudCases = $case } -ApproveCase $case
    ExpectFailure { & $script @reviewer -Write @{ FraudCases = $case } } '*separate development subjects*'
    $null = & $script @operator -Read @{ Customers = $customer } -Revoke
    $subjects = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).Subjects
    $o = $subjects.($fixtures[$operator.Email].Id)
    $r = $subjects.($fixtures[$reviewer.Email].Id)
    Assert (-not $o.Read.Customers -and $o.Write.Customers -contains $customer) 'Revocation mixed read and write scopes.'
    Assert ($r.Read.FraudCases -contains $case -and $r.Approvals -contains $case) 'Cross-user isolation failed.'
    Assert (-not $r.Read.Transactions) 'A case grant implicitly granted access to its parent transaction.'
    $null = & $script @reviewer -Read @{ FraudCases = $case } -Revoke
    $r = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).Subjects.($fixtures[$reviewer.Email].Id)
    Assert (-not $r.Approvals) 'Revoking the case read grant retained its approval grant.'
    $null = & $script @operator -Revoke -All
    $subjects = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).Subjects
    Assert (-not $subjects.($fixtures[$operator.Email].Id)) 'Full revocation retained the subject.'
    Write-Output 'Development grant script tests passed.'
} finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key, $old[$key]) }
    foreach ($path in @($file, "$file.lock", $script)) {
        if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    }
    foreach ($path in @((Join-Path $directory '.local'), $scripts, $directory)) {
        if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
    }
}
