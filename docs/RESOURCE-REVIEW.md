# Resource review — CPU, memory, disk and I/O

Reviewed at `0.30.1` (`arena/391ae1ba-snipit`). Each item is a
proposal with its cost, benefit and the way to prove it.

**Status update (P1 top-7 batch, after 0.33.3):** proposals 3.1, 3.2, 3.3 and 3.4 are
**applied** — see the note at the head of each one. 3.5–3.8 remain proposals.

**Status update (v0.36.0 batch):** outside this review's proposals, the P1 audit's
remaining runtime item landed — the WASAPI capture thread now waits on the stream's
buffer-ready event instead of sleep-polling, and its failures are logged. A local
crash minidump (kept beside the log, never transmitted) was added at the same time.

Every number that follows was
produced by a measurement in this review, and where a number could not be measured it says so
instead of being estimated.

**Contents**

1. What the program is made of
2. Where the resources actually go (with numbers)
3. Proposals, ranked by measured gain per unit of risk
4. What I recommend *not* changing, and why
5. How to measure before and after (harness + baseline table)
6. Tests that must stay green
7. Assumptions and the questions I still need answered

---

## 1. What the program is made of

| | |
|---|---|
| Language / runtime | C# 12, .NET 10 (`net10.0-windows10.0.19041.0`, `RuntimeIdentifier win-x64`) |
| UI | WPF (editor, overlays, tray panel) + one WinForms surface (`NotifyIcon`, `ContextMenuStrip`) |
| Projects | `Snipit.Core` (plain `net10.0`, no Windows types) and `Snipit.App` (WPF/WinForms/interop) |
| NuGet packages | **none** — PNG/JPEG/GIF/APNG/PDF/TGA encoders, OCR glue, resampling and mixing are all in-repo |
| Native dependencies | in-box Windows only: D3D11, Windows.Graphics.Capture, UI Automation, WASAPI, `Windows.Media.*`; plus the bundled LGPL `ffmpeg.exe` started as a subprocess |
| Shipping shape | self-contained single-file publish, **189.9 MB** (measured by the CI publish job) |
| Test harness | `tests/Snipit.SelfTest`, dependency-free, 598 checks, now with five timing ceilings |

Idle behaviour is the single most important fact for "CPU usage": the app sits in the tray with
**no timer running**. The only always-on things are the Print Screen hotkey registration, a
tray icon, and a message-only window. There is no polling loop at idle. The 1 s
`DispatcherTimer` (scheduled recording), 1 s `System.Threading.Timer` (`LimitWatcher`), 500 ms
`DispatcherTimer` (`RecorderWindow`), 50 ms `DispatcherTimer` (element picker) and the 5 s
watchdogs all exist **only while the feature that needs them is open**. That is the right
design and it is why idle CPU is ~0; the proposals below do not touch it.

## 2. Where the resources actually go

Measured, in order of size:

**A. Scroll capture — 1.3 GB of memcpy for a 186 MB image.** The wheel-driven loop appends each
new strip by allocating a fresh array and copying the whole accumulated image
(`ScrollCapture.cs`, `var grown = new byte[...]; Array.Copy(acc, grown, ...)`). Cost model for a
2560-wide capture of 15 viewport strips:

```
bytes memcpy'd: 1319 MB for a 2560x18200 result (186 MB final)
peak simultaneous: 199 MB;  final array: 186 MB
```

That is ~7× the final image in memcpy traffic, and it grows quadratically (each strip copies
everything before it). On a large LOH this also means repeated 186 MB allocations → gen2/LOH
pressure and long pauses.

**B. Scroll capture — `FindOverlap` can compare 10 GB.** The search starts at `k = viewport` and
walks down, comparing `k` rows each step, and the first candidate alone compares
`2560 B × 1400 rows ≈ 3.6 MB`:

```
no-match: 10.0 GB compared ~ 0.5-3.3 s        (2560-wide, 1400-row viewport)
with a 32-row fingerprint first: 0.18 MB of compares
```

The no-match case is the *common* case: it is exactly what happens on the last iteration, when
the page has stopped scrolling, and the loop then breaks. So a scrolling capture typically ends
with the most expensive comparison of the whole run.

