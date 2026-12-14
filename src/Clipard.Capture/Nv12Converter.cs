using System;
using System.Threading.Tasks;
using Clipard.Core.Models;

namespace Clipard.Capture
{
    /// <summary>
    /// Converts BGRA (what Windows.Graphics.Capture delivers) into a 4:2:0
    /// frame (NV12 interleaved, or I420 planar) using the colour matrix and
    /// range from settings. Fixed point, no bounds checks in the inner loop.
    ///
    /// Row pairs are converted in parallel above ~1 megapixel: the single
    /// threaded version cost several milliseconds per 1080p frame on the
    /// capture callback, which capped the delivered rate well below the
    /// requested frame rate at higher resolutions.
    /// </summary>
    internal static unsafe class Nv12Converter
    {
        public static void ConvertBgraToNv12(IntPtr source, int sourcePitch, byte[] destination, int width, int height)
        {
            ConvertBgraToFrame(source, sourcePitch, destination, width, height,
                ColorSpace.BT709, ColorRange.Limited, ColorFormat.NV12);
        }

        public static void ConvertBgraToFrame(IntPtr source, int sourcePitch, byte[] destination,
            int width, int height, ColorSpace colorSpace, ColorRange colorRange, ColorFormat colorFormat)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException("4:2:0 frames require even dimensions.");

            // BT.709/BT.601 coefficients in Q16. Samples are 0-255 while the
            // matrix works on 0-1, so each coefficient is (scale * matrix /
            // 255) in Q16 and the multiply is >>16. The old Q8 form omitted
            // the /255, so almost every pixel clamped to an extreme.
            double kr = colorSpace == ColorSpace.BT601 ? 0.299 : 0.2126;
            double kg = colorSpace == ColorSpace.BT601 ? 0.587 : 0.7152;
            double kb = colorSpace == ColorSpace.BT601 ? 0.114 : 0.0722;

            int yOffset, yScale, cScale;
            if (colorRange == ColorRange.Full) { yOffset = 0; yScale = 255; cScale = 255; }
            else { yOffset = 16; yScale = 219; cScale = 224; }

            // 16-bit fixed point. The 255 divisor is essential: the colour
            // matrix coefficients work on 0..1 floats, while pixels are
            // 0..255, so each coefficient is (scale * matrix / 255) in Q16.
            // The earlier Q8 form forgot the /255 and produced values 255x
            // too large, which clamped luma to 255 and flattened the whole
            // frame into neon pink/yellow (verified from a recorded clip:
            // every plane mean was Y=255, U=147, V=252).
            const double q = 65536.0 / 255.0;
            int yR = (int)Math.Round(yScale * kr * q);
            int yG = (int)Math.Round(yScale * kg * q);
            int yB = (int)Math.Round(yScale * kb * q);

            double uDenom = 2.0 * (1.0 - kb);
            double vDenom = 2.0 * (1.0 - kr);
            int uR = (int)Math.Round(cScale * (-kr / uDenom) * q);
            int uG = (int)Math.Round(cScale * (-kg / uDenom) * q);
            int uB = (int)Math.Round(cScale * ((1.0 - kb) / uDenom) * q);
            int vR = (int)Math.Round(cScale * ((1.0 - kr) / vDenom) * q);
            int vG = (int)Math.Round(cScale * (-kg / vDenom) * q);
            int vB = (int)Math.Round(cScale * (-kb / vDenom) * q);

            bool planar = colorFormat == ColorFormat.I420;
            int pairRows = height / 2;

