using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NetSwitch {
    public sealed class NetworkColor {
        public readonly string Key, Name;
        public readonly Color Fill, Arrow;
        public NetworkColor(string key, string name, int r, int g, int b, bool darkArrow = false) {
            Key = key; Name = name; Fill = Color.FromArgb(r, g, b);
            Arrow = darkArrow ? Color.FromArgb(35, 42, 51) : Color.White;
        }
    }
    public static class NetworkPalette {
        public static readonly NetworkColor Neutral = new NetworkColor("neutral", "未使用", 113, 126, 143);
        public static readonly NetworkColor[] Colors = {
            new NetworkColor("rose", "珊瑚紅", 202, 83, 103),
            new NetworkColor("orange", "琥珀橙", 218, 139, 66, true),
            new NetworkColor("gold", "金穗黃", 222, 186, 67, true),
            new NetworkColor("green", "森林綠", 65, 147, 103),
            new NetworkColor("blue", "海霧藍", 49, 131, 192),
            new NetworkColor("indigo", "暮光靛", 84, 91, 175),
            new NetworkColor("purple", "薰衣紫", 156, 100, 175)
        };
        public static readonly string[] Defaults = { "blue", "green", "rose", "purple", "gold", "indigo", "orange" };
        public static NetworkColor Find(string key) { return Colors.FirstOrDefault(c => c.Key == key); }
        public static NetworkColor Resolve(string key) { return Find(key) ?? Neutral; }
        public static Bitmap Swatch(string key) {
            var b = new Bitmap(16,16,PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(Resolve(key).Fill)) g.FillEllipse(brush,2,2,12,12);
            }
            return b;
        }
        public static Bitmap RowSwatch(string key) {
            // Wider transparent canvas creates a deliberate gap between the dot
            // and the native ListView rank; taller canvas sets the native row height.
            var b = new Bitmap(26,24,PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(Resolve(key).Fill)) g.FillEllipse(brush,3,6,12,12);
            }
            return b;
        }
    }
    public static class TrayBadge {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

        public static Bitmap Render(Icon original, string colorKey, int size) {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            try {
                using (var g = Graphics.FromImage(bitmap)) {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(size / 64f, size / 64f);
                    var color = NetworkPalette.Resolve(colorKey);
                    using (var fill = new SolidBrush(color.Fill)) g.FillEllipse(fill,1,1,62,62);
                    using (var pen = new Pen(color.Arrow,6f)) {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        g.DrawLine(pen,15,23,47,23);
                        g.DrawLine(pen,39,15,47,23);
                        g.DrawLine(pen,39,31,47,23);
                        g.DrawLine(pen,49,41,17,41);
                        g.DrawLine(pen,25,33,17,41);
                        g.DrawLine(pen,25,49,17,41);
                    }
                }
                return bitmap;
            } catch { bitmap.Dispose(); throw; }
        }
        public static Icon Create(Icon original, string colorKey) {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var bitmap = Render(original, colorKey, size)) {
                IntPtr native = bitmap.GetHicon();
                try { using (var borrowed = Icon.FromHandle(native)) return (Icon)borrowed.Clone(); }
                finally { DestroyIcon(native); }
            }
        }
    }
}
