# Adaptive Settings prototype

This child prototype follows the existing WinRust-companion palette rather
than changing Snipit's theme system. It is separate from the staged release
candidate; no new version, package or release is implied.

- All eight Settings sections use the original draft controls. Rail and compact
  section selectors share one stable selection; resizing never selects a
  different page or reruns the diagnostic cancellation.
- The root budgets measured client DIPs using `SettingsLayoutPolicy`. Each
  form and radial pane also checks its actual measured width before arranging
  columns. Layout changes assign grid positions, not new control instances.
- Cards use semantic group headings and explicitly linked labels, names and
  help text. Windows High Contrast keeps stock controls and group templates.
- Save and Cancel stay in a separate footer; a warning gets its own bounded,
  keyboard-accessible scroll viewport. The main page scrolls separately.
- Existing preferences, commit behavior, hotkey test/exit callbacks and radial
  assignment operations are unchanged. The below-minimum policy never
  advertises a negative viewport; it does not assert readable native fit.

## Verification boundary

The dependency-free SelfTest runs on Linux or Windows:

`dotnet run --project tests/Snipit.SelfTest -c Release`

The offscreen Windows component fixture is part of
`dotnet run --project tests/Snipit.WindowsEditorTest -c Release`. It checks
real WPF control identities, selection transitions, measured row/pair
boundaries, and label/name/help relationships. Cross-compiling that project
does not execute the fixture, prove native text measurement, or qualify a
release.

Before integrating/shipping this prototype, run the existing Windows gates and
the new offscreen component fixture on Windows. Use an isolated test profile
and inspect the actual Settings window at 100/125/150/175% Windows scaling:

1. Default rail and narrowed compact navigation: all eight sections, keyboard
   reachability, one page transition per action, preserved selected section
   and unsaved draft while resizing. Verify both navigation control types
   through UI Automation (the existing rail-specific fixture covers the
   default rail; compact requires its own native witness).
2. Below/above inline and radial-pair thresholds: actual viewport and native
   text, no clipping of inputs/labels or selector item names, consistent tab
   order, correct selected values, no horizontal overflow.
3. General/startup and Hotkeys: live diagnostic stays active across resize;
   leaving Hotkeys, closing, deactivating and finishing retain their existing
   behavior. Verify long warnings remain readable by scrolling with keyboard,
   and Save/Cancel remain visible, callable and correctly named.
4. Capture, Output, Workflows, Editor, and Radial menu: edit a synthetic draft,
   resize repeatedly, Save and reopen; repeat and Cancel, proving persistence
   or unchanged prior values. Never discard independent user settings.
5. Light/dark/System/High Contrast: actual text, borders, focus, selection and
   warning readability, including compact navigation; restore any temporary
   OS appearance/scaling and close the isolated instance.

No native screenshot, actual Windows UI behavior or production installer
claim is made from the Linux cross-build or formula tests.
