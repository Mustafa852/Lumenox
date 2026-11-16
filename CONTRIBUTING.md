# Contributing

Thanks for helping improve Lumenox. The project is at its architectural starting point; hardware and Windows-change modules are being added incrementally.

## Before opening an issue

- Search existing issues and discussions first.
- Include Windows version, device/monitor model, reproduction steps, and relevant logs. Remove personal information from logs.
- For hardware features, state the exact model and whether the feature works through the vendor controls.

## Pull requests

1. Create a focused branch from `main`.
2. Keep UI code in `ControlCenter.App`, platform-independent contracts and models in `ControlCenter.Core`, and Windows/hardware integrations in `ControlCenter.Infrastructure`.
3. Do not add a system-changing action without a preview, a backup created before the change, an explicit user action, and a restore path.
4. Never silently disable Windows services, change startup entries, or assume that a monitor supports a DDC/CI feature.
5. Document hardware, Windows-version, privilege, and package-license constraints.
6. Describe the change and include screenshots for visible UI changes.

## Code conventions

- Use nullable reference types, async APIs for I/O, cancellation tokens for long-running work, and structured logging.
- Keep the application usable as a standard user. Request elevation only for a specific operation that requires it.
- Treat sensor values and monitor capabilities as optional; unsupported readings should not crash the app.
- Do not commit personal backups, logs, machine identifiers, or local settings.

## License

By contributing, you agree that your contributions are provided under the repository's MIT License. Third-party packages keep their own licenses; see the package notices in the README.
