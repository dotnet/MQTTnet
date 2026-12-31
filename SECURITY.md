# Security Policy

## Supported Versions

The following versions of MQTTnet receive security updates:

| Version | Supported | Notes |
| :--- | :--- | :--- |
| `5.x` | Yes | Active development and security fixes (`.NET 8` / `.NET 10`) |
| `4.x` | Security fixes only | Critical security backports only |
| `< 4.0` | No | End of life — please upgrade |

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues, pull requests, or discussions.

Instead, report vulnerabilities privately via
[GitHub Security Advisories](https://github.com/dotnet/MQTTnet/security/advisories/new).

Please include as much of the following information as possible to help reproduce and assess the issue quickly:

- Affected package(s) and version(s) (e.g., `MQTTnet`, `MQTTnet.Server`, `MQTTnet.AspNetCore`)
- Target framework and runtime environment
- Step-by-step reproduction instructions or a minimal proof of concept
- Potential impact and any suggested mitigation

The maintainers will review your report and coordinate disclosure with you.
