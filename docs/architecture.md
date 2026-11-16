# Architecture notes

## Dependency direction

```text
App ───────► Core ◄─────── Infrastructure
  └──────────────────────►┘
```

- **App** owns WPF views, resource dictionaries, navigation, and presentation services.
- **Core** owns immutable data models and interfaces. Keep it portable and unaware of the UI and Windows APIs.
- **Infrastructure** owns Windows interop, DDC/CI, DisplayConfig, registry access, backup storage, and LibreHardwareMonitor adapters.

## Module boundaries

- System discovery and recommendations consume read-only inventory providers.
- Monitor discovery and monitor controls are separate operations; capability discovery precedes writes.
- Hardware sampling reports nullable readings because a sensor can be absent, blocked, or unsupported.
- Windows customizations are individual reversible operations. There is no generic “optimize everything” implementation.

## Change transaction

An implementation of `ISystemChangeService` must follow this order:

1. Validate the target and capture the current value.
2. Persist a JSON backup before any write; attempt a restore point when available and permitted.
3. Return a clear preview and wait for explicit confirmation in the UI.
4. Apply one narrowly scoped change and record the resulting backup identifier.
5. Offer restoration from the saved value and report failures without claiming success.

The application should run unelevated by default. Operations requiring elevation should request it only for that specific operation and explain why.

## First implementation order

1. Read-only system and display inventory.
2. Sensor adapter and telemetry view.
3. DDC/CI brightness plus supported display-mode discovery.
4. JSON backup/restore service and a small, reversible settings catalog.
5. Profiles, tray behavior, and scheduling.
