# Developer notes

Keep release implementation details and testing limits here. See [the changelog](../CHANGELOG.md) for user-facing changes.

## 0.41.1

- **Keep the redaction decision before every export.** [PR #108](https://github.com/SeanShaffer88/Snipit/pull/108) routes ordinary and repeat captures through the same gate. Treat a failed or unavailable text check differently from a successful check with no hits. Stop before the clipboard, file save, or workflow when redaction is on and the check fails. Text-copy-only mode can still save the image. Honor the Windows OCR dimension limit after scaling. The Windows OCR tests use synthetic images and distinguish these cases.
- **Keep Tab for focus.** Before [PR #109](https://github.com/SeanShaffer88/Snipit/pull/109), the window handled Tab before standard controls could use it, and the color swatches were mouse-only borders. Use named radio buttons with a selection indicator separate from the focus indicator. Keep F6/Shift+F6 for annotations, with arrow and Delete keys scoped to the canvas. Changing the color of a selected annotation must add only one undo step.
- **What passed before release prep:** [Windows CI on the merged source](https://github.com/SeanShaffer88/Snipit/actions/runs/48714679178), 756 self-tests, and [the real editor's UI Automation proof](https://github.com/SeanShaffer88/Snipit/actions/runs/48714090681/job/149744226523). An offscreen test reproduced the lost Tab input on the old source and checked selection, recoloring, and undo in the updated editor. A physical screen-reader walkthrough and mixed-DPI interaction were not tested.