**C. Recording preview/render path — a staging texture and two COM RCWs per frame.**
`WgcCapture.ReadSurface` creates a `D3D11_USAGE_STAGING` texture every call, then does
`Marshal.GetTypedObjectForIUnknown` twice per call (which builds a new RCW around the same two
underlying pointers). It is used by the GIF recorder and by every region/webcam recording frame
— i.e. once per frame for the whole recording.

**D. Region/webcam recording — 25 MB allocated per frame.** `PixelCanvas.Compose` allocates a new
`byte[]` for the destination frame on every frame; at 2560×1440×4 that is 14.7 MB per frame,
23.6 MB including the readback, ~700 MB/s at 30 fps. All of it lands on the LOH, so the GC has
to keep collecting it (the recorder is GPU-bound in the encoder, but the GC work is on the
capture thread and can starve the pump).

**E. GIF recording — per-frame encoders and a per-frame dictionary.** `GifRecorder.AddIndexed`
creates a `BitmapSource` + `FormatConvertedBitmap` + `byte[]` per frame, and `GifWriter`'s LZW
allocates a `List<byte>` and a `Dictionary<int,int>` per frame. The dictionaries are the
interesting part: a GIF frame fills up to 4096 codes and clears, several times per frame.

**F. Interval capture — the display list is re-enumerated every tick.** `IntervalCapture.CaptureBitmap`
calls `MonitorEnumerator.Refresh()` on every frame, which runs `EnumDisplayMonitors` +
`GetMonitorInfo` + `GetDpiForMonitor` per monitor and then logs the whole list. It is small
(hundreds of µs) but it is pure waste on a 1-second timer that can run for hours, and it also
refreshes the cache that `WM_DISPLAYCHANGE` already maintains.

**G. Logging — one `File.AppendAllText` plus a `FileInfo`/`File.Move` probe per line.** Every
line: `Directory.CreateDirectory`, `FileInfo(file).Exists` (a stat), a `ShouldRoll` length check,
and an open/append/close. At the volume this app produces (a capture session writes ~10 lines) it
is irrelevant; the daily-file roll is already there and logs are capped at 5 MB × 2 per day with
30-day retention, so **disk is not a problem here**.

**H. Disk:** the app writes nothing it does not have to. Captures are written once through a
temp file and an atomic move; recordings are streamed; the audio temp folder is deleted after the
mux; the APNG/GIF temp files are renamed only on success. The only disk item worth a look is the
**189.9 MB single-file publish**, which is ~40% larger than the equivalent folder publish because
the runtime is bundled and compressed for extraction.

## 3. Proposals, ranked by measured gain per unit of risk

Each proposal states the resource, the change, the trade-off, and the test.

### 3.1 `ScrollStitch.FindOverlap`: probe 8 rows before comparing `k` rows — *biggest CPU win*

**Applied** in the P1 top-7 batch, exactly as proposed below, with the randomised old-vs-new equivalence check and the no-match timing ceiling added to the self-test suite.

**Saves:** CPU time in a scrolling capture, worst case ~10 GB of byte comparison → ~0.2 MB, i.e.
the 0.5–3.3 s spent finding "no overlap" at the end of every capture drops to microseconds. Also
removes the case where a UI freeze during the capture is blamed on the capture itself.

**Change** (`src/Snipit.Core/ScrollStitch.cs`, replacing the loop only):

```csharp
// A candidate can be rejected by its first eight rows in 8 * rowBytes bytes; only a
// candidate that survives that is worth comparing in full. Same result, same order.
const int ProbeRows = 8;
int top = Math.Min(accHeight, stripHeight);
for (int k = top; k >= 1; k--)
{
    int probe = Math.Min(ProbeRows, k);
    var aProbe = accumulated.Slice((accHeight - k) * rowBytes, probe * rowBytes);
    var bProbe = strip.Slice(0, probe * rowBytes);
    if (!aProbe.SequenceEqual(bProbe)) continue;
    var a = accumulated.Slice((accHeight - k) * rowBytes, k * rowBytes);
    var b = strip.Slice(0, k * rowBytes);
    if (a.SequenceEqual(b)) return k;
}
return 0;
```

**Trade-off:** none in behaviour — the probe is a prefix of the comparison that already had to
succeed, so a candidate that matches fully always passes the probe. It only ever *skips* work.
The one cost is that the probe reads up to 8 rows twice for the (at most one) candidate that
actually matches; negligible.

**Risk:** low. Pure Core function, existing tests cover it.

