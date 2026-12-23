using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace SmarterCombatAI.Brain
{
    /// <summary>Matrix and vector projections for the actor and win predictor.</summary>
    internal static class LinearKernel
    {
        // The SIMD kernels read panels of 32 outputs, optionally followed by 16.
        // MatVec handles the remaining outputs using the original row-major weights.
        public static float[] PackWeights(float[] weight, int inDim, int outDim)
        {
            const int panelWidth = 16;
            if (weight == null || inDim <= 0 || outDim < panelWidth)
            {
                return null;
            }

            int columns = outDim - outDim % panelWidth;
            var packed = new float[columns * inDim];
            int output = 0;
            for (int first = 0; first < columns; first += 2 * panelWidth)
            {
                int width = Math.Min(2 * panelWidth, columns - first);
                for (int input = 0; input < inDim; input++)
                {
                    for (int j = 0; j < width; j++)
                    {
                        packed[output++] = weight[(first + j) * inDim + input];
                    }
                }
            }
            return packed;
        }

        /// <summary>
        /// y = x W^T + b for <paramref name="rows"/> rows: x row r at xOffset + r * xStride, y row r at
        /// yOffset + r * yStride (W row-major [Out, In]).
        /// </summary>
        public static unsafe void Apply(float[] x, int xOffset, int xStride, LinearParams p, float[] y, int yOffset,
            int yStride, int rows)
        {
            if (rows <= 0)
            {
                return;
            }

            int inDim = p.In;
            int outDim = p.Out;
            NetworkMath.CheckRange(x, xOffset, (rows - 1) * xStride + inDim);
            NetworkMath.CheckRange(y, yOffset, (rows - 1) * yStride + outDim);

            if (rows >= 2 && p.PackedWeight != null)
            {
                fixed (float* px = x, ppw = p.PackedWeight, pw = p.Weight, pb = p.Bias, py = y)
                {
                    GemmPacked(px + xOffset, xStride, ppw, pw, pb, py + yOffset, yStride, rows, inDim, outDim);
                }

                return;
            }

            fixed (float* px = x, pw = p.Weight, pb = p.Bias, py = y)
            {
                for (int r = 0; r < rows; r++)
                {
                    MatVec(px + xOffset + r * xStride, pw, inDim, inDim, outDim, pb, py + yOffset + r * yStride);
                }
            }
        }

        /// <summary>
        /// One part of a linear layer's inputs: y[o] = sum over i &lt; d of W[o, columnOffset + i] x[i], with no
        /// bias, for the d = p.Out outputs.
        /// </summary>
        public static unsafe void ApplyPart(float[] x, int xOffset, LinearParams p, int columnOffset, float[] y, int yOffset)
        {
            int inDim = p.Out;
            if (columnOffset < 0 || columnOffset + inDim > p.In)
            {
                throw new ArgumentOutOfRangeException(nameof(columnOffset));
            }

            NetworkMath.CheckRange(x, xOffset, inDim);
            NetworkMath.CheckRange(y, yOffset, p.Out);
            fixed (float* px = x, pw = p.Weight, py = y)
            {
                MatVec(px + xOffset, pw + columnOffset, p.In, inDim, p.Out, null, py + yOffset);
            }
        }

        private static unsafe void GemmPacked(float* x, int xStride, float* packedW, float* rawW, float* bias,
            float* y, int yStride, int rows, int inDim, int outDim)
        {
            int panels32 = outDim >> 5;
            bool hasPanel16 = (outDim & 16) != 0;
            int panel32Stride = inDim << 5;
            float* panel16Ptr = packedW + panels32 * panel32Stride;

            if (Avx512F.IsSupported)
            {
                for (int p = 0; p < panels32; p++)
                {
                    int col = p << 5;
                    float* pw = packedW + p * panel32Stride;
                    Vector512<float> b0 = bias != null ? Vector512.Load(bias + col) : Vector512<float>.Zero;
                    Vector512<float> b1 = bias != null ? Vector512.Load(bias + col + 16) : Vector512<float>.Zero;

                    int r = 0;
                    for (; r + 8 <= rows; r += 8)
                    {
                        float* x0 = x + r * xStride;
                        float* x1 = x0 + xStride;
                        float* x2 = x1 + xStride;
                        float* x3 = x2 + xStride;
                        float* x4 = x3 + xStride;
                        float* x5 = x4 + xStride;
                        float* x6 = x5 + xStride;
                        float* x7 = x6 + xStride;

                        Vector512<float> c00 = Vector512<float>.Zero, c01 = Vector512<float>.Zero;
                        Vector512<float> c10 = Vector512<float>.Zero, c11 = Vector512<float>.Zero;
                        Vector512<float> c20 = Vector512<float>.Zero, c21 = Vector512<float>.Zero;
                        Vector512<float> c30 = Vector512<float>.Zero, c31 = Vector512<float>.Zero;
                        Vector512<float> c40 = Vector512<float>.Zero, c41 = Vector512<float>.Zero;
                        Vector512<float> c50 = Vector512<float>.Zero, c51 = Vector512<float>.Zero;
                        Vector512<float> c60 = Vector512<float>.Zero, c61 = Vector512<float>.Zero;
                        Vector512<float> c70 = Vector512<float>.Zero, c71 = Vector512<float>.Zero;

                        float* wp = pw;
                        for (int k = 0; k < inDim; k++)
                        {
                            Vector512<float> w0 = Vector512.Load(wp);
                            Vector512<float> w1 = Vector512.Load(wp + 16);
                            wp += 32;

                            Vector512<float> a0 = Vector512.Create(x0[k]);
                            c00 = Avx512F.FusedMultiplyAdd(a0, w0, c00);
                            c01 = Avx512F.FusedMultiplyAdd(a0, w1, c01);

                            Vector512<float> a1 = Vector512.Create(x1[k]);
                            c10 = Avx512F.FusedMultiplyAdd(a1, w0, c10);
                            c11 = Avx512F.FusedMultiplyAdd(a1, w1, c11);

                            Vector512<float> a2 = Vector512.Create(x2[k]);
                            c20 = Avx512F.FusedMultiplyAdd(a2, w0, c20);
                            c21 = Avx512F.FusedMultiplyAdd(a2, w1, c21);

                            Vector512<float> a3 = Vector512.Create(x3[k]);
                            c30 = Avx512F.FusedMultiplyAdd(a3, w0, c30);
                            c31 = Avx512F.FusedMultiplyAdd(a3, w1, c31);

                            Vector512<float> a4 = Vector512.Create(x4[k]);
                            c40 = Avx512F.FusedMultiplyAdd(a4, w0, c40);
                            c41 = Avx512F.FusedMultiplyAdd(a4, w1, c41);

                            Vector512<float> a5 = Vector512.Create(x5[k]);
                            c50 = Avx512F.FusedMultiplyAdd(a5, w0, c50);
                            c51 = Avx512F.FusedMultiplyAdd(a5, w1, c51);

                            Vector512<float> a6 = Vector512.Create(x6[k]);
                            c60 = Avx512F.FusedMultiplyAdd(a6, w0, c60);
                            c61 = Avx512F.FusedMultiplyAdd(a6, w1, c61);

                            Vector512<float> a7 = Vector512.Create(x7[k]);
                            c70 = Avx512F.FusedMultiplyAdd(a7, w0, c70);
                            c71 = Avx512F.FusedMultiplyAdd(a7, w1, c71);
                        }

                        float* y0 = y + r * yStride + col;
                        Vector512.Store(Avx512F.Add(c00, b0), y0);
                        Vector512.Store(Avx512F.Add(c01, b1), y0 + 16);
                        float* y1 = y0 + yStride;
                        Vector512.Store(Avx512F.Add(c10, b0), y1);
                        Vector512.Store(Avx512F.Add(c11, b1), y1 + 16);
                        float* y2 = y1 + yStride;
                        Vector512.Store(Avx512F.Add(c20, b0), y2);
                        Vector512.Store(Avx512F.Add(c21, b1), y2 + 16);
                        float* y3 = y2 + yStride;
                        Vector512.Store(Avx512F.Add(c30, b0), y3);
                        Vector512.Store(Avx512F.Add(c31, b1), y3 + 16);
                        float* y4 = y3 + yStride;
                        Vector512.Store(Avx512F.Add(c40, b0), y4);
                        Vector512.Store(Avx512F.Add(c41, b1), y4 + 16);
                        float* y5 = y4 + yStride;
                        Vector512.Store(Avx512F.Add(c50, b0), y5);
                        Vector512.Store(Avx512F.Add(c51, b1), y5 + 16);
                        float* y6 = y5 + yStride;
                        Vector512.Store(Avx512F.Add(c60, b0), y6);
                        Vector512.Store(Avx512F.Add(c61, b1), y6 + 16);
                        float* y7 = y6 + yStride;
                        Vector512.Store(Avx512F.Add(c70, b0), y7);
                        Vector512.Store(Avx512F.Add(c71, b1), y7 + 16);
                    }

                    for (; r + 4 <= rows; r += 4)
                    {
                        float* x0 = x + r * xStride;
                        float* x1 = x0 + xStride;
                        float* x2 = x1 + xStride;
                        float* x3 = x2 + xStride;
                        Vector512<float> c00 = Vector512<float>.Zero, c01 = Vector512<float>.Zero;
                        Vector512<float> c10 = Vector512<float>.Zero, c11 = Vector512<float>.Zero;
                        Vector512<float> c20 = Vector512<float>.Zero, c21 = Vector512<float>.Zero;
                        Vector512<float> c30 = Vector512<float>.Zero, c31 = Vector512<float>.Zero;
                        float* wp = pw;
                        for (int k = 0; k < inDim; k++)
                        {
                            Vector512<float> w0 = Vector512.Load(wp);
                            Vector512<float> w1 = Vector512.Load(wp + 16);
                            wp += 32;

                            Vector512<float> a0 = Vector512.Create(x0[k]);
                            c00 = Avx512F.FusedMultiplyAdd(a0, w0, c00);
                            c01 = Avx512F.FusedMultiplyAdd(a0, w1, c01);

                            Vector512<float> a1 = Vector512.Create(x1[k]);
                            c10 = Avx512F.FusedMultiplyAdd(a1, w0, c10);
                            c11 = Avx512F.FusedMultiplyAdd(a1, w1, c11);

                            Vector512<float> a2 = Vector512.Create(x2[k]);
                            c20 = Avx512F.FusedMultiplyAdd(a2, w0, c20);
                            c21 = Avx512F.FusedMultiplyAdd(a2, w1, c21);

                            Vector512<float> a3 = Vector512.Create(x3[k]);
                            c30 = Avx512F.FusedMultiplyAdd(a3, w0, c30);
                            c31 = Avx512F.FusedMultiplyAdd(a3, w1, c31);
                        }

                        float* y0 = y + r * yStride + col;
                        Vector512.Store(Avx512F.Add(c00, b0), y0);
                        Vector512.Store(Avx512F.Add(c01, b1), y0 + 16);
                        float* y1 = y0 + yStride;
                        Vector512.Store(Avx512F.Add(c10, b0), y1);
                        Vector512.Store(Avx512F.Add(c11, b1), y1 + 16);
                        float* y2 = y1 + yStride;
                        Vector512.Store(Avx512F.Add(c20, b0), y2);
                        Vector512.Store(Avx512F.Add(c21, b1), y2 + 16);
                        float* y3 = y2 + yStride;
                        Vector512.Store(Avx512F.Add(c30, b0), y3);
                        Vector512.Store(Avx512F.Add(c31, b1), y3 + 16);
                    }

                    for (; r < rows; r++)
                    {
                        float* x0 = x + r * xStride;
                        Vector512<float> c00 = Vector512<float>.Zero, c01 = Vector512<float>.Zero;
                        float* wp = pw;
                        for (int k = 0; k < inDim; k++)
                        {
                            Vector512<float> a0 = Vector512.Create(x0[k]);
                            c00 = Avx512F.FusedMultiplyAdd(a0, Vector512.Load(wp), c00);
                            c01 = Avx512F.FusedMultiplyAdd(a0, Vector512.Load(wp + 16), c01);
                            wp += 32;
                        }

                        float* y0 = y + r * yStride + col;
                        Vector512.Store(Avx512F.Add(c00, b0), y0);
                        Vector512.Store(Avx512F.Add(c01, b1), y0 + 16);
                    }
                }

                if (hasPanel16)
                {
                    int col = panels32 << 5;
                    Vector512<float> b0 = bias != null ? Vector512.Load(bias + col) : Vector512<float>.Zero;
                    int r = 0;
                    for (; r + 4 <= rows; r += 4)
                    {
                        float* x0 = x + r * xStride;
                        float* x1 = x0 + xStride;
                        float* x2 = x1 + xStride;
                        float* x3 = x2 + xStride;
                        Vector512<float> c0 = Vector512<float>.Zero, c1 = Vector512<float>.Zero;
                        Vector512<float> c2 = Vector512<float>.Zero, c3 = Vector512<float>.Zero;
                        float* wp = panel16Ptr;
                        for (int k = 0; k < inDim; k++)
                        {
                            Vector512<float> w0 = Vector512.Load(wp);
                            wp += 16;
                            c0 = Avx512F.FusedMultiplyAdd(Vector512.Create(x0[k]), w0, c0);
                            c1 = Avx512F.FusedMultiplyAdd(Vector512.Create(x1[k]), w0, c1);
                            c2 = Avx512F.FusedMultiplyAdd(Vector512.Create(x2[k]), w0, c2);
                            c3 = Avx512F.FusedMultiplyAdd(Vector512.Create(x3[k]), w0, c3);
                        }

                        float* y0 = y + r * yStride + col;
                        Vector512.Store(Avx512F.Add(c0, b0), y0);
                        Vector512.Store(Avx512F.Add(c1, b0), y0 + yStride);
                        Vector512.Store(Avx512F.Add(c2, b0), y0 + 2 * yStride);
                        Vector512.Store(Avx512F.Add(c3, b0), y0 + 3 * yStride);
                    }

                    for (; r < rows; r++)
                    {
                        float* x0 = x + r * xStride;
                        Vector512<float> c0 = Vector512<float>.Zero;
                        float* wp = panel16Ptr;
                        for (int k = 0; k < inDim; k++)
                        {
                            c0 = Avx512F.FusedMultiplyAdd(Vector512.Create(x0[k]), Vector512.Load(wp), c0);
                            wp += 16;
                        }

                        Vector512.Store(Avx512F.Add(c0, b0), y + r * yStride + col);
                    }
                }
            }
            else if (Avx2.IsSupported && Fma.IsSupported)
            {
                for (int p = 0; p < panels32; p++)
                {
                    int col = p << 5;
                    float* pw = packedW + p * panel32Stride;
                    GemmAvx2Strip16(x, xStride, pw, 32, bias, col, y, yStride, rows, inDim);
                    GemmAvx2Strip16(x, xStride, pw + 16, 32, bias, col + 16, y, yStride, rows, inDim);
                }

                if (hasPanel16)
                {
                    GemmAvx2Strip16(x, xStride, panel16Ptr, 16, bias, panels32 << 5, y, yStride, rows, inDim);
                }
            }
            else
            {
                int packedCols = (panels32 << 5) + (hasPanel16 ? 16 : 0);
                for (int r = 0; r < rows; r++)
                {
                    MatVec(x + r * xStride, rawW, inDim, inDim, packedCols, bias, y + r * yStride);
                }
            }

            int tailCol = (panels32 << 5) + (hasPanel16 ? 16 : 0);
            if (tailCol < outDim)
            {
                int tailCount = outDim - tailCol;
                float* tailW = rawW + tailCol * inDim;
                float* tailBias = bias != null ? bias + tailCol : null;
                for (int r = 0; r < rows; r++)
                {
                    MatVec(x + r * xStride, tailW, inDim, inDim, tailCount, tailBias, y + r * yStride + tailCol);
                }
            }
        }

        private static unsafe void GemmAvx2Strip16(float* x, int xStride, float* pw, int wStep, float* bias, int col,
            float* y, int yStride, int rows, int inDim)
        {
            Vector256<float> b0 = bias != null ? Vector256.Load(bias + col) : Vector256<float>.Zero;
            Vector256<float> b1 = bias != null ? Vector256.Load(bias + col + 8) : Vector256<float>.Zero;

            int r = 0;
            for (; r + 4 <= rows; r += 4)
            {
                float* x0 = x + r * xStride;
                float* x1 = x0 + xStride;
                float* x2 = x1 + xStride;
                float* x3 = x2 + xStride;

                Vector256<float> c00 = Vector256<float>.Zero, c01 = Vector256<float>.Zero;
                Vector256<float> c10 = Vector256<float>.Zero, c11 = Vector256<float>.Zero;
                Vector256<float> c20 = Vector256<float>.Zero, c21 = Vector256<float>.Zero;
                Vector256<float> c30 = Vector256<float>.Zero, c31 = Vector256<float>.Zero;

                float* wp = pw;
                for (int k = 0; k < inDim; k++)
                {
                    Vector256<float> w0 = Vector256.Load(wp);
                    Vector256<float> w1 = Vector256.Load(wp + 8);
                    wp += wStep;

                    Vector256<float> a0 = Vector256.Create(x0[k]);
                    c00 = Fma.MultiplyAdd(a0, w0, c00);
                    c01 = Fma.MultiplyAdd(a0, w1, c01);

                    Vector256<float> a1 = Vector256.Create(x1[k]);
                    c10 = Fma.MultiplyAdd(a1, w0, c10);
                    c11 = Fma.MultiplyAdd(a1, w1, c11);

                    Vector256<float> a2 = Vector256.Create(x2[k]);
                    c20 = Fma.MultiplyAdd(a2, w0, c20);
                    c21 = Fma.MultiplyAdd(a2, w1, c21);

                    Vector256<float> a3 = Vector256.Create(x3[k]);
                    c30 = Fma.MultiplyAdd(a3, w0, c30);
                    c31 = Fma.MultiplyAdd(a3, w1, c31);
                }

                float* y0 = y + r * yStride + col;
                Vector256.Store(Avx.Add(c00, b0), y0);
                Vector256.Store(Avx.Add(c01, b1), y0 + 8);
                float* y1 = y0 + yStride;
                Vector256.Store(Avx.Add(c10, b0), y1);
                Vector256.Store(Avx.Add(c11, b1), y1 + 8);
                float* y2 = y1 + yStride;
                Vector256.Store(Avx.Add(c20, b0), y2);
                Vector256.Store(Avx.Add(c21, b1), y2 + 8);
                float* y3 = y2 + yStride;
                Vector256.Store(Avx.Add(c30, b0), y3);
                Vector256.Store(Avx.Add(c31, b1), y3 + 8);
            }

            for (; r < rows; r++)
            {
                float* x0 = x + r * xStride;
                Vector256<float> c00 = Vector256<float>.Zero, c01 = Vector256<float>.Zero;
                float* wp = pw;
                for (int k = 0; k < inDim; k++)
                {
                    Vector256<float> a0 = Vector256.Create(x0[k]);
                    c00 = Fma.MultiplyAdd(a0, Vector256.Load(wp), c00);
                    c01 = Fma.MultiplyAdd(a0, Vector256.Load(wp + 8), c01);
                    wp += wStep;
                }

                float* y0 = y + r * yStride + col;
                Vector256.Store(Avx.Add(c00, b0), y0);
                Vector256.Store(Avx.Add(c01, b1), y0 + 8);
            }
        }

        // Reuse each input vector across four output rows. Uses AVX-512F / AVX2+FMA with scalar tail.
        private static unsafe void MatVec(float* x, float* w, int rowLength, int inDim, int outDim, float* bias, float* y)
        {
            int o = 0;
            if (Avx512F.IsSupported && inDim >= 16)
            {
                int vectorEnd = inDim & ~15;
                for (; o + 4 <= outDim; o += 4)
                {
                    float* w0 = w + o * rowLength;
                    float* w1 = w0 + rowLength;
                    float* w2 = w1 + rowLength;
                    float* w3 = w2 + rowLength;
                    Vector512<float> s0 = Vector512<float>.Zero;
                    Vector512<float> s1 = Vector512<float>.Zero;
                    Vector512<float> s2 = Vector512<float>.Zero;
                    Vector512<float> s3 = Vector512<float>.Zero;
                    for (int i = 0; i < vectorEnd; i += 16)
                    {
                        Vector512<float> input = Vector512.Load(x + i);
                        s0 = Avx512F.FusedMultiplyAdd(input, Vector512.Load(w0 + i), s0);
                        s1 = Avx512F.FusedMultiplyAdd(input, Vector512.Load(w1 + i), s1);
                        s2 = Avx512F.FusedMultiplyAdd(input, Vector512.Load(w2 + i), s2);
                        s3 = Avx512F.FusedMultiplyAdd(input, Vector512.Load(w3 + i), s3);
                    }

                    float t0 = Vector512.Sum(s0);
                    float t1 = Vector512.Sum(s1);
                    float t2 = Vector512.Sum(s2);
                    float t3 = Vector512.Sum(s3);
                    for (int i = vectorEnd; i < inDim; i++)
                    {
                        float xi = x[i];
                        t0 += xi * w0[i];
                        t1 += xi * w1[i];
                        t2 += xi * w2[i];
                        t3 += xi * w3[i];
                    }

                    if (bias != null)
                    {
                        t0 += bias[o];
                        t1 += bias[o + 1];
                        t2 += bias[o + 2];
                        t3 += bias[o + 3];
                    }

                    y[o] = t0;
                    y[o + 1] = t1;
                    y[o + 2] = t2;
                    y[o + 3] = t3;
                }
            }
            else if (Avx2.IsSupported && Fma.IsSupported && inDim >= 8)
            {
                int vectorEnd = inDim & ~7;
                for (; o + 4 <= outDim; o += 4)
                {
                    float* w0 = w + o * rowLength;
                    float* w1 = w0 + rowLength;
                    float* w2 = w1 + rowLength;
                    float* w3 = w2 + rowLength;
                    Vector256<float> s0 = Vector256<float>.Zero;
                    Vector256<float> s1 = Vector256<float>.Zero;
                    Vector256<float> s2 = Vector256<float>.Zero;
                    Vector256<float> s3 = Vector256<float>.Zero;
                    for (int i = 0; i < vectorEnd; i += 8)
                    {
                        Vector256<float> input = Vector256.Load(x + i);
                        s0 = Fma.MultiplyAdd(input, Vector256.Load(w0 + i), s0);
                        s1 = Fma.MultiplyAdd(input, Vector256.Load(w1 + i), s1);
                        s2 = Fma.MultiplyAdd(input, Vector256.Load(w2 + i), s2);
                        s3 = Fma.MultiplyAdd(input, Vector256.Load(w3 + i), s3);
                    }

                    float t0 = Vector256.Sum(s0);
                    float t1 = Vector256.Sum(s1);
                    float t2 = Vector256.Sum(s2);
                    float t3 = Vector256.Sum(s3);
                    for (int i = vectorEnd; i < inDim; i++)
                    {
                        float xi = x[i];
                        t0 += xi * w0[i];
                        t1 += xi * w1[i];
                        t2 += xi * w2[i];
                        t3 += xi * w3[i];
                    }

                    if (bias != null)
                    {
                        t0 += bias[o];
                        t1 += bias[o + 1];
                        t2 += bias[o + 2];
                        t3 += bias[o + 3];
                    }

                    y[o] = t0;
                    y[o + 1] = t1;
                    y[o + 2] = t2;
                    y[o + 3] = t3;
                }
            }
            else
            {
                int vectorEnd = inDim - inDim % Vector<float>.Count;
                for (; o + 4 <= outDim; o += 4)
                {
                    float* w0 = w + o * rowLength;
                    float* w1 = w0 + rowLength;
                    float* w2 = w1 + rowLength;
                    float* w3 = w2 + rowLength;
                    var s0 = Vector<float>.Zero;
                    var s1 = Vector<float>.Zero;
                    var s2 = Vector<float>.Zero;
                    var s3 = Vector<float>.Zero;
                    for (int i = 0; i < vectorEnd; i += Vector<float>.Count)
                    {
                        var input = Vector.Load(x + i);
                        s0 += input * Vector.Load(w0 + i);
                        s1 += input * Vector.Load(w1 + i);
                        s2 += input * Vector.Load(w2 + i);
                        s3 += input * Vector.Load(w3 + i);
                    }

                    float t0 = Vector.Sum(s0);
                    float t1 = Vector.Sum(s1);
                    float t2 = Vector.Sum(s2);
                    float t3 = Vector.Sum(s3);
                    for (int i = vectorEnd; i < inDim; i++)
                    {
                        float xi = x[i];
                        t0 += xi * w0[i];
                        t1 += xi * w1[i];
                        t2 += xi * w2[i];
                        t3 += xi * w3[i];
                    }

                    if (bias != null)
                    {
                        t0 += bias[o];
                        t1 += bias[o + 1];
                        t2 += bias[o + 2];
                        t3 += bias[o + 3];
                    }

                    y[o] = t0;
                    y[o + 1] = t1;
                    y[o + 2] = t2;
                    y[o + 3] = t3;
                }
            }

            for (; o < outDim; o++)
            {
                float t = NetworkMath.DotPointers(x, w + o * rowLength, inDim);
                y[o] = bias != null ? t + bias[o] : t;
            }
        }
    }
}
