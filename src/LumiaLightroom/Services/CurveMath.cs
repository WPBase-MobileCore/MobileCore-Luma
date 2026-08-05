using System;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 色彩曲线数学：固定 5 个 x 结点（0, .25, .5, .75, 1）的
    /// Fritsch–Carlson 单调三次样条，保证曲线不过冲、不折返。
    /// 曲线编辑器画线与效果链查找表共用同一实现。
    /// </summary>
    public static class CurveMath
    {
        public static readonly double[] KnotX = { 0.0, 0.25, 0.5, 0.75, 1.0 };

        /// <summary>单位曲线（y = x）的 5 个结点 y 值。</summary>
        public static double[] Identity() => new[] { 0.0, 0.25, 0.5, 0.75, 1.0 };

        public static bool IsIdentity(double[] ys)
        {
            for (int i = 0; i < KnotX.Length; i++)
            {
                if (Math.Abs(ys[i] - KnotX[i]) > 0.0005) return false;
            }
            return true;
        }

        /// <summary>在 x∈[0,1] 处求曲线值（Fritsch–Carlson 单调样条）。</summary>
        public static double Evaluate(double[] ys, double x)
        {
            var xs = KnotX;
            int n = xs.Length;
            if (x <= 0) return Clamp01(ys[0]);
            if (x >= 1) return Clamp01(ys[n - 1]);

            // 区间斜率
            double[] d = new double[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                d[i] = (ys[i + 1] - ys[i]) / (xs[i + 1] - xs[i]);
            }
            // 结点切线
            double[] m = new double[n];
            m[0] = d[0];
            m[n - 1] = d[n - 2];
            for (int i = 1; i < n - 1; i++)
            {
                m[i] = (Math.Sign(d[i - 1]) != Math.Sign(d[i]) || d[i - 1] == 0 || d[i] == 0)
                    ? 0
                    : (d[i - 1] + d[i]) / 2;
            }
            // 单调性限制
            for (int i = 0; i < n - 1; i++)
            {
                if (d[i] == 0)
                {
                    m[i] = 0;
                    m[i + 1] = 0;
                    continue;
                }
                double a = m[i] / d[i];
                double b = m[i + 1] / d[i];
                double s = a * a + b * b;
                if (s > 9)
                {
                    double t = 3 / Math.Sqrt(s);
                    m[i] = t * a * d[i];
                    m[i + 1] = t * b * d[i];
                }
            }
            // 定位区间并做 Hermite 插值
            int k = 0;
            while (k < n - 2 && x > xs[k + 1]) k++;
            double h = xs[k + 1] - xs[k];
            double t2 = (x - xs[k]) / h;
            double t3 = t2 * t2;
            double t4 = t3 * t2;
            double y =
                ys[k] * (2 * t4 - 3 * t3 + 1) +
                h * m[k] * (t4 - 2 * t3 + t2) +
                ys[k + 1] * (-2 * t4 + 3 * t3) +
                h * m[k + 1] * (t4 - t3);
            return Clamp01(y);
        }

        /// <summary>生成 256 级查找表：v → channel(master(v))。master/channel 可为 null（单位）。</summary>
        public static float[] BuildTable(double[] master, double[] channel)
        {
            var table = new float[256];
            bool hasMaster = master != null && !IsIdentity(master);
            bool hasChannel = channel != null && !IsIdentity(channel);
            for (int i = 0; i < 256; i++)
            {
                double v = i / 255.0;
                if (hasMaster) v = Evaluate(master, v);
                if (hasChannel) v = Evaluate(channel, v);
                table[i] = (float)v;
            }
            return table;
        }

        private static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);
    }
}
