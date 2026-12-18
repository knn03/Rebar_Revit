using System;
using System.Collections.Generic;

namespace BeamRebarBasic
{
    /// <summary>
    /// Tính vị trí thép đai chia vùng (dùng chung cho engine và hình xem trước).
    /// Đơn vị: cùng đơn vị với tham số truyền vào (feet trong engine, mm trong hộp thoại).
    /// </summary>
    internal static class RebarLayout
    {
        /// <summary>
        /// Trả về danh sách vị trí đai dọc trục dầm (tính từ thanh đai đầu tiên = 0 đến thanh cuối = arrayLen).
        /// Vùng gối mỗi đầu dài zoneLen với bước ≤ sDense; giữa nhịp bước ≤ sMid.
        /// </summary>
        public static List<double> StirrupPositions(double arrayLen, double zoneLen, double sDense, double sMid)
        {
            const double eps = 1e-6;
            var pos = new List<double>();
            if (arrayLen <= eps)
            {
                pos.Add(0);
                return pos;
            }

            zoneLen = Math.Max(0, Math.Min(zoneLen, arrayLen * 0.5));

            AddRange(pos, 0.0, zoneLen, sDense);
            AddRange(pos, arrayLen - zoneLen, arrayLen, sDense);

            double left = zoneLen;
            double right = arrayLen - zoneLen;
            double gap = right - left;
            if (gap > eps)
            {
                int n = (int)Math.Ceiling(gap / sMid - 1e-9);
                if (n < 1) n = 1;
                for (int i = 1; i < n; i++) pos.Add(left + gap * i / n);
            }

            pos.Sort();
            var res = new List<double>(pos.Count);
            for (int i = 0; i < pos.Count; i++)
            {
                if (res.Count == 0 || pos[i] - res[res.Count - 1] > eps * 10) res.Add(pos[i]);
            }
            if (res.Count == 0 || Math.Abs(res[res.Count - 1] - arrayLen) > eps * 10) res.Add(arrayLen);
            return res;
        }

        /// <summary>Thêm các vị trí từ a đến b (bao gồm hai đầu) với bước đều ≤ s.</summary>
        public static void AddRange(List<double> pos, double a, double b, double s)
        {
            if (b < a) return;
            double len = b - a;
            if (len < 1e-6)
            {
                pos.Add(a);
                return;
            }
            if (s <= 1e-6) s = len;
            int n = (int)Math.Ceiling(len / s - 1e-9);
            if (n < 1) n = 1;
            for (int i = 0; i <= n; i++) pos.Add(a + len * i / n);
        }
    }
}
