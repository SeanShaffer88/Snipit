# Snipit Architecture

Snipit is a self-contained Windows screen-capture tool: two projects, no third-party
packages, no network access. This document describes the module map, the boundaries
between modules, and the trade-offs where a strict reading of the rules was relaxed.

## Module map

| Module | Project | Responsibility |
|---|---|---|
| `Snipit.Core` | `src/Snipit.Core` (plain `net10.0`) | All headless logic: geometry, plans, state machines, parsers, naming, policy, encoders' planning, the command catalog, the diagnostic channel and the failure model. No WPF, no WinForms, no OS calls \u2014 every file is testable on any OS with `dotnet run --project tests/Snipit.SelfTest`. |
| `Snipit.App` | `src/Snipit.App` (`net10.0-windows…`) | Presentation and OS integration: WPF windows, the WinForms tray icon, capture/record engines, and `Native/` (the only unsafe/P-Invoke code). |
| `Snipit.SelfTest` | `tests/Snipit.SelfTest` | Dependency-free headless tests over `Snipit.Core`, run by CI. |
| `Test-Cli.ps1` | `tests/` | Smoke-checks the CLI entry point (`Snipit.App --fullscreen` etc.). |

## Boundaries

- **Core never references App.** UI types, `System.Drawing`, WPF and WinForms appear only
  in `Snipit.App`. Core types are records, static plan/policy classes, and small state
  machines \u2014 deterministic and synchronous unless a plan explicitly models time.
- **The editor's data model lives in Core, its pixels in App.** `EditShape`
  (the annotation record) and `EditEffects` (blur/mosaic over BGRA buffers) are headless
  Core types; `EditSession`, `AnnotationRenderer` and `AnnotationCanvas` in App own the
  WPF bitmap, the undo mementos and the one rendering path shared by the live canvas and
  the flattened save/copy output.
- **FFI lives in `src/Snipit.App/Native/` only.** Every P/Invoke (`NativeMethods.cs`),
  the WGC/GDI interop, the UIA worker and the hotkey registration sit there or in the
  engines that call them. Higher-level code sees idiomatic C# results, never pointers.
- **UI never mutates disk, OS or settings state directly.** Windows render from immutable
  snapshots (`Preferences` copies via `Sanitize()`, `MonitorInfo[]`, `CaptureResult`) and
  report intent back through callbacks (`SavePrefs`, `Notify`, dispatch delegates) owned
  by `AppHost`, which is the single owner of the process-wide state (tray, hotkeys,
  prefs, recorder, scheduler).
- **Command routing is centralized.** Every tray item, launcher tile and the Print Screen
  hotkey resolves to an id in `Snipit.Core.CommandIds`; `AppHost.RegisterCommands` binds
  each id to a handler in `CommandHost`; `CommandHost.Run(id)` is the single execution
  choke point. The UI never calls a capability directly \u2014 it runs a command.

## Commands

- `CommandRegistry` (Core) is the catalog: unique ids, categories, insertion order,
  lookup. It never executes anything, so it can be asserted headlessly.
- `CommandHost` (App) owns bindings: sync `Action` handlers and async `Func<Task>`
  handlers, optional enablement/check-state/title providers for menu rendering.
- `Run` isolates failures: a throwing handler is caught, logged, published to the
  diagnostic channel and surfaced as one contained notification; an async handler that
  fails later is observed with `ContinueWith(OnlyOnFaulted)` on the task as it was
  started (UI-affine handlers keep their thread \u2014 no `Task.Run`).

## Diagnostics and state snapshots

- `Log` (App) keeps the human-readable daily file and never throws.
- Every log line is also published as a structured `DiagEvent`
  (`Diagnostics.Channel`, Core): level, module, stable code, message. The channel keeps
  a bounded in-memory tail (`Snapshot()`) and delivers to live subscribers; a throwing
  observer is contained and can never break the publisher.
- `AppStateMachine` keeps a transition history (`RecentTransitions`, `Describe`), so a
  stuck or crashed session can be reconstructed from data, not prose. Failures report as
  `Failure(module, code, message, detail, hint)` \u2014 typed, actionable, and uniform across
  modules. Nothing panics or swallows: every catch either recovers with feedback or logs
  a failure.

## Isolation

- Capture, recording, OCR and export engines are separate classes behind narrow
  interfaces (`IRecording`); the watchdogs in `LimitWatcher` bound long operations.
