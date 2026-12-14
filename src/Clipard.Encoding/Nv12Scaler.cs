using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Clipard.Core.Models;

namespace Clipard.Encoding
{
    /// <summary>
    /// Resamples 4:2:0 frames (NV12 interleaved or I420 planar in, either out)
    /// when the user asks for an output smaller than the capture. Runs on the
    /// export/writer thread, never on the capture callback.
    ///
    /// Sampling is centre-aligned ((out+0.5)*scale-0.5), like OBS's downscale
    /// filters. The previous mapping sampled from the top-left corner, which
    /// shifted the image and smeared one edge.
    /// </summary>
    public static unsafe class Nv12Scaler
    {
        public static void Resize(byte[] source, int sourceWidth, int sourceHeight, byte[] destination, int width, int height)
        {
            Resize(source, sourceWidth, sourceHeight, ColorFormat.NV12,
                destination, width, height, ColorFormat.NV12, DownscaleFilter.Bilinear);
        }

        public static void Resize(byte[] source, int sourceWidth, int sourceHeight, ColorFormat sourceFormat,
            byte[] destination, int width, int height, ColorFormat targetFormat, DownscaleFilter filter)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (width <= 0 || height <= 0 || width % 2 != 0 || height % 2 != 0)
                throw new ArgumentException("Target dimensions must be positive and even.");
            if (sourceWidth <= 0 || sourceHeight <= 0)
                throw new ArgumentException("Source dimensions must be positive.");

            int sourceSize = sourceWidth * sourceHeight * 3 / 2;
            int targetSize = width * height * 3 / 2;
            if (source.Length < sourceSize) throw new ArgumentException("The source is not a full 4:2:0 frame.", nameof(source));
            if (destination.Length < targetSize) throw new ArgumentException("The destination is too small.", nameof(destination));

            bool sameSize = sourceWidth == width && sourceHeight == height;
            if (sameSize && sourceFormat == targetFormat)
            {
                Buffer.BlockCopy(source, 0, destination, 0, sourceSize);
                return;
            }

            // Same size, different chroma layout: this is only an interleave /
            // de-interleave shuffle of the chroma samples, not a resample.
            // Repacking it directly is exact (no quality loss) and far faster
            // than running the weighted resampler 1:1 over every pixel.
            if (sameSize)
            {
                RepackSameSize(source, destination, width, height, sourceFormat);
                return;
            }

            fixed (byte* sourcePointer = source)
            fixed (byte* destinationPointer = destination)
            {
                // The fast 2-tap bilinear path point-samples, which aliases
                // badly when shrinking (each output pixel skips source pixels
                // instead of averaging them) and looks pixelly/jagged. Keep it
                // only for same-or-larger output; every true downscale goes
                // through the scale-aware weighted sampler below.
                bool downscaling = sourceWidth > width || sourceHeight > height;
                if (filter == DownscaleFilter.Bilinear && !sameSize && !downscaling)
                {
                    ResizePlaneBilinear(sourcePointer, sourceWidth, sourceHeight,
                        destinationPointer, width, height);
                    ResizeChromaBilinear(sourcePointer, sourceWidth, sourceHeight, sourceFormat,
                        destinationPointer, width, height, targetFormat);
                    return;
                }

                // Bicubic/Lanczos and every true size change go through the
                // separable weighted sampler. (Same-size format changes were
                // repacked exactly above and never reach here.)
                ResizePlaneWeighted(sourcePointer, sourceWidth, sourceHeight,
                    destinationPointer, width, height, filter);
                ResizeChromaWeighted(sourcePointer, sourceWidth, sourceHeight, sourceFormat,
                    destinationPointer, width, height, targetFormat, filter);
            }
        }

        // Exact chroma-layout shuffle at native size (NV12 <-> I420). Luma is
        // copied verbatim; only the U/V sample ordering changes.
        private static void RepackSameSize(byte[] source, byte[] destination, int width, int height, ColorFormat sourceFormat)
        {
            int ySize = width * height;
            Buffer.BlockCopy(source, 0, destination, 0, ySize);
            int chromaSamples = (width / 2) * (height / 2);
            if (sourceFormat == ColorFormat.NV12)
            {
                // Interleaved UV -> planar U then V.
                for (int i = 0; i < chromaSamples; i++)
                {
                    destination[ySize + i] = source[ySize + i * 2];
                    destination[ySize + chromaSamples + i] = source[ySize + i * 2 + 1];
                }
            }
            else
            {
                // Planar U/V -> interleaved UV.
                for (int i = 0; i < chromaSamples; i++)
                {
                    destination[ySize + i * 2] = source[ySize + i];
                    destination[ySize + i * 2 + 1] = source[ySize + chromaSamples + i];
                }
            }
        }

