using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace SmarterCombatAI.Brain
{
    /// <summary>
    /// The float32 kernels of the actor's forward pass. Each follows the CPU kernel MLX 0.32.4 runs for the
    /// trainer's op (mlx/backend/cpu): a mean is the sum times 1/n, LayerNorm normalizes and then scales and
    /// shifts, softmax multiplies by the reciprocal of its sum, sigmoid is 1 / (1 + exp(|x|)) or one minus
    /// it, and every explicit sum adds in MLX's 8 lanes, reduced pairwise as Accelerate's reduce_add does.
    /// </summary>
    /// <remarks>
    /// Two choices part from MLX's arithmetic, and the parity tests bound both. Matrix products go through
    /// BLAS in MLX, whose summation order is its own; here they add in System.Numerics.Vector4 lanes, which
    /// RimWorld's Mono compiles to SSE (about 0.2 ns per multiply-add in the game against 1.5 for scalar
    /// code). And exp is Math.Exp, within an ulp of MLX's Cephes polynomial and several times cheaper in
    /// Mono than a port of it.
    /// </remarks>
    internal static class NetworkMath
    {
        /// <summary>MLX's -1e9 for a masked logit (action_law.cpp, MaskedAttentionPool).</summary>
        public const float MaskedLogit = -1e9f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Exp(float x)
        {
            return (float)Math.Exp(x);
        }

        /// <summary>MLX's sigmoid: y = 1 / (1 + exp(|x|)), y for negative x and 1 - y otherwise.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sigmoid(float x)
        {
            float y = 1f / (1f + (float)Math.Exp(Math.Abs(x)));
            return x < 0f ? y : 1f - y;
        }

        /// <summary>SiLU as the trainer writes it, x * sigmoid(x).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SiluInPlace(float[] values, int offset, int count)
        {
            for (int i = offset; i < offset + count; i++)
            {
                values[i] = Silu(values[i]);
            }
        }

        public static float Silu(float x)
        {
            return x * Sigmoid(x);
        }

        // Accelerate's reduce_add of 8 lanes held as two Vector4: the halves added, then the halves of those.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ReduceLanes(Vector4 low, Vector4 high)
        {
            Vector4 t = low + high;
            return (t.X + t.Z) + (t.Y + t.W);
        }

        private static void CheckRange(float[] array, int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > array.Length - count)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), "the range runs past a buffer");
            }
        }

        /// <summary>MLX's contiguous sum of values[offset, offset + count).</summary>
        public static unsafe float Sum(float[] values, int offset, int count)
        {
            CheckRange(values, offset, count);
            fixed (float* pv = values)
            {
                float* v = pv + offset;
                Vector4 low = Vector4.Zero, high = Vector4.Zero;
                int i = 0;
                for (; i + 8 <= count; i += 8)
                {
                    low += *(Vector4*)(v + i);
                    high += *(Vector4*)(v + i + 4);
                }

                float total = 0f + ReduceLanes(low, high);
                for (; i < count; i++)
                {
                    total += v[i];
                }

                return total;
            }
        }

        /// <summary>mx::sum(a * b, -1): each product rounded, then MLX's sum.</summary>
        public static unsafe float SumOfProducts(float[] a, int aOffset, float[] b, int bOffset, int count)
        {
            CheckRange(a, aOffset, count);
            CheckRange(b, bOffset, count);
            fixed (float* pa = a, pb = b)
            {
                float* x = pa + aOffset;
                float* y = pb + bOffset;
                Vector4 low = Vector4.Zero, high = Vector4.Zero;
                int i = 0;
                for (; i + 8 <= count; i += 8)
                {
                    low += *(Vector4*)(x + i) * *(Vector4*)(y + i);
                    high += *(Vector4*)(x + i + 4) * *(Vector4*)(y + i + 4);
                }

                float total = 0f + ReduceLanes(low, high);
                for (; i < count; i++)
                {
                    total += x[i] * y[i];
                }

                return total;
            }
        }

        /// <summary>
        /// mx::fast::layer_norm on the CPU (fast.cpp's fallback): the mean as sum times 1/n, the mean square
        /// of the centred values, then the centred values times rsqrt(var + eps), times the weight, plus the
        /// bias, each step rounded to float.
        /// </summary>
        public static unsafe void LayerNorm(float[] x, int xOffset, LayerNormParams p, float eps, float[] y, int yOffset, int dim)
        {
            CheckRange(x, xOffset, dim);
            CheckRange(y, yOffset, dim);
            CheckRange(p.Weight, 0, dim);
            CheckRange(p.Bias, 0, dim);
            float inverseCount = 1f / dim;
            float mean = Sum(x, xOffset, dim) * inverseCount;
            fixed (float* px = x, py = y, pw = p.Weight, pb = p.Bias)
            {
                float* xs = px + xOffset;
                float* ys = py + yOffset;
                var mean4 = new Vector4(mean);
                Vector4 low = Vector4.Zero, high = Vector4.Zero;
                int i = 0;
                for (; i + 8 <= dim; i += 8)
                {
                    Vector4 c0 = *(Vector4*)(xs + i) - mean4;
                    Vector4 c1 = *(Vector4*)(xs + i + 4) - mean4;
                    low += c0 * c0;
                    high += c1 * c1;
                }

                float squares = 0f + ReduceLanes(low, high);
                for (; i < dim; i++)
                {
                    float c = xs[i] - mean;
                    squares += c * c;
                }

                float scale = 1f / (float)Math.Sqrt(squares * inverseCount + eps);
                var scale4 = new Vector4(scale);
                i = 0;
                for (; i + 4 <= dim; i += 4)
                {
                    Vector4 normed = (*(Vector4*)(xs + i) - mean4) * scale4;
                    *(Vector4*)(ys + i) = normed * *(Vector4*)(pw + i) + *(Vector4*)(pb + i);
                }

                for (; i < dim; i++)
                {
                    ys[i] = ((xs[i] - mean) * scale) * pw[i] + pb[i];
                }
            }
        }

        /// <summary>
        /// MLX's precise softmax of row[offset, offset + count) in place: the maximum, exp(x - max), their
        /// sum in MLX's 8 lanes and then the rest, and each exponential times 1 / sum. Entries flagged false
        /// in <paramref name="valid"/> hold a masked score whose exponential is 0, as MLX's -FLT_MAX or -1e9
        /// gives.
        /// </summary>
        public static void Softmax(float[] row, int offset, int count, bool[] valid)
        {
            float max = float.NegativeInfinity;
            for (int j = 0; j < count; j++)
            {
                if (valid[j] && row[offset + j] > max)
                {
                    max = row[offset + j];
                }
            }

            float l0 = 0f, l1 = 0f, l2 = 0f, l3 = 0f, l4 = 0f, l5 = 0f, l6 = 0f, l7 = 0f;
            int groupsEnd = count & ~7;
            for (int j = 0; j < groupsEnd; j += 8)
            {
                l0 += Exponential(row, offset, j, max, valid);
                l1 += Exponential(row, offset, j + 1, max, valid);
                l2 += Exponential(row, offset, j + 2, max, valid);
                l3 += Exponential(row, offset, j + 3, max, valid);
                l4 += Exponential(row, offset, j + 4, max, valid);
                l5 += Exponential(row, offset, j + 5, max, valid);
                l6 += Exponential(row, offset, j + 6, max, valid);
                l7 += Exponential(row, offset, j + 7, max, valid);
            }

            float total = 0f + ((l0 + l4) + (l2 + l6)) + ((l1 + l5) + (l3 + l7));
            for (int j = groupsEnd; j < count; j++)
            {
                total += Exponential(row, offset, j, max, valid);
            }

            float inverse = 1f / total;
            for (int j = 0; j < count; j++)
            {
                row[offset + j] *= inverse;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float Exponential(float[] row, int offset, int j, float max, bool[] valid)
        {
            float e = valid[j] ? (float)Math.Exp(row[offset + j] - max) : 0f;
            row[offset + j] = e;
            return e;
        }

        /// <summary>MLX's logsumexp of values[offset, offset + count) (backend/cpu/logsumexp.cpp).</summary>
        public static float LogSumExp(float[] values, int offset, int count)
        {
            float max = float.NegativeInfinity;
            for (int j = 0; j < count; j++)
            {
                max = Math.Max(max, values[offset + j]);
            }

            float l0 = 0f, l1 = 0f, l2 = 0f, l3 = 0f, l4 = 0f, l5 = 0f, l6 = 0f, l7 = 0f;
            int groupsEnd = count & ~7;
            for (int j = 0; j < groupsEnd; j += 8)
            {
                int k = offset + j;
                l0 += (float)Math.Exp(values[k] - max);
                l1 += (float)Math.Exp(values[k + 1] - max);
                l2 += (float)Math.Exp(values[k + 2] - max);
                l3 += (float)Math.Exp(values[k + 3] - max);
                l4 += (float)Math.Exp(values[k + 4] - max);
                l5 += (float)Math.Exp(values[k + 5] - max);
                l6 += (float)Math.Exp(values[k + 6] - max);
                l7 += (float)Math.Exp(values[k + 7] - max);
            }

            float total = 0f + ((l0 + l4) + (l2 + l6)) + ((l1 + l5) + (l3 + l7));
            for (int j = groupsEnd; j < count; j++)
            {
                total += (float)Math.Exp(values[offset + j] - max);
            }

            return float.IsInfinity(max) ? max : (float)Math.Log(total) + max;
        }

        /// <summary>
        /// y = x W^T + b for <paramref name="rows"/> rows: x row r at xOffset + r * xStride, y row r at
        /// yOffset + r * yStride (W row-major [Out, In]). The product's sum, then the bias added, as
        /// LinearSpec::forward rounds them.
        /// </summary>
        public static unsafe void Linear(float[] x, int xOffset, int xStride, LinearParams p, float[] y, int yOffset,
            int yStride, int rows)
        {
            if (rows <= 0)
            {
                return;
            }

            int inDim = p.In;
            int outDim = p.Out;
            CheckRange(x, xOffset, (rows - 1) * xStride + inDim);
            CheckRange(y, yOffset, (rows - 1) * yStride + outDim);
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
        /// bias, for the d = p.Out outputs. Two parts and the bias make the whole layer.
        /// </summary>
        public static unsafe void LinearPart(float[] x, int xOffset, LinearParams p, int columnOffset, float[] y, int yOffset)
        {
            int inDim = p.Out;
            if (columnOffset < 0 || columnOffset + inDim > p.In)
            {
                throw new ArgumentOutOfRangeException(nameof(columnOffset));
            }

            CheckRange(x, xOffset, inDim);
            CheckRange(y, yOffset, p.Out);
            fixed (float* px = x, pw = p.Weight, py = y)
            {
                MatVec(px + xOffset, pw + columnOffset, p.In, inDim, p.Out, null, py + yOffset);
            }
        }

        // y[o] = (sum over i < inDim of x[i] w[o * rowLength + i]) + bias[o]: four outputs at a time, the
        // inputs in Vector4 lanes, then the lanes' sum and the remaining inputs.
        private static unsafe void MatVec(float* x, float* w, int rowLength, int inDim, int outDim, float* bias, float* y)
        {
            int vectorEnd = inDim & ~3;
            int o = 0;
            for (; o + 4 <= outDim; o += 4)
            {
                float* w0 = w + o * rowLength;
                float* w1 = w0 + rowLength;
                float* w2 = w1 + rowLength;
                float* w3 = w2 + rowLength;
                Vector4 s0 = Vector4.Zero, s1 = Vector4.Zero, s2 = Vector4.Zero, s3 = Vector4.Zero;
                for (int i = 0; i < vectorEnd; i += 4)
                {
                    Vector4 xv = *(Vector4*)(x + i);
                    s0 += xv * *(Vector4*)(w0 + i);
                    s1 += xv * *(Vector4*)(w1 + i);
                    s2 += xv * *(Vector4*)(w2 + i);
                    s3 += xv * *(Vector4*)(w3 + i);
                }

                float t0 = (s0.X + s0.Y) + (s0.Z + s0.W);
                float t1 = (s1.X + s1.Y) + (s1.Z + s1.W);
                float t2 = (s2.X + s2.Y) + (s2.Z + s2.W);
                float t3 = (s3.X + s3.Y) + (s3.Z + s3.W);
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

            for (; o < outDim; o++)
            {
                float t = DotPointers(x, w + o * rowLength, inDim);
                y[o] = bias != null ? t + bias[o] : t;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe float DotPointers(float* a, float* b, int count)
        {
            Vector4 s = Vector4.Zero;
            int i = 0;
            for (; i + 4 <= count; i += 4)
            {
                s += *(Vector4*)(a + i) * *(Vector4*)(b + i);
            }

            float t = (s.X + s.Y) + (s.Z + s.W);
            for (; i < count; i++)
            {
                t += a[i] * b[i];
            }

            return t;
        }

        /// <summary>A dot product, for the products MLX hands to BLAS.</summary>
        public static unsafe float Dot(float[] a, int aOffset, float[] b, int bOffset, int count)
        {
            CheckRange(a, aOffset, count);
            CheckRange(b, bOffset, count);
            fixed (float* pa = a, pb = b)
            {
                return DotPointers(pa + aOffset, pb + bOffset, count);
            }
        }

        /// <summary>
        /// One attention head of one query row (MLX's SDPA fallback on the CPU): the query times the scale,
        /// its products with the present keys (absent keys masked), the softmax, and the weighted sum of the
        /// present values into dest. Keys and values sit at kv[j * stride + keyOffset] and
        /// kv[j * stride + valueOffset] for token j.
        /// </summary>
        public static unsafe void AttendHead(float[] q, int qOffset, float scale, float[] kv, int stride, int keyOffset,
            int valueOffset, bool[] valid, int tokens, int headDim, float[] scaled, float[] scores, float[] dest, int destOffset,
            float[] attnBias = null, int biasOffset = 0)
        {
            CheckRange(q, qOffset, headDim);
            CheckRange(dest, destOffset, headDim);
            CheckRange(scaled, 0, headDim);
            CheckRange(scores, 0, tokens);
            CheckRange(kv, 0, (tokens - 1) * stride + Math.Max(keyOffset, valueOffset) + headDim);
            if (attnBias != null)
            {
                CheckRange(attnBias, biasOffset, tokens);
            }
            int vectorEnd = headDim & ~3;
            fixed (float* pq = q, pkv = kv, ps = scaled, pd = dest)
            {
                float* qs = pq + qOffset;
                var scale4 = new Vector4(scale);
                int c = 0;
                for (; c < vectorEnd; c += 4)
                {
                    *(Vector4*)(ps + c) = scale4 * *(Vector4*)(qs + c);
                }

                for (; c < headDim; c++)
                {
                    ps[c] = scale * qs[c];
                }

                if (attnBias == null)
                {
                    for (int j = 0; j < tokens; j++)
                    {
                        scores[j] = valid[j] ? DotPointers(ps, pkv + j * stride + keyOffset, headDim) : float.MinValue;
                    }
                }
                else
                {
                    for (int j = 0; j < tokens; j++)
                    {
                        scores[j] = valid[j]
                            ? DotPointers(ps, pkv + j * stride + keyOffset, headDim) + attnBias[biasOffset + j]
                            : float.MinValue;
                    }
                }

                Softmax(scores, 0, tokens, valid);
                float* d = pd + destOffset;
                for (c = 0; c < headDim; c++)
                {
                    d[c] = 0f;
                }

                for (int j = 0; j < tokens; j++)
                {
                    if (!valid[j])
                    {
                        continue;
                    }

                    float weight = scores[j];
                    var weight4 = new Vector4(weight);
                    float* v = pkv + j * stride + valueOffset;
                    for (c = 0; c < vectorEnd; c += 4)
                    {
                        *(Vector4*)(d + c) += weight4 * *(Vector4*)(v + c);
                    }

                    for (; c < headDim; c++)
                    {
                        d[c] += weight * v[c];
                    }
                }
            }
        }
    }
}
