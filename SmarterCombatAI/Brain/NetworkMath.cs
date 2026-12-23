using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace SmarterCombatAI.Brain
{
    /// <summary>Vector operations, activations and normalization used by the inference kernels.</summary>
    internal static class NetworkMath
    {
        /// <summary>MLX's -1e9 for a masked logit (action_law.cpp, MaskedAttentionPool).</summary>
        public const float MaskedLogit = -1e9f;

        /// <summary>MLX's sigmoid: y = 1 / (1 + exp(|x|)), y for negative x and 1 - y otherwise.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sigmoid(float x)
        {
            float y = 1f / (1f + MathF.Exp(MathF.Abs(x)));
            return x < 0f ? y : 1f - y;
        }

        /// <summary>SiLU as the trainer writes it, x * sigmoid(x).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Silu(float x)
        {
            return x * Sigmoid(x);
        }

        /// <summary>Vectorized SiLU in place over contiguous values[offset, offset + count).</summary>
        public static unsafe void SiluInPlace(float[] values, int offset, int count)
        {
            CheckRange(values, offset, count);
            fixed (float* pv = values)
            {
                SiluInPlacePointers(pv + offset, count);
            }
        }

        private static unsafe void SiluInPlacePointers(float* v, int count)
        {
            int i = 0;
            if (Avx512F.IsSupported && count >= 16)
            {
                var signMask = Vector512.Create(-0.0f);
                var zero = Vector512<float>.Zero;
                var one = Vector512.Create(1.0f);
                var maxAbs = Vector512.Create(87.3f);
                for (; i + 16 <= count; i += 16)
                {
                    Vector512<float> x = Vector512.Load(v + i);
                    Vector512<float> absX = Avx512F.Min(Vector512.AndNot(x, signMask), maxAbs);
                    Vector512<float> e = FastExpNegAvx512(absX);
                    Vector512<float> inv = Avx512F.Divide(one, Avx512F.Add(one, e));
                    Vector512<float> negSig = Avx512F.Multiply(e, inv);
                    Vector512<float> sig = Vector512.ConditionalSelect(Vector512.LessThan(x, zero), negSig, inv);
                    Vector512.Store(Avx512F.Multiply(x, sig), v + i);
                }
            }
            else if (Avx2.IsSupported && Fma.IsSupported && count >= 8)
            {
                var signMask = Vector256.Create(-0.0f);
                var zero = Vector256<float>.Zero;
                var one = Vector256.Create(1.0f);
                var maxAbs = Vector256.Create(87.3f);
                for (; i + 8 <= count; i += 8)
                {
                    Vector256<float> x = Vector256.Load(v + i);
                    Vector256<float> absX = Avx.Min(Avx.AndNot(signMask, x), maxAbs);
                    Vector256<float> e = FastExpNegAvx2(absX);
                    Vector256<float> inv = Avx.Divide(one, Avx.Add(one, e));
                    Vector256<float> negSig = Avx.Multiply(e, inv);
                    Vector256<float> sig = Avx.BlendVariable(inv, negSig, Avx.CompareLessThan(x, zero));
                    Vector256.Store(Avx.Multiply(x, sig), v + i);
                }
            }

            for (; i < count; i++)
            {
                v[i] = Silu(v[i]);
            }
        }

        // Vectorized exp(-a) for a in [0, 87.3f]: Cody-Waite range reduction + degree-6 polynomial (< 2e-7 rel err).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector512<float> FastExpNegAvx512(Vector512<float> a)
        {
            Vector512<float> t = Vector512.Negate(a);
            Vector512<float> z = Avx512F.Multiply(t, Vector512.Create(1.4426950408889634f));
            Vector512<int> ni = Avx512F.ConvertToVector512Int32(z);
            Vector512<float> nf = Avx512F.ConvertToVector512Single(ni);
            Vector512<float> r = Avx512F.FusedMultiplyAddNegated(nf, Vector512.Create(0.693359375f), t);
            r = Avx512F.FusedMultiplyAddNegated(nf, Vector512.Create(-2.12194440e-4f), r);

            Vector512<float> p = Vector512.Create(0.0013888889f);
            p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(0.008333334f));
            p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(0.041666668f));
            p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(0.16666667f));
            p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(0.5f));
            p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(1.0f));
            p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(1.0f));

            Vector512<float> pow2 = Vector512.AsSingle(Avx512F.ShiftLeftLogical(Avx512F.Add(ni, Vector512.Create(127)), 23));
            return Avx512F.Multiply(p, pow2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<float> FastExpNegAvx2(Vector256<float> a)
        {
            Vector256<float> t = Vector256.Negate(a);
            Vector256<float> z = Avx.Multiply(t, Vector256.Create(1.4426950408889634f));
            Vector256<int> ni = Avx.ConvertToVector256Int32(z);
            Vector256<float> nf = Avx.ConvertToVector256Single(ni);
            Vector256<float> r = Fma.MultiplyAddNegated(nf, Vector256.Create(0.693359375f), t);
            r = Fma.MultiplyAddNegated(nf, Vector256.Create(-2.12194440e-4f), r);

            Vector256<float> p = Vector256.Create(0.0013888889f);
            p = Fma.MultiplyAdd(p, r, Vector256.Create(0.008333334f));
            p = Fma.MultiplyAdd(p, r, Vector256.Create(0.041666668f));
            p = Fma.MultiplyAdd(p, r, Vector256.Create(0.16666667f));
            p = Fma.MultiplyAdd(p, r, Vector256.Create(0.5f));
            p = Fma.MultiplyAdd(p, r, Vector256.Create(1.0f));
            p = Fma.MultiplyAdd(p, r, Vector256.Create(1.0f));

            Vector256<float> pow2 = Vector256.AsSingle(Avx2.ShiftLeftLogical(Avx2.Add(ni, Vector256.Create(127)), 23));
            return Avx.Multiply(p, pow2);
        }

        /// <summary>dst[dstOffset + i] += src[srcOffset + i] for i in [0, count).</summary>
        public static unsafe void AddInPlace(float[] dst, int dstOffset, float[] src, int srcOffset, int count)
        {
            CheckRange(dst, dstOffset, count);
            CheckRange(src, srcOffset, count);
            fixed (float* pd = dst, ps = src)
            {
                AddInPlacePointers(pd + dstOffset, ps + srcOffset, count);
            }
        }

        private static unsafe void AddInPlacePointers(float* d, float* s, int count)
        {
            int i = 0;
            if (Avx512F.IsSupported && count >= 16)
            {
                for (; i + 16 <= count; i += 16)
                {
                    Vector512.Store(Avx512F.Add(Vector512.Load(d + i), Vector512.Load(s + i)), d + i);
                }
            }
            else if (Avx.IsSupported && count >= 8)
            {
                for (; i + 8 <= count; i += 8)
                {
                    Vector256.Store(Avx.Add(Vector256.Load(d + i), Vector256.Load(s + i)), d + i);
                }
            }

            for (; i < count; i++)
            {
                d[i] += s[i];
            }
        }

        /// <summary>Adds one vector of length dim to each of rows contiguous rows of dst.</summary>
        public static unsafe void AddRowBroadcast(float[] dst, int dstOffset, int rows, int dim, float[] vec)
        {
            if (rows <= 0 || vec == null)
            {
                return;
            }

            CheckRange(dst, dstOffset, rows * dim);
            CheckRange(vec, 0, dim);
            fixed (float* pd = dst, pv = vec)
            {
                for (int r = 0; r < rows; r++)
                {
                    AddInPlacePointers(pd + dstOffset + r * dim, pv, dim);
                }
            }
        }

        // Accelerate's reduce_add of 8 lanes held as two Vector4: the halves added, then the halves of those.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ReduceLanes(Vector4 low, Vector4 high)
        {
            Vector4 t = low + high;
            return (t.X + t.Z) + (t.Y + t.W);
        }

        internal static void CheckRange(float[] array, int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > array.Length - count)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), "the range runs past a buffer");
            }
        }

        /// <summary>Contiguous sum of values[offset, offset + count).</summary>
        public static unsafe float Sum(float[] values, int offset, int count)
        {
            CheckRange(values, offset, count);
            fixed (float* pv = values)
            {
                return SumPointers(pv + offset, count);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe float SumPointers(float* v, int count)
        {
            int i = 0;
            float total = 0f;
            if (Avx512F.IsSupported && count >= 16)
            {
                Vector512<float> acc = Vector512<float>.Zero;
                for (; i + 16 <= count; i += 16)
                {
                    acc = Avx512F.Add(acc, Vector512.Load(v + i));
                }

                total = Vector512.Sum(acc);
            }
            else if (Avx.IsSupported && count >= 8)
            {
                Vector256<float> acc = Vector256<float>.Zero;
                for (; i + 8 <= count; i += 8)
                {
                    acc = Avx.Add(acc, Vector256.Load(v + i));
                }

                total = Vector256.Sum(acc);
            }
            else
            {
                Vector4 low = Vector4.Zero, high = Vector4.Zero;
                for (; i + 8 <= count; i += 8)
                {
                    low += *(Vector4*)(v + i);
                    high += *(Vector4*)(v + i + 4);
                }

                total = ReduceLanes(low, high);
            }

            for (; i < count; i++)
            {
                total += v[i];
            }

            return total;
        }

        /// <summary>LayerNorm on one row of length dim.</summary>
        public static unsafe void LayerNorm(float[] x, int xOffset, LayerNormParams p, float eps, float[] y, int yOffset, int dim)
        {
            CheckRange(x, xOffset, dim);
            CheckRange(y, yOffset, dim);
            CheckRange(p.Weight, 0, dim);
            CheckRange(p.Bias, 0, dim);
            fixed (float* px = x, py = y, pw = p.Weight, pb = p.Bias)
            {
                LayerNormRow(px + xOffset, pw, pb, eps, py + yOffset, dim);
            }
        }

        /// <summary>LayerNorm on rows contiguous rows of length dim.</summary>
        public static unsafe void LayerNormBatch(float[] x, int xOffset, int xStride, LayerNormParams p, float eps,
            float[] y, int yOffset, int yStride, int rows, int dim)
        {
            if (rows <= 0)
            {
                return;
            }

            CheckRange(x, xOffset, (rows - 1) * xStride + dim);
            CheckRange(y, yOffset, (rows - 1) * yStride + dim);
            CheckRange(p.Weight, 0, dim);
            CheckRange(p.Bias, 0, dim);
            fixed (float* px = x, py = y, pw = p.Weight, pb = p.Bias)
            {
                for (int r = 0; r < rows; r++)
                {
                    LayerNormRow(px + xOffset + r * xStride, pw, pb, eps, py + yOffset + r * yStride, dim);
                }
            }
        }

        private static unsafe void LayerNormRow(float* xs, float* pw, float* pb, float eps, float* ys, int dim)
        {
            float inverseCount = 1f / dim;
            float mean = SumPointers(xs, dim) * inverseCount;
            float squares = 0f;
            int i = 0;
            if (Avx512F.IsSupported && dim >= 16)
            {
                Vector512<float> meanV = Vector512.Create(mean);
                Vector512<float> sq = Vector512<float>.Zero;
                for (; i + 16 <= dim; i += 16)
                {
                    Vector512<float> c = Avx512F.Subtract(Vector512.Load(xs + i), meanV);
                    sq = Avx512F.FusedMultiplyAdd(c, c, sq);
                }

                squares = Vector512.Sum(sq);
                for (; i < dim; i++)
                {
                    float c = xs[i] - mean;
                    squares += c * c;
                }

                float scale = 1f / MathF.Sqrt(squares * inverseCount + eps);
                Vector512<float> scaleV = Vector512.Create(scale);
                i = 0;
                for (; i + 16 <= dim; i += 16)
                {
                    Vector512<float> normed = Avx512F.Multiply(Avx512F.Subtract(Vector512.Load(xs + i), meanV), scaleV);
                    Vector512.Store(Avx512F.FusedMultiplyAdd(normed, Vector512.Load(pw + i), Vector512.Load(pb + i)), ys + i);
                }

                for (; i < dim; i++)
                {
                    ys[i] = ((xs[i] - mean) * scale) * pw[i] + pb[i];
                }

                return;
            }

            if (Avx2.IsSupported && Fma.IsSupported && dim >= 8)
            {
                Vector256<float> meanV = Vector256.Create(mean);
                Vector256<float> sq = Vector256<float>.Zero;
                for (; i + 8 <= dim; i += 8)
                {
                    Vector256<float> c = Avx.Subtract(Vector256.Load(xs + i), meanV);
                    sq = Fma.MultiplyAdd(c, c, sq);
                }

                squares = Vector256.Sum(sq);
                for (; i < dim; i++)
                {
                    float c = xs[i] - mean;
                    squares += c * c;
                }

                float scale = 1f / MathF.Sqrt(squares * inverseCount + eps);
                Vector256<float> scaleV = Vector256.Create(scale);
                i = 0;
                for (; i + 8 <= dim; i += 8)
                {
                    Vector256<float> normed = Avx.Multiply(Avx.Subtract(Vector256.Load(xs + i), meanV), scaleV);
                    Vector256.Store(Fma.MultiplyAdd(normed, Vector256.Load(pw + i), Vector256.Load(pb + i)), ys + i);
                }

                for (; i < dim; i++)
                {
                    ys[i] = ((xs[i] - mean) * scale) * pw[i] + pb[i];
                }

                return;
            }

            var mean4 = new Vector4(mean);
            Vector4 low = Vector4.Zero, high = Vector4.Zero;
            for (; i + 8 <= dim; i += 8)
            {
                Vector4 c0 = *(Vector4*)(xs + i) - mean4;
                Vector4 c1 = *(Vector4*)(xs + i + 4) - mean4;
                low += c0 * c0;
                high += c1 * c1;
            }

            squares = ReduceLanes(low, high);
            for (; i < dim; i++)
            {
                float c = xs[i] - mean;
                squares += c * c;
            }

            float sc = 1f / MathF.Sqrt(squares * inverseCount + eps);
            var scale4 = new Vector4(sc);
            i = 0;
            for (; i + 4 <= dim; i += 4)
            {
                Vector4 normed = (*(Vector4*)(xs + i) - mean4) * scale4;
                *(Vector4*)(ys + i) = normed * *(Vector4*)(pw + i) + *(Vector4*)(pb + i);
            }

            for (; i < dim; i++)
            {
                ys[i] = ((xs[i] - mean) * sc) * pw[i] + pb[i];
            }
        }

        /// <summary>Masked softmax of row[offset, offset + count) in place.</summary>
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

            float total = 0f;
            for (int j = 0; j < count; j++)
            {
                float e = valid[j] ? MathF.Exp(row[offset + j] - max) : 0f;
                row[offset + j] = e;
                total += e;
            }

            float inverse = 1f / total;
            for (int j = 0; j < count; j++)
            {
                row[offset + j] *= inverse;
            }
        }

        /// <summary>Vectorized softmax over contiguous unmasked scores[0, count) in place.</summary>
        public static unsafe void SoftmaxContiguous(float* scores, int count)
        {
            if (count <= 0)
            {
                return;
            }

            float max = scores[0];
            for (int j = 1; j < count; j++)
            {
                if (scores[j] > max)
                {
                    max = scores[j];
                }
            }

            float total = 0f;
            int i = 0;
            if (Avx512F.IsSupported && count >= 16)
            {
                Vector512<float> maxV = Vector512.Create(max);
                Vector512<float> clampV = Vector512.Create(87.3f);
                Vector512<float> sumV = Vector512<float>.Zero;
                for (; i + 16 <= count; i += 16)
                {
                    Vector512<float> diff = Avx512F.Min(Avx512F.Subtract(maxV, Vector512.Load(scores + i)), clampV);
                    Vector512<float> e = FastExpNegAvx512(diff);
                    Vector512.Store(e, scores + i);
                    sumV = Avx512F.Add(sumV, e);
                }

                total = Vector512.Sum(sumV);
            }
            else if (Avx2.IsSupported && Fma.IsSupported && count >= 8)
            {
                Vector256<float> maxV = Vector256.Create(max);
                Vector256<float> clampV = Vector256.Create(87.3f);
                Vector256<float> sumV = Vector256<float>.Zero;
                for (; i + 8 <= count; i += 8)
                {
                    Vector256<float> diff = Avx.Min(Avx.Subtract(maxV, Vector256.Load(scores + i)), clampV);
                    Vector256<float> e = FastExpNegAvx2(diff);
                    Vector256.Store(e, scores + i);
                    sumV = Avx.Add(sumV, e);
                }

                total = Vector256.Sum(sumV);
            }

            for (; i < count; i++)
            {
                float e = MathF.Exp(scores[i] - max);
                scores[i] = e;
                total += e;
            }

            float inv = 1f / total;
            i = 0;
            if (Avx512F.IsSupported && count >= 16)
            {
                Vector512<float> invV = Vector512.Create(inv);
                for (; i + 16 <= count; i += 16)
                {
                    Vector512.Store(Avx512F.Multiply(Vector512.Load(scores + i), invV), scores + i);
                }
            }
            else if (Avx.IsSupported && count >= 8)
            {
                Vector256<float> invV = Vector256.Create(inv);
                for (; i + 8 <= count; i += 8)
                {
                    Vector256.Store(Avx.Multiply(Vector256.Load(scores + i), invV), scores + i);
                }
            }

            for (; i < count; i++)
            {
                scores[i] *= inv;
            }
        }

        /// <summary>MLX's logsumexp of values[offset, offset + count) (backend/cpu/logsumexp.cpp).</summary>
        public static float LogSumExp(float[] values, int offset, int count)
        {
            float max = float.NegativeInfinity;
            for (int j = 0; j < count; j++)
            {
                max = Math.Max(max, values[offset + j]);
            }

            float total = 0f;
            for (int j = 0; j < count; j++)
            {
                total += MathF.Exp(values[offset + j] - max);
            }

            return float.IsInfinity(max) ? max : MathF.Log(total) + max;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe float DotPointers(float* a, float* b, int count)
        {
            int i = 0;
            float t = 0f;
            if (Avx512F.IsSupported && count >= 16)
            {
                Vector512<float> s = Vector512<float>.Zero;
                for (; i + 16 <= count; i += 16)
                {
                    s = Avx512F.FusedMultiplyAdd(Vector512.Load(a + i), Vector512.Load(b + i), s);
                }

                t = Vector512.Sum(s);
            }
            else if (Avx2.IsSupported && Fma.IsSupported && count >= 8)
            {
                Vector256<float> s = Vector256<float>.Zero;
                for (; i + 8 <= count; i += 8)
                {
                    s = Fma.MultiplyAdd(Vector256.Load(a + i), Vector256.Load(b + i), s);
                }

                t = Vector256.Sum(s);
            }
            else
            {
                Vector4 s = Vector4.Zero;
                for (; i + 4 <= count; i += 4)
                {
                    s += *(Vector4*)(a + i) * *(Vector4*)(b + i);
                }

                t = (s.X + s.Y) + (s.Z + s.W);
            }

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
    }
}
