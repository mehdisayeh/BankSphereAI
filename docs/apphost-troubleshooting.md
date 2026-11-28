# AppHost startup resolution - 2026-11-24

This records the earlier SQL Express setup. The current Aspire stack and startup command
are documented in [Local infrastructure](local-infrastructure.md).

The two-minute timeout is resolved on this machine. All eleven configured services were
started and returned HTTP 200 Healthy from `/health/ready`.

## Corrections

The native DCP 0.26.6 bundled with Aspire 13.6.5 failed restricted-file handling on this
elevated Windows 10 environment before creating its kubeconfig. Windows x64 now uses the
official Aspire.Hosting.Orchestration.win-x64 17.0.0 package containing DCP 0.27.3.
Managed Aspire hosting, SDK, and dashboard remain 13.6.5, and all projects remain .NET 9.
The obsolete startup guard was removed. This specific combination was tested live;
other platforms retain the SDK default tooling.

A second failure came from assigning endpoint ports directly to ASPNETCORE_URLS, which
requires URLs. Removing those endpoint environment overrides lets Aspire configure valid
bindings. AppHost now also supplies the existing Development SQL Express connection,
Identity authority, and banking downstream addresses. No database tables were recreated.
No UAC changes, disabled filesystem checks, or TLS-validation bypasses were required.

## Start and verify

From the repository root:

```powershell
.\scripts\Start-LocalStack.ps1
```

This reuses and checks an already-running repository AppHost, or starts one in the current
console. Open http://localhost:15888 using the dashboard sign-in link printed in that console.
Identity runs at https://localhost:7100. Other service ports are dynamic.

In another terminal:

```powershell
.\scripts\Verify-LocalStack.ps1
.\scripts\Stop-LocalStack.ps1 -WhatIf
# When ready to stop:
.\scripts\Stop-LocalStack.ps1
```

Verification checks all eleven readiness endpoints, Identity discovery/public RSA keys,
and anonymous rejection by all six banking APIs. It writes a credential-free snapshot to
`.local/stack-health.json`. Stop targets only this repository's AppHost and waits for DCP cleanup.
Avoid concurrent AppHost launches: the dashboard and Identity ports are fixed.

The full solution build passed with zero warnings/errors and all 79 tests passed, including
authenticated banking access, token validation, refresh rotation, and permission enforcement.
Gateway, AI, MCP, and A2A retain their existing diagnostic implementations. SMTP and production
signing/client credentials still require external configuration; no test credentials were seeded.