        // ---- sample accessors -------------------------------------------------

        private static byte ChromaAt(byte* frame, int width, int height, ColorFormat format, int cx, int cy, int component)
        {
            if (format == ColorFormat.I420)
            {
                int chromaWidth = width / 2;
                byte* plane = frame + width * height + component * chromaWidth * (height / 2);
                return plane[cy * chromaWidth + cx];
            }
            byte* uv = frame + width * height + cy * width;
            return uv[cx * 2 + component];
        }

        private static void SetChroma(byte* frame, int width, int height, ColorFormat format, int cx, int cy, int component, byte value)
        {
            if (format == ColorFormat.I420)
            {
                int chromaWidth = width / 2;
                byte* plane = frame + width * height + component * chromaWidth * (height / 2);
                plane[cy * chromaWidth + cx] = value;
                return;
            }
            byte* uv = frame + width * height + cy * width;
            uv[cx * 2 + component] = value;
        }

        private static byte LumaAt(byte* frame, int width, int x, int y) => frame[y * width + x];

        // ---- bilinear (fast integer path) -------------------------------------

        // Axis tables depend only on (source size, target size, filter), yet a
        // recording/export rebuilds them for every frame. Cache them: writers
        // reuse the same tables 60 times a second. Callers only read them.
        private struct AxisKey : IEquatable<AxisKey>
        {
            public readonly int SourceSize;
            public readonly int TargetSize;
            public readonly int Filter;

            public AxisKey(int sourceSize, int targetSize, DownscaleFilter filter)
            {
                SourceSize = sourceSize;
                TargetSize = targetSize;
                Filter = (int)filter;
            }

            public bool Equals(AxisKey other)
            {
                return SourceSize == other.SourceSize && TargetSize == other.TargetSize && Filter == other.Filter;
            }

            public override bool Equals(object obj)
            {
                return obj is AxisKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked { return (SourceSize * 397) ^ (TargetSize * 31) ^ Filter; }
            }
        }

        private sealed class BilinearAxis
        {
            public int[] First;
            public int[] Weight;
        }

        private static readonly ConcurrentDictionary<AxisKey, BilinearAxis> BilinearCache =
            new ConcurrentDictionary<AxisKey, BilinearAxis>();

        private static void AxisBilinear(int sourceSize, int targetSize, out int[] first, out int[] weight)
        {
            var axis = BilinearCache.GetOrAdd(new AxisKey(sourceSize, targetSize, DownscaleFilter.Bilinear),
                key => BuildBilinearAxis(key.SourceSize, key.TargetSize));
            first = axis.First;
            weight = axis.Weight;
        }

        private static BilinearAxis BuildBilinearAxis(int sourceSize, int targetSize)
        {
            var first = new int[targetSize];
            var weight = new int[targetSize];
            for (int i = 0; i < targetSize; i++)
            {
                double c = (i + 0.5) * sourceSize / targetSize - 0.5;
                int s0 = (int)Math.Floor(c);
                double f = c - s0;
                if (s0 < 0) { s0 = 0; f = 0; }
                if (s0 > sourceSize - 2) { s0 = Math.Max(0, sourceSize - 2); if (sourceSize > 1 && c > sourceSize - 1) f = 1; }
                first[i] = s0;
                weight[i] = (int)Math.Round(f * 256);
            }
            return new BilinearAxis { First = first, Weight = weight };
        }

        private static void ResizePlaneBilinear(byte* source, int sw, int sh, byte* destination, int w, int h)
        {
            AxisBilinear(sw, w, out int[] xs, out int[] xw);
            AxisBilinear(sh, h, out int[] ys, out int[] yw);
            for (int y = 0; y < h; y++)
            {
                int sy0 = ys[y], wy = yw[y];
                int sy1 = Math.Min(sh - 1, sy0 + 1);
                byte* src0 = source + sy0 * sw;
                byte* src1 = source + sy1 * sw;
                byte* outRow = destination + y * w;
                for (int x = 0; x < w; x++)
                {
                    int sx0 = xs[x], wx = xw[x];
                    int sx1 = Math.Min(sw - 1, sx0 + 1);
                    int top = src0[sx0] * (256 - wx) + src0[sx1] * wx;
                    int bottom = src1[sx0] * (256 - wx) + src1[sx1] * wx;
                    outRow[x] = (byte)((top * (256 - wy) + bottom * wy) >> 16);
                }
            }
        }

