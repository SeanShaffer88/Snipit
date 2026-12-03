using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using WinForms = System.Windows.Forms;

namespace Snipit;

/// <summary>
/// The tray context menu in the capture toolbar's theme: the bar's raised surface
/// #232326, edge #43434A, ink #E6E3E1, hover #28282D and the toolbar's accent for
/// check marks. A professional renderer paints item hovers as rounded cells, the
/// way the mode bar paints its buttons; section headers group the clutter.
/// High Contrast users keep the stock system menu — the dark paint is skipped.
/// </summary>
internal static class TrayMenuTheme
{
    private static readonly Color Surface = Color.FromArgb(0x23, 0x23, 0x26);
    private static readonly Color Hover = Color.FromArgb(0x28, 0x28, 0x2D);
    private static readonly Color Edge = Color.FromArgb(0x43, 0x43, 0x4A);
    private static readonly Color Ink = Color.FromArgb(0xE6, 0xE3, 0xE1);
    private static readonly Color Muted = Color.FromArgb(0xA3, 0xA0, 0xA4);
    private static readonly Color Accent = Color.FromArgb(0x2D, 0x9C, 0xFF);

    private static readonly SolidBrush HoverBrush = new(Hover);
    private static readonly Pen AccentPen = new(Accent, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    private static readonly Font MenuFont = new("Segoe UI", 9.5f);
    private static readonly Font HeaderFont = new("Segoe UI", 8f, FontStyle.Bold);
    private static readonly Renderer Paint = new();

    private sealed class Palette : ProfessionalColorTable
    {
        public Palette() => UseSystemColors = false;
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => Edge;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color SeparatorDark => Edge;
        public override Color SeparatorLight => Edge;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Hover;
        public override Color ButtonSelectedHighlight => Hover;
        public override Color ButtonSelectedBorder => Color.Transparent;
    }

    private sealed class Renderer : ToolStripProfessionalRenderer
    {
        public Renderer() : base(new Palette()) { }

        // Hover = one rounded cell, like a mode-bar button, instead of the flat full-width band.
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            var rect = new Rectangle(new Point(2, 1), new Size(e.Item.Width - 5, e.Item.Height - 3));
            using var path = Rounded(rect, 6);
            e.Graphics.FillPath(HoverBrush, path);
        }

        // The check comes back as the toolbar's accent; the stock glyph is a system image that clashes.
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            float x = r.Left, y = r.Top, w = r.Width, h = r.Height;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(AccentPen, new[]
            {
                new PointF(x + w * 0.18f, y + h * 0.52f),
                new PointF(x + w * 0.40f, y + h * 0.76f),
                new PointF(x + w * 0.82f, y + h * 0.26f),
            });
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item is { Enabled: true } ? Ink : Muted;
            base.OnRenderArrow(e);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            if (r.Width < d || r.Height < d) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>A non-clickable section label that groups the actions under it.</summary>
    public static WinForms.ToolStripMenuItem Header(string text) => new(text.ToUpperInvariant())
    {
        Enabled = false,
        ForeColor = Muted,
        Font = HeaderFont,
        Padding = new WinForms.Padding(1, 3, 0, 1),
    };

    /// <summary>Applies the toolbar theme to the menu and everything that hangs off it. Idempotent.</summary>
    public static void Apply(WinForms.ContextMenuStrip menu, bool highContrast)
    {
        if (highContrast) return;
        menu.Renderer = Paint;
        menu.BackColor = Surface;
        menu.ForeColor = Ink;
        menu.Font = MenuFont;
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = true;
        Style(menu.Items);
    }

    private static void Style(WinForms.ToolStripItemCollection items)
    {
        foreach (WinForms.ToolStripItem it in items)
        {
            it.ForeColor = it.Enabled ? Ink : Muted;
            if (it is WinForms.ToolStripMenuItem m && m.HasDropDownItems)
            {
                if (m.DropDown is WinForms.ToolStripDropDownMenu dd)
                {
                    dd.ShowImageMargin = false;
                    dd.ShowCheckMargin = true;
                    dd.BackColor = Surface;
                }
                Style(m.DropDownItems);
            }
        }
    }
}
