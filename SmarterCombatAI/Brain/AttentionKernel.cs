using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace SmarterCombatAI.Brain
{
    /// <summary>Scaled dot-product attention over the active rows of a frame.</summary>
    internal static class AttentionKernel
    {
        /// <summary>
        /// Multi-head SDPA over contiguous packed valid rows: Mq queries against Mk keys/values.
        /// Queries sit at q[i * qStride + h * headDim], keys at kv[j * kvStride + keyBase + h * headDim],
        /// values at kv[j * kvStride + valueBase + h * headDim]. Writes dest[i * d + h * headDim].
        /// </summary>
        public static unsafe void Apply(float[] q, int qStride, float[] kv, int kvStride, int keyBase, int valueBase,
            int mq, int mk, int heads, int headDim, float scale, float[] scaled, float[] scores, float[] dest,
            float[] attnBias = null, int origTokenCount = 0, int[] origIdx = null)
        {
            if (mq <= 0 || mk <= 0)
            {
                return;
            }

            int d = heads * headDim;
            int headBiasStride = attnBias != null ? (origIdx != null ? origTokenCount * origTokenCount : mq * mk) : 0;
            int headBytes = headDim * sizeof(float);
            // Stack-pack contiguous per-head K and V so the inner QK/SV loops stay 100% in L1d cache.
            // Max mk <= 80, headDim <= 64 -> <= 20 KB per buffer on stack.
            bool stackPack = mk * headDim <= 4096;
            float* kPack = stackalloc float[stackPack ? mk * headDim : 1];
            float* vPack = stackalloc float[stackPack ? mk * headDim : 1];

            fixed (float* pq = q, pkv = kv, ps = scaled, pscores = scores, pd = dest, pbias = attnBias)
            fixed (int* pidx = origIdx)
            {
                for (int h = 0; h < heads; h++)
                {
                    int hOff = h * headDim;
                    int kOff = keyBase + hOff;
                    int vOff = valueBase + hOff;
                    float* hBias = pbias != null ? pbias + h * headBiasStride : null;

                    float* kSrc;
                    float* vSrc;
                    int kStride;
                    int vStride;
                    if (stackPack)
                    {
                        for (int j = 0; j < mk; j++)
                        {
                            Buffer.MemoryCopy(pkv + j * kvStride + kOff, kPack + j * headDim, headBytes, headBytes);
                            Buffer.MemoryCopy(pkv + j * kvStride + vOff, vPack + j * headDim, headBytes, headBytes);
                        }

                        kSrc = kPack;
                        vSrc = vPack;
                        kStride = headDim;
                        vStride = headDim;
                    }
                    else
                    {
                        kSrc = pkv + kOff;
                        vSrc = pkv + vOff;
                        kStride = kvStride;
                        vStride = kvStride;
                    }

                    for (int i = 0; i < mq; i++)
                    {
                        float* qs = pq + i * qStride + hOff;
                        ScaleVector(qs, scale, ps, headDim);

                        if (hBias == null)
                        {
                            for (int j = 0; j < mk; j++)
                            {
                                pscores[j] = DotHead(ps, kSrc + j * kStride, headDim);
                            }
                        }
                        else if (pidx != null)
                        {
                            float* rowBias = hBias + pidx[i] * origTokenCount;
                            for (int j = 0; j < mk; j++)
                            {
                                pscores[j] = DotHead(ps, kSrc + j * kStride, headDim) + rowBias[pidx[j]];
                            }
                        }
                        else
                        {
                            float* rowBias = hBias + i * mk;
                            for (int j = 0; j < mk; j++)
                            {
                                pscores[j] = DotHead(ps, kSrc + j * kStride, headDim) + rowBias[j];
                            }
                        }

                        NetworkMath.SoftmaxContiguous(pscores, mk);

                        float* outRow = pd + i * d + hOff;
                        WeightedSumHead(pscores, vSrc, vStride, mk, headDim, outRow);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe void ScaleVector(float* src, float scale, float* dst, int headDim)
        {
            int c = 0;
            if (Avx.IsSupported && headDim >= 8)
            {
                Vector256<float> sv = Vector256.Create(scale);
                for (; c + 8 <= headDim; c += 8)
                {
                    Vector256.Store(Avx.Multiply(sv, Vector256.Load(src + c)), dst + c);
                }
            }

            for (; c < headDim; c++)
            {
                dst[c] = scale * src[c];
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe float DotHead(float* a, float* b, int headDim)
        {
            if (Avx2.IsSupported && Fma.IsSupported)
            {
                if (headDim == 40)
                {
                    Vector256<float> s0 = Avx.Multiply(Vector256.Load(a), Vector256.Load(b));
                    Vector256<float> s1 = Avx.Multiply(Vector256.Load(a + 8), Vector256.Load(b + 8));
                    s0 = Fma.MultiplyAdd(Vector256.Load(a + 16), Vector256.Load(b + 16), s0);
                    s1 = Fma.MultiplyAdd(Vector256.Load(a + 24), Vector256.Load(b + 24), s1);
                    s0 = Fma.MultiplyAdd(Vector256.Load(a + 32), Vector256.Load(b + 32), s0);
                    return Vector256.Sum(Avx.Add(s0, s1));
                }

                if (headDim == 32)
                {
                    Vector256<float> s0 = Avx.Multiply(Vector256.Load(a), Vector256.Load(b));
                    Vector256<float> s1 = Avx.Multiply(Vector256.Load(a + 8), Vector256.Load(b + 8));
                    s0 = Fma.MultiplyAdd(Vector256.Load(a + 16), Vector256.Load(b + 16), s0);
                    s1 = Fma.MultiplyAdd(Vector256.Load(a + 24), Vector256.Load(b + 24), s1);
                    return Vector256.Sum(Avx.Add(s0, s1));
                }
            }

            return NetworkMath.DotPointers(a, b, headDim);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe void WeightedSumHead(float* weights, float* vBase, int vStride, int mk, int headDim, float* outRow)
        {
            if (Avx2.IsSupported && Fma.IsSupported)
            {
                if (headDim == 40)
                {
                    Vector256<float> a0 = Vector256<float>.Zero, a1 = Vector256<float>.Zero, a2 = Vector256<float>.Zero;
                    Vector256<float> a3 = Vector256<float>.Zero, a4 = Vector256<float>.Zero;
                    for (int j = 0; j < mk; j++)
                    {
                        Vector256<float> w = Vector256.Create(weights[j]);
                        float* v = vBase + j * vStride;
                        a0 = Fma.MultiplyAdd(w, Vector256.Load(v), a0);
                        a1 = Fma.MultiplyAdd(w, Vector256.Load(v + 8), a1);
                        a2 = Fma.MultiplyAdd(w, Vector256.Load(v + 16), a2);
                        a3 = Fma.MultiplyAdd(w, Vector256.Load(v + 24), a3);
                        a4 = Fma.MultiplyAdd(w, Vector256.Load(v + 32), a4);
                    }

                    Vector256.Store(a0, outRow);
                    Vector256.Store(a1, outRow + 8);
                    Vector256.Store(a2, outRow + 16);
                    Vector256.Store(a3, outRow + 24);
                    Vector256.Store(a4, outRow + 32);
                    return;
                }

                if (headDim == 32)
                {
                    Vector256<float> a0 = Vector256<float>.Zero, a1 = Vector256<float>.Zero;
                    Vector256<float> a2 = Vector256<float>.Zero, a3 = Vector256<float>.Zero;
                    for (int j = 0; j < mk; j++)
                    {
                        Vector256<float> w = Vector256.Create(weights[j]);
                        float* v = vBase + j * vStride;
                        a0 = Fma.MultiplyAdd(w, Vector256.Load(v), a0);
                        a1 = Fma.MultiplyAdd(w, Vector256.Load(v + 8), a1);
                        a2 = Fma.MultiplyAdd(w, Vector256.Load(v + 16), a2);
                        a3 = Fma.MultiplyAdd(w, Vector256.Load(v + 24), a3);
                    }

                    Vector256.Store(a0, outRow);
                    Vector256.Store(a1, outRow + 8);
                    Vector256.Store(a2, outRow + 16);
                    Vector256.Store(a3, outRow + 24);
                    return;
                }
            }

            for (int c = 0; c < headDim; c++)
            {
                outRow[c] = 0f;
            }

            int vectorEnd = headDim & ~3;
            for (int j = 0; j < mk; j++)
            {
                float weight = weights[j];
                var weight4 = new Vector4(weight);
                float* v = vBase + j * vStride;
                int c = 0;
                for (; c < vectorEnd; c += 4)
                {
                    *(Vector4*)(outRow + c) += weight4 * *(Vector4*)(v + c);
                }

                for (; c < headDim; c++)
                {
                    outRow[c] += weight * v[c];
                }
            }
        }
    }
}