        private static void ResizeChromaBilinear(byte* source, int sw, int sh, ColorFormat sourceFormat,
            byte* destination, int w, int h, ColorFormat targetFormat)
        {
            int scw = sw / 2, sch = sh / 2, tcw = w / 2, tch = h / 2;
            AxisBilinear(scw, tcw, out int[] xs, out int[] xw);
            AxisBilinear(sch, tch, out int[] ys, out int[] yw);
            for (int component = 0; component < 2; component++)
            {
                for (int y = 0; y < tch; y++)
                {
                    int sy0 = ys[y], wy = yw[y];
                    int sy1 = Math.Min(sch - 1, sy0 + 1);
                    for (int x = 0; x < tcw; x++)
                    {
                        int sx0 = xs[x], wx = xw[x];
                        int sx1 = Math.Min(scw - 1, sx0 + 1);
                        int top = ChromaAt(source, sw, sh, sourceFormat, sx0, sy0, component) * (256 - wx)
                                + ChromaAt(source, sw, sh, sourceFormat, sx1, sy0, component) * wx;
                        int bottom = ChromaAt(source, sw, sh, sourceFormat, sx0, sy1, component) * (256 - wx)
                                   + ChromaAt(source, sw, sh, sourceFormat, sx1, sy1, component) * wx;
                        SetChroma(destination, w, h, targetFormat, x, y, component,
                            (byte)((top * (256 - wy) + bottom * wy) >> 16));
                    }
                }
            }
        }

        // ---- weighted sampler (bilinear / bicubic / lanczos) ------------------
        //
        // OBS-style downscale filters widen with the shrink factor: a 1080p ->
        // 720p resize averages/weights every source pixel an output pixel
        // covers, instead of point-sampling a fixed 2- or 4-tap kernel and
        // skipping the rest. Point sampling is what made reduced sizes look
        // aliased and pixelly. Tap count grows with the ratio, capped so a
        // huge shrink (e.g. 4K -> 480p) stays affordable on the writer thread;
        // weights are normalised per sample, so truncation only softens the
        // kernel tails slightly.
        private const int MaxTapsPerAxis = 12;

        private static double Kernel(DownscaleFilter filter, double scaledDistance)
        {
            double x = Math.Abs(scaledDistance);
            if (filter == DownscaleFilter.Bilinear)
            {
                return x < 1.0 ? 1.0 - x : 0.0;
            }
            if (filter == DownscaleFilter.Lanczos)
            {
                if (x < 1e-6) return 1.0;
                if (x >= 2.0) return 0.0;
                double pix = Math.PI * x;
                return (Math.Sin(pix) / pix) * (Math.Sin(pix / 2) / (pix / 2));
            }
            // Catmull-Rom bicubic.
            double x2 = x * x, x3 = x2 * x;
            if (x < 1) return 1.5 * x3 - 2.5 * x2 + 1;
            if (x < 2) return -0.5 * x3 + 2.5 * x2 - 4 * x + 2;
            return 0;
        }

        private static double KernelSupport(DownscaleFilter filter)
        {
            return filter == DownscaleFilter.Bilinear ? 1.0 : 2.0;
        }

        // Scale-aware taps per output sample, cached and converted to fixed
        // point (weights sum to 256) so the per-pixel path is plain integer
        // multiply-add. Arrays use a fixed stride of MaxTapsPerAxis;
        // Counts[i] says how many leading taps are live.
        private sealed class WeightedAxis
        {
            public int[] Indices;
            public int[] Weights;
            public int[] Counts;
        }

        private static readonly ConcurrentDictionary<AxisKey, WeightedAxis> WeightedCache =
            new ConcurrentDictionary<AxisKey, WeightedAxis>();

        private static WeightedAxis AxisWeighted(int sourceSize, int targetSize, DownscaleFilter filter)
        {
            return WeightedCache.GetOrAdd(new AxisKey(sourceSize, targetSize, filter),
                key => BuildWeightedAxis(key.SourceSize, key.TargetSize, filter));
        }