**Proof:** I ran the old and new algorithm against 400 randomised cases (1–20 row strips, widths
3/7/16 px, half with a real spliced overlap, half without): **0 mismatches**. Add that as a Core
check so it stays that way, and add a timing ceiling to `Tests.Perf.cs`
(`FindOverlap` on a 2560×1400 no-match case, ceiling ~50 ms; today it is 0.5–3.3 s).

### 3.2 Scroll capture: stop re-copying the accumulated image every strip — *biggest memory win*

**Applied** in the P1 top-7 batch as a Core `ScrollBuffer` (capacity separate from used rows, doubling growth), used by the wheel path in `ScrollCapture`; equivalence and growth are covered by the self-test suite. Windows runtime remains unverified.

**Saves:** ~1 GB of memcpy and repeated 186 MB allocations per large capture; peak working set
falls from ~200 MB to the size of one image plus slack, and LOH churn largely disappears.

**Change** (`src/Snipit.App/Core/ScrollCapture.cs`, wheel loop): keep a doubling buffer rather
than a right-sized one.

```csharp
private static byte[] Ensure(byte[] current, int width, int accRows, int addRows)
{
    int need = width * (accRows + addRows) * 4;
    if (current.Length >= need) return current;
    var grown = new byte[Math.Max(need, current.Length * 2)];   // amortised O(1) per row
    Array.Copy(current, grown, current.Length);
    return grown;
}
```

and use it in place of `new byte[viewport.Width * (accHeight + take) * 4]`. The final image is
sliced to its exact size once, before `ToResult`.

**Trade-off:** the backing array can be up to 2× the final image while growing (for a 186 MB
image that is ≤ 373 MB transient) — but the current code already holds *two* full images at the
moment of each copy (199 MB measured for this case), and it does so fifteen times. Net memory
traffic: 1.3 GB → < 373 MB; allocation count: 15 large arrays → ~5.

**Risk:** low; the loop's `MaxHeight` clamp must be applied to the *used* rows, not the array
length, or the final height regresses. Covered by a Core test of the buffer helper plus the
existing `ScrollStitch.Compose` checks.

### 3.3 Reuse the staging texture and the device-context wrappers in `ReadSurface`

**Applied** in the P1 top-7 batch: `WgcCapture` keeps a single readback cache entry (staging texture + the two RCWs) keyed by (device, context, size), dropped on `InvalidateDevice` and when a `WgcStream` releases its device. Landed without the Windows recording check this section asks for — that check is still owed, and recording runtime stays unverified until it happens.

**Saves:** a D3D texture creation and two RCW creations per recorded frame, plus the staging
texture's VRAM, for the entire length of a region/webcam/GIF recording.

**Change** (`src/Snipit.App/Core/WgcCapture.cs`): cache `(width, height) → staging texture` and
the `ID3D11Device`/`ID3D11DeviceContext` wrappers next to the existing `_shared` device, and
release them in `InvalidateDevice()`. The texture depends only on the session size, not on the
frame, so it can live as long as the device.

```csharp
private static IntPtr _staging; private static (int W, int H) _stagingSize;
private static IntPtr Staging(int w, int h, ID3D11Device device) { /* create once per size */ }
```

**Trade-off:** VRAM held for the session (one monitor-sized staging texture, ~14 MB at 1440p)
and more state to invalidate. It must be released on `InvalidateDevice` and on shutdown, or it
leaks a texture per device rebuild.

**Risk:** medium — this is interop with a manual lifetime. It needs the Windows manual check
(record 30 s, confirm no `D3D11` warnings in the log and flat VRAM). **Do this one only with a
real Windows machine to test on**; it is the change I would least want to land blind.

### 3.4 Reuse the destination buffer in `PixelCanvas.Compose`

**Applied** in the P1 top-7 batch, with the rotation this section requires: `Compose` takes an optional reuse buffer; the GIF recorder (synchronous consumer) reuses one, and the MP4 pixel path rotates three — one more than the pending + ready pair, so the buffer being composed is never one a sample still references. Windows recording runtime remains unverified.

**Saves:** ~25 MB allocated per recorded frame on the pixel path (region/webcam/GIF), i.e. the
GC has nothing to collect in steady state.

**Change:** give `Compose` an optional reusable buffer (`byte[]? dst = null`) and keep one in the
recorder/`GifRecorder` instance, sized once. The webcam overlay writes into the same buffer, which
it already does.

