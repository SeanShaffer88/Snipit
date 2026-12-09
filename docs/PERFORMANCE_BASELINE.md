# Performance baseline — Snipit

How the numbers are taken, and where they will live. No number is
invented: a cell holds a value only after a real run of the shipped
build on a real machine produced it.

## Method

Since v0.38.0 the app measures itself at startup. When the tray host is
built, the app writes one line to its log (`run.log`, in the app's log
folder):

```
[launch] startup=<N>ms working-set=<M>MB
```

- `startup` is the time from process start until the tray host is ready.
- `working-set` is the process working set at that moment, in megabytes.

The line format is fixed by `LaunchRecord` in `Snipit.Core` and pinned
by the self-test. CLI runs write no line. A failed measurement logs an
error and never blocks the start.

## Baseline

| Build | Machine | startup | working set | Notes |
|---|---|---|---|---|
| — | — | Not measured | Not measured | No run of the shipped build has been recorded yet. |

## Rules

- Record the build, the machine, and the values exactly as the log shows them.
- Take the value from a normal start, not a first run after install.
- A new row per build; old rows stay.