        private static WeightedAxis BuildWeightedAxis(int sourceSize, int targetSize, DownscaleFilter filter)
        {
            int stride = MaxTapsPerAxis;
            var indices = new int[targetSize * stride];
            var weights = new int[targetSize * stride];
            var counts = new int[targetSize];

            double scale = targetSize > 0 ? (double)sourceSize / targetSize : 1.0;
            double filterScale = Math.Max(1.0, scale);
            double halfSupport = KernelSupport(filter) * filterScale;

            for (int i = 0; i < targetSize; i++)
            {
                double c = (i + 0.5) * sourceSize / targetSize - 0.5;
                int first = (int)Math.Floor(c - halfSupport);
                int last = (int)Math.Ceiling(c + halfSupport);
                int wanted = last - first + 1;
                if (wanted > stride)
                {
                    // Keep the strongest taps around the centre of the kernel.
                    int centre = (int)Math.Round(c);
                    first = centre - stride / 2;
                    last = first + stride - 1;
                    wanted = stride;
                }

                double sum = 0;
                var raw = new double[wanted];
                for (int t = 0; t < wanted; t++)
                {
                    int sx = first + t;
                    double wt = Kernel(filter, (c - sx) / filterScale);
                    raw[t] = wt;
                    sum += wt;
                }
                counts[i] = wanted;
                if (Math.Abs(sum) < 1e-9) { raw[wanted / 2] = 1; sum = 1; }

                int intSum = 0, maxTap = 0;
                for (int t = 0; t < wanted; t++)
                {
                    int sx = first + t;
                    indices[i * stride + t] = Math.Max(0, Math.Min(sourceSize - 1, sx));
                    int w = (int)Math.Round(raw[t] / sum * 256.0);
                    weights[i * stride + t] = w;
                    intSum += w;
                    if (Math.Abs(w) > Math.Abs(weights[i * stride + maxTap])) maxTap = t;
                }
                // Absorb rounding into the strongest tap so weights sum to 256.
                weights[i * stride + maxTap] += 256 - intSum;
            }

            return new WeightedAxis { Indices = indices, Weights = weights, Counts = counts };
        }

        // Reusable separable intermediate (one per thread, grown on demand):
        // a full resize needs a single short buffer, not a fresh allocation
        // per frame.
        private static readonly ThreadLocal<short[]> ScratchBuffer = new ThreadLocal<short[]>(() => new short[1024]);

        private static short[] RentScratch(int needed)
        {
            var buffer = ScratchBuffer.Value;
            if (buffer.Length < needed)
            {
                buffer = new short[needed];
                ScratchBuffer.Value = buffer;
            }
            return buffer;
        }

        private static byte ClampRounded(int scaled)
        {
            int v = (scaled + 128) >> 8;
            if (v < 0) return 0;
            if (v > 255) return 255;
            return (byte)v;
        }

        // Separable two-pass resize: horizontal into a reused short buffer,
        // then vertical into the destination. Cost is
        // (srcH*dstW*tapsX + dstH*dstW*tapsY) integer ops instead of the
        // dstW*dstH*tapsX*tapsY product of a one-pass kernel — the same
        // scale-aware quality at a fraction of the time.
        private static void ResizePlaneWeighted(byte* source, int sw, int sh, byte* destination, int w, int h, DownscaleFilter filter)
        {
            var xa = AxisWeighted(sw, w, filter);
            var ya = AxisWeighted(sh, h, filter);
            int stride = MaxTapsPerAxis;
            var tmp = RentScratch(sh * w);
            // Pin via handles and capture IntPtrs: fixed locals cannot be used
            // inside the parallel row functions below.
            var handles = new[]
            {
                GCHandle.Alloc(tmp, GCHandleType.Pinned),
                GCHandle.Alloc(xa.Indices, GCHandleType.Pinned),
                GCHandle.Alloc(xa.Weights, GCHandleType.Pinned),
                GCHandle.Alloc(xa.Counts, GCHandleType.Pinned),
                GCHandle.Alloc(ya.Indices, GCHandleType.Pinned),
                GCHandle.Alloc(ya.Weights, GCHandleType.Pinned),
                GCHandle.Alloc(ya.Counts, GCHandleType.Pinned)
            };
            try
            {
                IntPtr tmpA = handles[0].AddrOfPinnedObject();
                IntPtr xIdxA = handles[1].AddrOfPinnedObject();
                IntPtr xWtsA = handles[2].AddrOfPinnedObject();
                IntPtr xCntA = handles[3].AddrOfPinnedObject();
                IntPtr yIdxA = handles[4].AddrOfPinnedObject();
                IntPtr yWtsA = handles[5].AddrOfPinnedObject();
                IntPtr yCntA = handles[6].AddrOfPinnedObject();

                // Rows are independent in each pass, and a 1080p-class resize
                // is several million multiply-adds: spread rows over cores
                // (like BGRA conversion) so a downscale stays well inside a
                // frame budget. Small frames run plain single-threaded.
                bool parallel = (long)sw * sh >= 512 * 1024;

                void HorizontalRow(int y)
                {
                    short* tmpPtr = (short*)tmpA;
                    int* xIdx = (int*)xIdxA;
                    int* xWts = (int*)xWtsA;
                    int* xCnt = (int*)xCntA;
                    byte* srcRow = source + y * sw;
                    short* tmpRow = tmpPtr + y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int acc = 0;
                        int count = xCnt[x];
                        int baseIdx = x * stride;
                        for (int t = 0; t < count; t++)
                        {
                            int wt = xWts[baseIdx + t];
                            if (wt != 0) acc += srcRow[xIdx[baseIdx + t]] * wt;
                        }
                        tmpRow[x] = (short)((acc + 128) >> 8);
                    }
                }

                void VerticalRow(int y)
                {
                    short* tmpPtr = (short*)tmpA;
                    int* yIdx = (int*)yIdxA;
                    int* yWts = (int*)yWtsA;
                    int* yCnt = (int*)yCntA;
                    byte* outRow = destination + y * w;
                    int count = yCnt[y];
                    int baseIdx = y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        int acc = 0;
                        for (int t = 0; t < count; t++)
                        {
                            int wt = yWts[baseIdx + t];
                            if (wt != 0) acc += tmpPtr[yIdx[baseIdx + t] * w + x] * wt;
                        }
                        outRow[x] = ClampRounded(acc);
                    }
                }

