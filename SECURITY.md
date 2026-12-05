# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| `1.1.x` | Yes |
| `< 1.1.0` | No (upgrade to `1.1.x`) |

## Privacy & Security Architecture

- **100% Local Execution**: Cyber Launch makes zero telemetry or outbound network requests. All settings, presets, logs, and cached icons are stored locally under `%LOCALAPPDATA%\CyberLaunch\`.
- **Keyboard Hook Scope (`WH_KEYBOARD_LL`)**: When `Win`-key interception is enabled, the low-level hook inspects only key-down/key-up transitions locally in memory to distinguish a single `LWin` tap from `Win+*` system chords. Keystrokes are never logged, stored, or transmitted. Disabling `Win`-key interception in **Studio → Triggers** (or via the tray menu) immediately unhooks `WH_KEYBOARD_LL`.
- **Elevation (`Shift+Click` / `Shift+Enter`)**: Cyber Launch runs unprivileged (`perUser`) by default and only triggers Windows UAC elevation for a launched target when explicitly requested via `Shift+Click` or `Shift+Enter`.

## Reporting a Vulnerability

If you discover a security vulnerability in Cyber Launch, please report it privately rather than opening a public issue:

- Use GitHub Security Advisories: **[Report a vulnerability](https://github.com/msbluesnow/CyberLaunch/security/advisories/new)**

Please include:
- A clear description of the vulnerability and potential impact
- Steps to reproduce or a minimal proof of concept
- Your Windows 11 version and Cyber Launch version

You can expect an acknowledgment within a few days and coordinated disclosure once a fix is ready.
