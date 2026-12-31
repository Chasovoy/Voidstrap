# Security Policy for the Chasovoy Voidstrap fork

This repository is an independent, unofficial fork of [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap). This policy covers vulnerabilities in fork-specific code, packaging, and configuration. It does not replace the upstream project's security process for vulnerabilities that affect unmodified upstream code.

## Supported code

The actively maintained target is the `main` branch. When this fork publishes stable releases, the latest fork release will be the recommended version for users. Older fork builds may not receive security fixes.

The fork's current extended release workflow packages Windows x64. Other platforms may be present in the inherited source tree, but this fork does not currently claim to publish or support a separate release for each platform.

## How to report a vulnerability

**Do not disclose security problems in public issues, pull requests, discussions, or chat.**

Use GitHub's private vulnerability reporting from the [Security tab](https://github.com/Chasovoy/Voidstrap/security). If the private reporting option is unavailable, contact the repository owner through their [GitHub profile](https://github.com/Chasovoy) and ask for a private reporting channel without posting technical details publicly.

Include, where possible:
- the affected fork commit or release and platform;
- the affected component (for example, Control Center, CLI, release workflow, or inherited component);
- the security impact and realistic attacker capabilities;
- minimal reproduction steps or a proof of concept;
- any known mitigations.

Do not include real credentials, tokens, private server links, or personal data in the report.

## What happens next

The maintainer will review the report, ask for additional details if needed, and work on a fix or mitigation when the issue is confirmed. Keep vulnerability details private until a fix or coordinated disclosure is agreed.

If the issue is in unmodified upstream Voidstrap or one of its dependencies, it may also need to be reported privately to the relevant upstream maintainer. Do not send private reports to a public issue tracker.

## Scope

In scope:
- fork-specific Control Center and Safe Fixes logic;
- fork-specific CLI commands and settings mutation;
- the Windows extended release workflow and published fork assets;
- security regressions caused by the fork's integration with inherited components.

Out of scope for this repository's direct remediation:
- vulnerabilities in Roblox itself (report them through [Roblox security](https://hackerone.com/roblox));
- vulnerabilities wholly within an upstream component that are not introduced or worsened by this fork (report them to the relevant upstream maintainer);
- general support requests and non-security bugs (use [this repository's issue tracker](https://github.com/Chasovoy/Voidstrap/issues)).

When in doubt, report the concern privately and identify the affected component.