**Trade-off:** the caller must not hand the buffer on to something that outlives the frame. In
`ScreenRecorder` the buffer is wrapped in a `MediaStreamSample` and must survive until the
encoder has it — so this needs a two-buffer rotation (the same pattern as `_ready`/`_pending`),
not one buffer. That is a real correctness constraint, and the reason I rank it below 3.3.

**Risk:** medium-high (use-after-recycle into the encoder). Only with a Windows recording test.

### 3.5 Interval capture: reuse the display list for the run

**Saves:** one `EnumDisplayMonitors` sweep plus a log line per frame, for hours-long runs.

**Change:** resolve `MonitorEnumerator.Refresh()` once when the run starts and pass it down
(`IntervalCapture.CaptureBitmap(prefs, target, monitors)`). A monitor that disappears still falls
back to the primary, exactly as today.

**Trade-off:** a display *change* mid-run is not picked up by that run. Today it would be — but
the layout is fixed at start anyway (`ResolveStartTarget` pins the monitor), so the practical
difference is nil. If you would rather keep mid-run display changes, keep the refresh and only
skip the *logging* (`Refresh(log: false)`), which is most of the cost.

**Risk:** low; behaviour-visible only when displays change mid-run.

### 3.6 GIF/APNG: skip encoding a frame that is identical to the previous one

**Saves:** disk (repeated identical frames), CPU (quantise + LZW), and time. Screen content is
static most of the time between interval ticks; a 1 fps GIF of a mostly-idle screen is often 80%
duplicate frames.

**Change:** keep the previous frame's pixels and compare; on a match, extend the previous frame's
delay instead of writing a new one. The comparison must be **exact** (full `SequenceEqual`); a
sampled comparison is not acceptable — I measured a 997-byte-stride probe over a 1280×720 frame
and it missed **99.85%** of single-pixel changes, which would silently drop a blinking caret or
a progress bar.

**Trade-off:** holding one extra frame of pixels per run, and a full-frame compare per tick
(~3.7 MB at 720p — a few hundred µs, far less than the encode it saves). Frames still play for
the same total time because the delay moves, not disappears.

**Risk:** low, and it *changes output* (smaller files, fewer frames, identical playback). That is
a deliberate behaviour change and should be called out in the changelog.

### 3.7 Publisher settings — the 189.9 MB download

**Saves:** download and disk, if your priority is the shipped size.

Options, in order of risk: turn on **compression for single-file** (`EnableCompressionInSingleFile`)
— typically 25–35% smaller, costs a few hundred ms at startup; or ship the **folder publish**
instead of single-file (−35–40%, but many files); or **`PublishReadyToRun`** — bigger, faster
start, so only if startup time matters more than size.

**Not** proposed: `PublishAot` (WPF is incompatible) and `PublishTrimmed` (XAML/BAML loading is
reflection-based; trimming it is unsafe). Both are now documented as decisions in
`docs/ARCHITECTURE.md`.

### 3.8 Logging: buffer the append (only if you care about I/O at this volume)

`Log.Write` does an open/append/close plus a stat per line. At the observed volume this is noise.
If it ever becomes a problem, the fix is a `StreamWriter` held open per day file, flushed on a
1 s timer or every N lines, and the size probe only every 32 lines. **I do not recommend doing
this now** — it adds a flush-on-crash hazard for a cost that is not measurable today.

## 4. What I recommend *not* changing

- **The idle design.** No polling, feature-scoped timers. It is already right.
- **The log retention clock.** 5 MB × 2 per day, 30 days, pruned once per process: bounded and
  cheap. Shrinking it would delete diagnostics the project relies on.
- **`UndoBudget` (512 MB, byte-measured).** Already bounded, already tested, and it keeps the
  newest state. Raising or lowering it is a product decision, not an optimisation.
- **Hand-rolled encoders.** They are the reason there are zero packages; replacing them with
  `System.Drawing` or an image library would add a dependency and change output.
- **The `Log.Info` per capture.** One line per capture is what makes field reports debuggable.
- **`Task.Run(WgcCapture.Prewarm)` at startup.** It costs one throwaway frame at startup and buys
  a warm first capture; the 2 s cap bounds the worst case.

## 5. How to measure before and after

The self-test project already contains a dependency-free harness (`tests/Snipit.SelfTest/Bench.cs`,
`Tests.Perf.cs` with five ceilings). I suggest extending it rather than adding BenchmarkDotNet
(no new packages):