            fixed (byte* dstBase = destination)
            {
                byte* srcBase = (byte*)source;
                byte* yPlane = dstBase;
                byte* uPlane = planar ? dstBase + width * height : dstBase + width * height;
                byte* vPlane = planar ? uPlane + (width / 2) * (height / 2) : uPlane;

                void ConvertPairRows(int startPair, int endPair)
                {
                    for (int pair = startPair; pair < endPair; pair++)
                    {
                        int y = pair * 2;
                        byte* row0 = srcBase + (long)y * sourcePitch;
                        byte* row1 = row0 + sourcePitch;
                        byte* y0 = yPlane + (long)y * width;
                        byte* y1 = y0 + width;

                        if (planar)
                        {
                            byte* u = uPlane + pair * (width / 2);
                            byte* v = vPlane + pair * (width / 2);
                            for (int x = 0, cx = 0; x < width; x += 2, cx++)
                            {
                                int b00 = row0[0], g00 = row0[1], r00 = row0[2];
                                int b01 = row0[4], g01 = row0[5], r01 = row0[6];
                                int b10 = row1[0], g10 = row1[1], r10 = row1[2];
                                int b11 = row1[4], g11 = row1[5], r11 = row1[6];

                                y0[x] = Clamp(yOffset + ((yR * r00 + yG * g00 + yB * b00) >> 16));
                                y0[x + 1] = Clamp(yOffset + ((yR * r01 + yG * g01 + yB * b01) >> 16));
                                y1[x] = Clamp(yOffset + ((yR * r10 + yG * g10 + yB * b10) >> 16));
                                y1[x + 1] = Clamp(yOffset + ((yR * r11 + yG * g11 + yB * b11) >> 16));

                                int b = (b00 + b01 + b10 + b11) >> 2;
                                int g = (g00 + g01 + g10 + g11) >> 2;
                                int r = (r00 + r01 + r10 + r11) >> 2;

                                u[cx] = Clamp(128 + ((uR * r + uG * g + uB * b) >> 16));
                                v[cx] = Clamp(128 + ((vR * r + vG * g + vB * b) >> 16));

                                row0 += 8;
                                row1 += 8;
                            }
                        }
                        else
                        {
                            byte* uv = uPlane + pair * width;
                            for (int x = 0; x < width; x += 2)
                            {
                                int b00 = row0[0], g00 = row0[1], r00 = row0[2];
                                int b01 = row0[4], g01 = row0[5], r01 = row0[6];
                                int b10 = row1[0], g10 = row1[1], r10 = row1[2];
                                int b11 = row1[4], g11 = row1[5], r11 = row1[6];

                                y0[x] = Clamp(yOffset + ((yR * r00 + yG * g00 + yB * b00) >> 16));
                                y0[x + 1] = Clamp(yOffset + ((yR * r01 + yG * g01 + yB * b01) >> 16));
                                y1[x] = Clamp(yOffset + ((yR * r10 + yG * g10 + yB * b10) >> 16));
                                y1[x + 1] = Clamp(yOffset + ((yR * r11 + yG * g11 + yB * b11) >> 16));

                                int b = (b00 + b01 + b10 + b11) >> 2;
                                int g = (g00 + g01 + g10 + g11) >> 2;
                                int r = (r00 + r01 + r10 + r11) >> 2;

                                uv[x] = Clamp(128 + ((uR * r + uG * g + uB * b) >> 16));
                                uv[x + 1] = Clamp(128 + ((vR * r + vG * g + vB * b) >> 16));

                                row0 += 8;
                                row1 += 8;
                            }
                        }
                    }
                }

                long pixels = (long)width * height;
                if (pixels >= 1024 * 1024 && pairRows > 8)
                {
                    // Cap at 4 workers: past that the per-frame thread-pool
                    // churn buys little, and while a game is running it
                    // steals cores the game needs, which starves capture.
                    int workers = Math.Min(pairRows, Math.Min(4, Math.Max(1, Environment.ProcessorCount)));
                    Parallel.For(0, workers, worker =>
                    {
                        int start = pairRows * worker / workers;
                        int end = pairRows * (worker + 1) / workers;
                        ConvertPairRows(start, end);
                    });
                }
                else
                {
                    ConvertPairRows(0, pairRows);
                }
            }
        }

        private static byte Clamp(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return (byte)value;
        }
    }
}
