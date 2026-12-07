using Snipit.Core;

namespace Snipit.SelfTest;

/// <summary>
/// The editor's object-editing rules: zoom and pan arithmetic, hit-testing, grips, moving and
/// resizing annotations. All of it is Core, so it runs without a display.
/// </summary>
static partial class Tests
{
    public static void Canvas()
    {
        Console.WriteLine("ZoomPlan");
        {
            Check(Math.Abs(ZoomPlan.Fit(800, 600, 800, 600) - 1) < 0.0001, "zoom: a capture that fits keeps its real size (never enlarges)");
            Check(Math.Abs(ZoomPlan.Fit(1600, 1200, 800, 600) - 0.5) < 0.0001, "zoom: a larger capture is halved to fit");
            Check(Math.Abs(ZoomPlan.Fit(4000, 3000, 800, 600) - 0.2) < 0.0001, "zoom: fit follows the tighter side");
            Check(ZoomPlan.Fit(100, 100, 0, 0) == 1, "zoom: no viewport yet -> 100%");
            Check(Math.Abs(ZoomPlan.Fit(1_000_000, 1_000_000, 800, 600) - ZoomPlan.MinZoom) < 0.0001, "zoom: fit never goes below the minimum");
            Check(ZoomPlan.Next(1, 1.2) is > 1.19 and < 1.21, "zoom: a step in multiplies");
            Check(Math.Abs(ZoomPlan.Next(ZoomPlan.MaxZoom, 2) - ZoomPlan.MaxZoom) < 0.0001, "zoom: clamped at the maximum");
            Check(Math.Abs(ZoomPlan.Next(ZoomPlan.MinZoom, 0.1) - ZoomPlan.MinZoom) < 0.0001, "zoom: clamped at the minimum");
            Check(ZoomPlan.Next(1, 0) == 1 && ZoomPlan.Next(0, 2) == 1, "zoom: nonsense input keeps 100%");
            // Keeping the point under the pointer still: 100% -> 200% with the pointer at 100 in a
            // viewport scrolled to 50 means content 150 must land at the same place (offset 200).
            Check(Math.Abs(ZoomPlan.KeepPoint(50, 100, 1, 2) - 200) < 0.0001, "zoom: the content under the pointer stays put");
            Check(ZoomPlan.KeepPoint(0, 10, 1, 0.5) == 0, "zoom: a zoom out at the origin cannot scroll negative");
            Check(Math.Abs(ZoomPlan.DipPerImage(2, 2) - 1) < 0.0001, "zoom: 200% on a 200% display is one device pixel per image pixel");
            Check(Math.Abs(ZoomPlan.DipPerImage(1, 2) - 0.5) < 0.0001, "zoom: 100% on a 200% display halves each image pixel");
        }

        Console.WriteLine("ShapeTransform hit testing");
        {
            var rect = new EditShape(EditShapeKind.Rectangle, 100, 100, 200, 160, "#E5484D", 4);
            var line = new EditShape(EditShapeKind.Line, 0, 0, 50, 50, "#E5484D", 2);
            var text = new EditShape(EditShapeKind.Text, 300, 300, 300, 300, "#FFFFFF", 2, Text: "hello world");
            Check(ShapeTransform.HitTest(new[] { rect }, 200, 160, 2) == 0, "hit: the rectangle's corner picks it");
            Check(ShapeTransform.HitTest(new[] { rect }, 150, 130, 2) == 0, "hit: a rectangle counts as filled (its interior picks it)");
            Check(ShapeTransform.HitTest(new[] { rect }, 60, 60, 2) == -1, "hit: empty space picks nothing");
            Check(ShapeTransform.HitTest(new[] { rect, line }, 25, 25, 2) == 1, "hit: the topmost shape wins");
            Check(ShapeTransform.HitTest(Array.Empty<EditShape>(), 1, 1) == -1, "hit: no shapes -> nothing");
            Check(ShapeTransform.HitTest(new[] { text }, 305, 305, 2) == 0, "hit: a text label is picked at its anchor");
            Check(ShapeTransform.HitTest(new[] { text }, 500, 500, 2) == -1, "hit: and not far away from it");

            var ellipse = new EditShape(EditShapeKind.Ellipse, 0, 0, 100, 100, "#E5484D", 2);
            Check(ShapeTransform.Contains(ellipse, 50, 0, 2), "hit: an ellipse's top edge is on it");
            Check(!ShapeTransform.Contains(ellipse, 50, 50, 2), "hit: an ellipse's middle is hollow");
            var pen = new EditShape(EditShapeKind.Pen, 0, 0, 10, 10, "#E5484D", 2, Points: new double[] { 0, 0, 10, 0, 10, 10 });
            Check(ShapeTransform.HitTest(new[] { pen }, 10, 5, 2) == 0, "hit: a pen stroke is picked along its path");
        }

        Console.WriteLine("ShapeTransform grips and edits");
        {
            var box = new EditShape(EditShapeKind.Rectangle, 100, 100, 200, 160, "#E5484D", 4);
            Check(ShapeTransform.GripAt(box, 100, 100, 6) == HandleGrip.TopLeft, "grip: top-left corner");
            Check(ShapeTransform.GripAt(box, 200, 100, 6) == HandleGrip.TopRight, "grip: top-right corner");
            Check(ShapeTransform.GripAt(box, 200, 160, 6) == HandleGrip.BottomRight, "grip: bottom-right corner");
            Check(ShapeTransform.GripAt(box, 150, 100, 6) == HandleGrip.Top, "grip: top edge");
            Check(ShapeTransform.GripAt(box, 200, 130, 6) == HandleGrip.Right, "grip: right edge");
            Check(ShapeTransform.GripAt(box, 120, 120, 6) == HandleGrip.Body, "grip: the middle is the body");
            Check(ShapeTransform.GripAt(box, 500, 500, 6) == HandleGrip.None, "grip: away from the shape is nothing");
            var arrow = new EditShape(EditShapeKind.Arrow, 10, 10, 100, 60, "#E5484D", 3);
            Check(ShapeTransform.GripAt(arrow, 10, 10, 6) == HandleGrip.Start, "grip: an arrow's tail");
            Check(ShapeTransform.GripAt(arrow, 100, 60, 6) == HandleGrip.End, "grip: an arrow's head");
            Check(ShapeTransform.GripAt(arrow, 55, 35, 6) == HandleGrip.Body, "grip: an arrow's shaft moves it");

            var moved = ShapeTransform.Move(box, 10, -20);
            Check(moved.X1 == 110 && moved.Y1 == 80 && moved.X2 == 210 && moved.Y2 == 140, "move: both ends shift together");
            var resized = ShapeTransform.Resize(box, HandleGrip.BottomRight, 260, 200);
            Check(resized.X1 == 100 && resized.Y1 == 100 && resized.X2 == 260 && resized.Y2 == 200, "resize: the corner follows, the opposite one stays");
            var edge = ShapeTransform.Resize(box, HandleGrip.Left, 60, 999);
            Check(edge.X1 == 60 && edge.Y1 == 100 && edge.Y2 == 160, "resize: an edge drag only changes that edge");
            var flipped = ShapeTransform.Resize(box, HandleGrip.Right, 40, 130);
            Check(flipped.X1 == 40 && flipped.X2 == 100, "resize: dragging past the other side flips cleanly");
            var clamped = ShapeTransform.Resize(box, HandleGrip.TopLeft, -50, -50, new RectPx(0, 0, 800, 600));
            var clampedBox = ShapeTransform.Normalised(clamped);
            Check(clampedBox.X >= 0 && clampedBox.Y >= 0 && clampedBox.Right <= 800 && clampedBox.Bottom <= 600, "resize: never leaves the capture");
            var tail = ShapeTransform.Resize(arrow, HandleGrip.Start, 4, 6);
            Check(tail.X1 == 4 && tail.Y1 == 6 && tail.X2 == 100, "resize: an arrow's tail moves on its own");
            var text = new EditShape(EditShapeKind.Text, 300, 300, 300, 300, "#FFFFFF", 2, Text: "hi");
            var shifted = ShapeTransform.Move(text, 5, 5);
            Check(shifted.X1 == 305 && shifted.Y1 == 305, "move: a one-point label moves");
            var pen = new EditShape(EditShapeKind.Pen, 0, 0, 10, 0, "#E5484D", 2, Points: new double[] { 0, 0, 10, 0 });
            var penMoved = ShapeTransform.Move(pen, 3, 4);
            Check(penMoved.Points is { Length: 4 } p && p[0] == 3 && p[1] == 4 && p[2] == 13 && p[3] == 4, "move: a pen stroke's points all move");
            Check(pen.Points![0] == 0, "move: the original shape is not mutated");
        }

        Console.WriteLine("UndoBudget");
        {
            // Memento semantics: Push is called with the state that existed *before* the edit,
            // so the stack top is always what an undo returns to and `current` (the model's
            // live state) is what gets handed to the redo stack. A 1 MB budget makes eviction
            // observable with 300 KB states.
            var history = new UndoBudget<string>(1024 * 1024);
            string current = "s1";
            history.Push("s0", 300_000);           // edit 1 applied, model now s1
            current = "s2"; history.Push("s1", 300_000);
            current = "s3"; history.Push("s2", 300_000);
            Check(history.UndoCount == 3 && history.UndoBytes == 900_000, "undo budget: states under budget are all kept");

            current = "s4";
            history.Push("s3", 300_000);           // the 4th state pushes the total over the ceiling
            Check(history.UndoCount == 3 && history.UndoBytes == 900_000, "undo budget: the oldest state is evicted at the ceiling");

            Check(history.TryUndo(() => current, out var u1, 0) && u1 == "s3", "undo budget: undo returns the newest state first");
            current = u1;
            Check(history.TryUndo(() => current, out var u2, 0) && u2 == "s2", "undo budget: then the one before it");
            current = u2;
            Check(history.RedoCount == 2 && history.CanRedo, "undo budget: undone states move to redo");

            Check(history.TryRedo(() => current, out var r1, 0) && r1 == "s3", "undo budget: redo walks back forward");
            current = r1;
            Check(history.TryRedo(() => current, out var r2) && r2 == "s4", "undo budget: the state the first undo left behind comes back last");
            current = r2;
            Check(!history.CanRedo && history.UndoCount == 3, "undo budget: redo stops at the branch's end");

            var fresh = new UndoBudget<string>(100);
            fresh.Push("only", 10_000);
            Check(fresh.UndoCount == 1, "undo budget: the newest state survives even when it alone exceeds the budget");

            var evicted = new List<string>();
            var watched = new UndoBudget<string>(1000) { Evicted = evicted.Add };
            watched.Push("old", 600);
            watched.Push("new", 600);
            Check(evicted.SequenceEqual(new[] { "old" }), "undo budget: eviction reports the state it dropped");
            Check(watched.TryUndo(() => "live", out var undone) && undone == "new" && watched.RedoCount == 1, "undo budget: undoing moves the live state to redo");
            watched.Push("newer", 100);   // the only state in redo is the "live" one TryUndo just pushed
            Check(watched.RedoCount == 0 && evicted.Contains("live"), "undo budget: a new edit drops the redo branch and reports it");

            var noop = new UndoBudget<string>(1000);
            noop.Push("gesture", 10);
            Check(noop.DropNewestUndo() && noop.UndoCount == 0, "undo budget: a gesture that changed nothing is dropped");
            Check(!noop.DropNewestUndo(), "undo budget: dropping from an empty history is harmless");

            var weighed = new UndoBudget<string>(200) { Weigh = s => s.Length * 100 };
            weighed.Push("abc");
            weighed.Push("d");
            weighed.Push("e");
            Check(weighed.UndoBytes <= 200 && weighed.UndoCount == 2, "undo budget: an unpriced push is charged by the weigher");
            weighed.Clear();
            Check(weighed.UndoCount == 0 && weighed.TotalBytes == 0 && !weighed.CanUndo, "undo budget: clear releases everything");
        }

        Console.WriteLine("EditShape bounds");
        Check(new EditShape(EditShapeKind.Line, 20, 40, 10, 5, "#FFF", 1).Bounds() == new RectPx(10, 5, 10, 35), "bounds: normalised from either drag direction");
    }
}