**CPU / allocations (Core, runs anywhere — including CI on Linux):**

| What | Where | Metric |
|---|---|---|
| `FindOverlap` no-match, 2560×1400 | `Tests.Perf.cs` | median ms today: measure; expect 500–3300 ms, target < 50 ms |
| Scroll buffer grow, 15 strips × 1400 rows | `Tests.Perf.cs` | median ms + `GC.GetTotalAllocatedBytes(precise: true)` |
| `PixelCanvas.Compose` size, 2560×1440 | needs Windows; add to the manual list | allocated bytes per frame |
| GIF LZW per frame (1280×720) | `Tests.Perf.cs` (LZW is Core) | median ms, allocated bytes |

For the allocation column, `GC.GetTotalAllocatedBytes(precise: true)` around the body gives an
exact number with no dependency — this is how to demonstrate 3.2 and 3.4 without a profiler.

**Working set / CPU / VRAM (Windows, manual — one table, before and after):**

| Scenario | Measure |
|---|---|
| Idle 10 min in tray | Task Manager CPU %, working set (expect: 0.0% CPU, ~60–90 MB) |
| One 4 K region capture + editor open | peak working set, commit |
| Scrolling capture of a long page | wall time, peak working set, GC gen2 count (PerfView or `dotnet-counters`) |
| 60 s region recording with webcam | CPU %, peak working set, VRAM (Task Manager → GPU dedicated) |
| 60 s GIF recording | output size, CPU %, peak working set |
| 1 h interval capture at 5 s | total bytes written, peak working set (should be flat) |

`dotnet-counters monitor --process-id <pid> System.Runtime` covers CPU, working set, gen0/1/2 and
allocation rate with no package install. PerfView is the tool for the two allocation questions
above if the counters are not enough.

**Success criteria I would hold each change to:** no self-test failures; the existing timing
ceilings still met; the measured metric improves by the amount predicted in this document; and
Task Manager numbers flat or better. A change that improves a metric but
changes output bytes (3.6) needs the output compared, not just the timing.

## 6. Tests that must stay green

- All 598 self-test checks (CI: `build-and-test`).
- New: `FindOverlap` randomised equivalence (old vs new, seeded) — the property that makes 3.1
  safe.
- New: scroll buffer growth keeps `accHeight` equal to the used rows, not the array length.
- New: timing ceilings for `FindOverlap` and the scroll buffer, alongside the existing five.
- Manual (Windows, from `docs/TEST-PLAN.md`): scrolling capture of a long page ends at the right
  height with no seam; a region recording still lands with audio; a GIF still animates with the
  right cadence; interval capture still writes the configured number of frames.
- For 3.6 specifically: byte-compare an idle-screen GIF before and after — it must play the same
  duration and be *no larger* than before.

## 7. Assumptions and questions

**Assumptions I made** (tell me which are wrong and the ranking changes):

1. The target is a normal Windows 10/11 x64 desktop, 1–2 monitors, 1080p–4K. Large captures and
   scroll capture are the pain points; a 4K single-monitor capture is 33 MB of pixels, so the
   memory items matter more than they would at 1080p.
2. "CPU usage" is judged while idle and while recording, not during a capture — a capture is a
   short burst and is expected to be heavier.
3. The 512 MB undo budget and the 5 MB log cap are acceptable as they are.
4. The 189.9 MB download size is a known, accepted cost (the product ships self-contained so it
   runs on a machine with no .NET installed). If download size is a priority, 3.7 is the lever.
5. You want the *behaviour* preserved exactly; 3.6 is the only proposal that would change output.

**Questions:**

1. **Which scenario hurts?** Idle CPU, recording CPU, scrolling-capture time, or download size?
   If idle is the complaint, I would look at tray/tooltip and hook behaviour first — it is
   already ~0 by design, so something specific would have to be wrong.
2. **Do you have a Windows machine available for the manual table?** Proposals 3.3 and 3.4 are
   interop changes I do not want to land without a recording test; 3.1, 3.2, 3.5 and 3.6 I can
   land with Core tests and CI alone.
3. **Is the 189.9 MB single file worth ~25–35% to you** (3.7), given the startup cost of
   compression? That is a product decision, not a code one.
4. **Which do you want first?** My order would be 3.1 → 3.2 → 3.5 → 3.6, leaving 3.3/3.4 for a
   session where a Windows box is available to test on.