                if (parallel)
                {
                    Parallel.For(0, sh, HorizontalRow);
                    Parallel.For(0, h, VerticalRow);
                }
                else
                {
                    for (int y = 0; y < sh; y++) HorizontalRow(y);
                    for (int y = 0; y < h; y++) VerticalRow(y);
                }
            }
            finally
            {
                foreach (var handle in handles) handle.Free();
            }
        }

        private static void ResizeChromaWeighted(byte* source, int sw, int sh, ColorFormat sourceFormat,
            byte* destination, int w, int h, ColorFormat targetFormat, DownscaleFilter filter)
        {
            int scw = sw / 2, sch = sh / 2, tcw = w / 2, tch = h / 2;
            var xa = AxisWeighted(scw, tcw, filter);
            var ya = AxisWeighted(sch, tch, filter);
            int stride = MaxTapsPerAxis;
            var tmp = RentScratch(sch * tcw);
            var tmpHandle = GCHandle.Alloc(tmp, GCHandleType.Pinned);
            try
            {
                IntPtr tmpA = tmpHandle.AddrOfPinnedObject();
                bool parallel = (long)sw * sh >= 512 * 1024;
                for (int component = 0; component < 2; component++)
                {
                    int comp = component;

                    void HorizontalChromaRow(int y)
                    {
                        short* tmpPtr = (short*)tmpA;
                        short* tmpRow = tmpPtr + y * tcw;
                        for (int x = 0; x < tcw; x++)
                        {
                            int acc = 0;
                            int count = xa.Counts[x];
                            int baseIdx = x * stride;
                            for (int t = 0; t < count; t++)
                            {
                                int wt = xa.Weights[baseIdx + t];
                                if (wt != 0) acc += ChromaAt(source, sw, sh, sourceFormat, xa.Indices[baseIdx + t], y, comp) * wt;
                            }
                            tmpRow[x] = (short)((acc + 128) >> 8);
                        }
                    }

                    void VerticalChromaRow(int y)
                    {
                        short* tmpPtr = (short*)tmpA;
                        int count = ya.Counts[y];
                        int baseIdx = y * stride;
                        for (int x = 0; x < tcw; x++)
                        {
                            int acc = 0;
                            for (int t = 0; t < count; t++)
                            {
                                int wt = ya.Weights[baseIdx + t];
                                if (wt != 0) acc += tmpPtr[ya.Indices[baseIdx + t] * tcw + x] * wt;
                            }
                            SetChroma(destination, w, h, targetFormat, x, y, comp, ClampRounded(acc));
                        }
                    }

                    if (parallel)
                    {
                        Parallel.For(0, sch, HorizontalChromaRow);
                        Parallel.For(0, tch, VerticalChromaRow);
                    }
                    else
                    {
                        for (int y = 0; y < sch; y++) HorizontalChromaRow(y);
                        for (int y = 0; y < tch; y++) VerticalChromaRow(y);
                    }
                }
            }
            finally
            {
                tmpHandle.Free();
            }
        }
    }
}
