# Performance baseline — Snipit

How the numbers are taken, and where they will live. No number is
invented: a cell holds a value only after a real run of the shipped
build on a real machine produced it.

## Method

Since v0.38.0 the app measures itself at startup. When the tray host is
built, the app writes one line to its daily log (`run-yyyyMMdd.log`, in
the app's log folder):

```
[launch] startup=<N>ms working-set=<M>MB
```

- `startup` is the time from process start until the tray host is ready.
- `working-set` is the process working set at that moment, in megabytes.

The line format is fixed by `LaunchRecord` in `Snipit.Core` and pinned
by the self-test. CLI runs write no line. A failed measurement logs an
error and never blocks the start.

CI takes two kinds of row from the single-file publish build
(`tests/Test-LaunchBaseline.ps1`, publish job):

- **Cold start** — the first start of a fresh portable copy: an empty
  profile and a fresh extraction of the bundle's native libraries. The
  OS file cache is not flushed, so this is not a cold disk.
- **Warm start** — the median of five starts after the cold start; the
  notes give the range.

Each start is closed clean (exit code 0) before the next. The proof
adds both rows to this table in the CI checkout and reports them in the
run's notices and step summary; the rows below are copied from there.

## Baseline

| Build | Machine | startup | working set | Notes |
|---|---|---|---|---|
| 0.39.0 (main `c58b81d`, PR #85 build) | GitHub Actions `windows-latest` runner | 453 ms | 92.5 MB | CI run 48238747097. Second start; the first start warmed the profile. CI runner numbers, not a retail machine. |
| 0.40.0 (PR #105 build `5679c5e`) | GitHub Actions `windows-latest` runner | 797 ms | 92.7 MB | CI run 48460519936. Cold start: the first start of a fresh portable copy (empty profile, fresh bundle extraction; OS file cache not flushed). CI runner numbers, not a retail machine. |
| 0.40.0 (PR #105 build `5679c5e`) | GitHub Actions `windows-latest` runner | 469 ms | 92.9 MB | CI run 48460519936. Warm start: median of 5 starts after the cold start (startup 422–484 ms, working set 92.9–93.1 MB). CI runner numbers, not a retail machine. |

## Rules

- Record the build, the machine, and the values exactly as the log shows them.
- Take the value from a normal start, not a first run after install.
- A new row per build; old rows stay.