- Long-running loops (interval capture) watch a cancellation token, skip ticks that
  would fight an interactive capture, and stop after repeated failures with a notice.
- UI callbacks are marshalled through the WPF dispatcher; background failures surface
  via `Program.UiErrorReported` instead of crashing the process.

## Dependencies, offline, portability

- Zero NuGet packages. Encoding (PNG/JPEG/GIF/APNG/PDF), OCR, resampling and mixing are
  custom implementations in Core/App. The one external binary is FFmpeg, bundled for
  export and invoked locally; it is never required for capture.
- No telemetry, no HTTP clients, no update pings: a search of the codebase finds no
  network API usage. All data stays in the user-chosen output folder and the local log
  folder.
- **Publishing: single-file, self-contained, no native AOT.** The app ships as one
  `Snipit.exe` (`--self-contained -p:PublishSingleFile=true`), which the installer packs
  as-is. Native AOT (`PublishAot`) is *not* enabled: WPF is not AOT-compatible, and
  enabling it fails at publish rather than at runtime. Trimming is likewise left off
  because WPF's XAML/BAML loading is reflection-based and not trim-safe; the supported
  size path is compression plus the single-file bundle. CI has a separate `publish` job
  that builds the self-contained single file, records its size as a notice on the run and
  fails past 260 MB, so a packaging regression (a stray dependency, a duplicated runtime)
  is caught on the PR instead of at release time. Single-file publishes are ~40% larger
  than the equivalent folder publish, hence the ceiling. Trim analysis
  (`-p:EnableTrimAnalyzer=true`) is *not* enabled either: without trim it only produces
  noise about XAML. If trimming is ever attempted, that analyzer is the first step.
- **JSON is source-generated** (`PrefsJson` in `Preferences.cs`): the settings file, its
  deep copy and the `--list-monitors` document are all mapped by a
  `JsonSerializerContext` instead of reflection. This keeps the written format unchanged
  while removing the reflection dependency that AOT/trim would break first; the shapes
  for the CLI document are typed (`MonitorListDocument`) so nothing serialises an
  anonymous object.

## Trade-offs (where strictness would hurt)

- **No DI container.** Composition is manual in `AppHost`'s constructor. With two
  projects and one composition root, a container would add indirection without adding
  testability — Core types are already constructed headlessly in the self-tests. The
  charter also rules out `Microsoft.Extensions.DependencyInjection`, so "extract an
  interface" is applied where it earns something (`IRecording`, `IEngineOps`) rather than
  mechanically for every class.
- **WinForms tray + WPF windows coexist.** A pure-WPF tray (custom `HwndSource` and
  shell APIs) would replace a small, battle-tested WinForms surface with more FFI. The
  tray is themable (`TrayMenuTheme` renders it with the capture-toolbar palette), so the
  visual requirement is met without the rewrite.
- **Mode-bar picker keys are session-internal events**, not registry commands: they are
  transitions of the picker state machine, consumed by the overlay that owns it; routing
  them through the global registry would couple the overlay's internals to `AppHost`.
- **`EditorWindow.Save` still calls `Exporter.Save` directly** rather than running a
  command: the editor is itself a UI surface with its own undo/redo pipeline, and the
  call is a pure function over an in-memory bitmap. Converting it would add a round trip
  without moving state ownership (AppHost still owns prefs; the editor reports back via
  callbacks).
- **`Log` remains string-based** at the call sites for ergonomics; the typed structure
  (`DiagEvent`/`Failure`) is applied where failures cross module boundaries — the
  command host, engines and the diagnostic channel — rather than forcing every one-line
  debug message through a record constructor.
- **The annotation layer is drawn, not blitted.** Annotations are objects rendered by WPF
  into a retained element: a move invalidates that one element, and the capture bitmap
  underneath is never re-uploaded. Composing into a `WriteableBitmap` on every pointer
  move would upload megabytes per frame and would force Save/Copy/PDF to flatten from
  pixels instead of vectors. `EditSession.Compose` stays vector-in, pixels-out, once per
  save, on a worker thread.
- **The undo budget is charged in bytes, not steps.** Steps said nothing about memory: a
  whole-image effect costs a frame, an annotation edit costs a few hundred bytes, so a
  step cap either kept too much or discarded cheap edits. The history charges what each
  snapshot really holds, counts a shared base snapshot once, and drops the oldest entries
  past 512 MB (the newest is always kept).
