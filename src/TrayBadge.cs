using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NetSwitch {
    public static class TrayBadge {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

        public static string Initial(string name) {
            if (String.IsNullOrWhiteSpace(name)) return "";
            return StringInfo.GetNextTextElement(name.Trim());
        }
        public static Bitmap Render(Icon original, string initial, int size) {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            try {
                using (var g = Graphics.FromImage(bitmap)) {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    if (String.IsNullOrEmpty(initial)) {
                        g.DrawIcon(original, new Rectangle(0, 0, size, size)); return bitmap;
                    }
                    // Preserve the upper-left arrow symbol, with a compact, high-
                    // contrast lower-right badge designed for the actual tray size.
                    int baseSize = Math.Max(1, (int)Math.Round(size * 0.87));
                    g.DrawIcon(original, new Rectangle(0, 0, baseSize, baseSize));
                    int side = (int)Math.Round(size * 0.69);
                    float pos = size - side;
                    float edge = Math.Max(1f, size / 16f);
                    float radius = Math.Max(1.4f, size * 0.11f);
                    var rect = new RectangleF(pos + edge / 2, pos + edge / 2, side - edge, side - edge);
                    using (var path = Rounded(rect, radius))
                    using (var fill = new SolidBrush(Color.FromArgb(15, 34, 54)))
                    using (var border = new Pen(Color.White, edge)) {
                        g.FillPath(fill, path);
                        g.DrawPath(border, path);
                    }
                    g.TextRenderingHint = size <= 20 ? TextRenderingHint.SingleBitPerPixelGridFit : TextRenderingHint.AntiAliasGridFit;
                    using (var font = new Font("Microsoft JhengHei UI", Math.Max(8f, side * 0.86f), size <= 20 ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap })
                    using (var white = new SolidBrush(Color.White)) {
                        g.DrawString(initial, font, white, new RectangleF(pos, pos - size * 0.015f, side, side), fmt);
                    }
                }
                return bitmap;
            } catch { bitmap.Dispose(); throw; }
        }
        static GraphicsPath Rounded(RectangleF b, float r) {
            var p = new GraphicsPath();
            float d = Math.Min(r * 2, Math.Min(b.Width, b.Height));
            p.AddArc(b.Left, b.Top, d, d, 180, 90);
            p.AddArc(b.Right - d, b.Top, d, d, 270, 90);
            p.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
            p.AddArc(b.Left, b.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static Icon Create(Icon original, string initial) {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var bitmap = Render(original, initial, size)) {
                IntPtr native = bitmap.GetHicon();
                try { using (var borrowed = Icon.FromHandle(native)) return (Icon)borrowed.Clone(); }
                finally { DestroyIcon(native); }
            }
        }
    }
}
