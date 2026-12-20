using System;
using System.Collections;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Takes a picture of the primary monitor for the avatar chat's camera button, as JPEG bytes ready to send
    /// to Ollama. The overlay's own window (the avatar and her balloons) is left out of the picture while it's
    /// taken (Windows 10 2004 or later; on older Windows she's in it). The picture is shrunk so its longer side is
    /// at most maxSide pixels: vision models scale images down anyway, and a smaller one uploads and reads faster.
    /// </summary>
    public static class OverlayScreenshot
    {
        /// <summary>Coroutine: captures the screen, then calls done(jpeg, null) or done(null, error).</summary>
        public static IEnumerator Capture(Action<byte[], string> done, int maxSide = 1280, int quality = 85)
        {
            IntPtr hwnd = TransparentOverlay.Instance != null ? TransparentOverlay.Instance.WindowHandle : IntPtr.Zero;
            bool hidden = false;
            if (hwnd != IntPtr.Zero && Application.platform == RuntimePlatform.WindowsPlayer)
            {
                try { hidden = Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE); }
                catch (Exception) { hidden = false; }
                // Let the desktop compositor redraw the screen without the overlay before taking the picture.
                yield return null;
                yield return new WaitForSecondsRealtime(0.12f);
            }

            byte[] bgra = null;
            int w = 0, h = 0;
            string error = null;
            try { bgra = Grab(out w, out h); }
            catch (Exception e) { error = "Couldn't capture the screen: " + e.Message; }
            finally
            {
                if (hidden)
                    try { Native.SetWindowDisplayAffinity(hwnd, Native.WDA_NONE); } catch (Exception) { }
            }
            if (bgra == null) { done(null, error ?? "Couldn't capture the screen."); yield break; }

            // Shrinking and JPEG encoding happen off the main thread, so the avatar doesn't stutter.
            var task = Task.Run(() => Encode(bgra, w, h, maxSide, quality));
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) done(null, "Couldn't encode the screenshot: " + (task.Exception?.GetBaseException().Message ?? "unknown error"));
            else done(task.Result, null);
        }

        // The primary monitor as 32-bit BGRA rows, bottom row first (the same order as Unity's textures).
        static byte[] Grab(out int w, out int h)
        {
            w = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            h = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            if (w <= 0 || h <= 0) throw new Exception("no screen size");
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) throw new Exception("GetDC failed");
            IntPtr mem = IntPtr.Zero, bmp = IntPtr.Zero;
            try
            {
                mem = Native.CreateCompatibleDC(screen);
                bmp = Native.CreateCompatibleBitmap(screen, w, h);
                if (mem == IntPtr.Zero || bmp == IntPtr.Zero) throw new Exception("out of GDI memory");
                IntPtr old = Native.SelectObject(mem, bmp);
                bool ok = Native.BitBlt(mem, 0, 0, w, h, screen, 0, 0, Native.SRCCOPY | Native.CAPTUREBLT);
                Native.SelectObject(mem, old); // GetDIBits wants the bitmap out of the DC
                if (!ok) throw new Exception("BitBlt failed");

                var info = new Native.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER)),
                    biWidth = w,
                    biHeight = h,        // positive: bottom-up rows
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0    // BI_RGB
                };
                var pixels = new byte[w * h * 4];
                int lines = Native.GetDIBits(mem, bmp, 0, (uint)h, pixels, ref info, 0);
                if (lines != h) throw new Exception("GetDIBits failed");
                return pixels;
            }
            finally
            {
                if (bmp != IntPtr.Zero) Native.DeleteObject(bmp);
                if (mem != IntPtr.Zero) Native.DeleteDC(mem);
                Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        // BGRA → RGB, shrunk with a box filter (each new pixel is the average of the screen pixels it covers).
        static byte[] Encode(byte[] bgra, int w, int h, int maxSide, int quality)
        {
            float scale = Mathf.Min(1f, maxSide / (float)Mathf.Max(w, h));
            int dw = Mathf.Max(1, Mathf.RoundToInt(w * scale)), dh = Mathf.Max(1, Mathf.RoundToInt(h * scale));
            var rgb = new byte[dw * dh * 3];
            for (int y = 0; y < dh; y++)
            {
                int y0 = y * h / dh, y1 = Math.Max(y0 + 1, (y + 1) * h / dh);
                for (int x = 0; x < dw; x++)
                {
                    int x0 = x * w / dw, x1 = Math.Max(x0 + 1, (x + 1) * w / dw);
                    int r = 0, g = 0, b = 0, n = 0;
                    for (int sy = y0; sy < y1; sy++)
                    {
                        int i = (sy * w + x0) * 4;
                        for (int sx = x0; sx < x1; sx++, i += 4) { b += bgra[i]; g += bgra[i + 1]; r += bgra[i + 2]; n++; }
                    }
                    int o = (y * dw + x) * 3;
                    rgb[o] = (byte)(r / n); rgb[o + 1] = (byte)(g / n); rgb[o + 2] = (byte)(b / n);
                }
            }
            return ImageConversion.EncodeArrayToJPG(rgb, GraphicsFormat.R8G8B8_SRGB, (uint)dw, (uint)dh, (uint)(dw * 3), quality);
        }

        static class Native
        {
            public const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
            public const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;
            public const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;

            [StructLayout(LayoutKind.Sequential)]
            public struct BITMAPINFOHEADER
            {
                public uint biSize;
                public int biWidth, biHeight;
                public ushort biPlanes, biBitCount;
                public uint biCompression, biSizeImage;
                public int biXPelsPerMeter, biYPelsPerMeter;
                public uint biClrUsed, biClrImportant;
            }

            [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
            [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
            [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
            [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
            [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
            [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
            [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
            [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
            [DllImport("gdi32.dll")] public static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);
            [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
            [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        }
    }
}
