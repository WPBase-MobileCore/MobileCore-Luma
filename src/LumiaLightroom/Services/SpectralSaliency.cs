using System;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 经典显著性检测：谱残差法（Spectral Residual, Hou &amp; Zhang, CVPR 2007）。
    /// 纯 C# 实现（64×64 FFT），不依赖 WinML/GPU，可在 Windows 10 Mobile 上运行，
    /// 作为 U²-Net 不可用时"自动对焦虚化"的主体检测后备。
    /// </summary>
    public static class SpectralSaliency
    {
        public const int Size = 64;

        /// <summary>
        /// 输入 64×64 BGRA 像素，输出 64×64 显著性掩膜（0~1，越大越可能是主体）。
        /// </summary>
        public static float[] Compute(byte[] bgra)
        {
            int n = Size;
            var re = new double[n * n];
            var im = new double[n * n];

            // 灰度
            for (int i = 0; i < n * n; i++)
            {
                re[i] = (bgra[i * 4] * 0.114 + bgra[i * 4 + 1] * 0.587 + bgra[i * 4 + 2] * 0.299) / 255.0;
            }

            Fft2D(re, im, n, inverse: false);

            // 对数幅度谱 + 相位
            var logAmp = new double[n * n];
            var phase = new double[n * n];
            for (int i = 0; i < n * n; i++)
            {
                double amp = Math.Sqrt(re[i] * re[i] + im[i] * im[i]);
                logAmp[i] = Math.Log(amp + 1e-9);
                phase[i] = Math.Atan2(im[i], re[i]);
            }

            // 谱残差 = 对数幅度 - 其 3×3 均值平滑
            var smooth = BoxBlur3(logAmp, n);
            for (int i = 0; i < n * n; i++)
            {
                double residual = logAmp[i] - smooth[i];
                double amp = Math.Exp(residual);
                re[i] = amp * Math.Cos(phase[i]);
                im[i] = amp * Math.Sin(phase[i]);
            }

            Fft2D(re, im, n, inverse: true);

            // 平方得显著性图，再平滑
            var sal = new double[n * n];
            for (int i = 0; i < n * n; i++)
            {
                sal[i] = re[i] * re[i] + im[i] * im[i];
            }
            sal = BoxBlur3(sal, n);
            sal = BoxBlur3(sal, n);

            // 中心先验（主体通常偏中心）+ 归一化
            double min = double.MaxValue, max = double.MinValue;
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    double dx = (x - n / 2.0) / (n / 2.0);
                    double dy = (y - n / 2.0) / (n / 2.0);
                    sal[y * n + x] *= Math.Exp(-(dx * dx + dy * dy) * 0.8);
                    double v = sal[y * n + x];
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            }
            double range = Math.Max(1e-12, max - min);

            var mask = new float[n * n];
            for (int i = 0; i < n * n; i++)
            {
                double v = (sal[i] - min) / range;
                // 提升对比让主体更实、背景更空
                mask[i] = (float)Math.Pow(v, 0.7);
            }
            return mask;
        }

        private static double[] BoxBlur3(double[] src, int n)
        {
            var dst = new double[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    double sum = 0;
                    int count = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= n || yy >= n) continue;
                            sum += src[yy * n + xx];
                            count++;
                        }
                    }
                    dst[y * n + x] = sum / count;
                }
            }
            return dst;
        }

        /// <summary>就地 2D FFT（行列分解，radix-2）。inverse 时含 1/N 归一化。</summary>
        private static void Fft2D(double[] re, double[] im, int n, bool inverse)
        {
            var rowRe = new double[n];
            var rowIm = new double[n];
            // 行
            for (int y = 0; y < n; y++)
            {
                Array.Copy(re, y * n, rowRe, 0, n);
                Array.Copy(im, y * n, rowIm, 0, n);
                Fft1D(rowRe, rowIm, inverse);
                Array.Copy(rowRe, 0, re, y * n, n);
                Array.Copy(rowIm, 0, im, y * n, n);
            }
            // 列
            for (int x = 0; x < n; x++)
            {
                for (int y = 0; y < n; y++) { rowRe[y] = re[y * n + x]; rowIm[y] = im[y * n + x]; }
                Fft1D(rowRe, rowIm, inverse);
                for (int y = 0; y < n; y++) { re[y * n + x] = rowRe[y]; im[y * n + x] = rowIm[y]; }
            }
        }

        private static void Fft1D(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            // 位反转重排
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j &= ~bit;
                j |= bit;
                if (i < j)
                {
                    double tr = re[i]; re[i] = re[j]; re[j] = tr;
                    double ti = im[i]; im[i] = im[j]; im[j] = ti;
                }
            }
            // 蝶形
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
                double wRe = Math.Cos(ang), wIm = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double curRe = 1, curIm = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        double tRe = re[b] * curRe - im[b] * curIm;
                        double tIm = re[b] * curIm + im[b] * curRe;
                        re[b] = re[a] - tRe; im[b] = im[a] - tIm;
                        re[a] += tRe; im[a] += tIm;
                        double nRe = curRe * wRe - curIm * wIm;
                        curIm = curRe * wIm + curIm * wRe;
                        curRe = nRe;
                    }
                }
            }
            if (inverse)
            {
                for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
            }
        }
    }
}
