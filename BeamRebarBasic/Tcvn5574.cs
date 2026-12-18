using System;

namespace BeamRebarBasic
{
    /// <summary>
    /// Các giới hạn cấu tạo lấy trực tiếp từ TCVN 5574:2018, chương 10 "Yêu cầu cấu tạo".
    /// Mọi giá trị nội bộ là feet (đơn vị của Revit); các hàm nhận/trả mm được ghi rõ.
    /// </summary>
    internal static class Tcvn5574
    {
        public const double FtPerMm = 1.0 / 304.8;

        public static double Mm(double mm)
        {
            return mm * FtPerMm;
        }

        public static double ToMm(double ft)
        {
            return ft / FtPerMm;
        }

        /// <summary>
        /// 10.3.1.2 - Bảng 19: chiều dày tối thiểu của lớp bê tông bảo vệ (cốt thép chịu lực).
        /// Điều kiện 1: trong nhà khô (20), 2: trong nhà ẩm &gt;75% (25), 3: ngoài trời (30), 4: trong đất (40).
        /// </summary>
        public static double MinCover(int condition)
        {
            switch (condition)
            {
                case 2: return Mm(25);
                case 3: return Mm(30);
                case 4: return Mm(40);
                default: return Mm(20);
            }
        }

        /// <summary>
        /// 10.3.2: khoảng cách thông thủy tối thiểu giữa các thanh cốt thép dọc.
        /// - lớp 1-2 nằm dưới: 25 mm; lớp 1-2 nằm trên: 30 mm;
        /// - từ lớp thứ 3 trở lên (phía dưới): 50 mm.
        /// Luôn không nhỏ hơn đường kính thanh lớn nhất (xử lý ở nơi gọi).
        /// </summary>
        public static double MinClearSpacing(bool isTop, int layerIndex)
        {
            if (layerIndex >= 3) return Mm(50);
            return isTop ? Mm(30) : Mm(25);
        }

        /// <summary>10.3.3.3: khoảng cách tối đa giữa trục các thanh thép dọc trong dầm/bản.</summary>
        public static double MaxAxisSpacing(double h)
        {
            return h <= Mm(150) ? Mm(200) : Math.Min(1.5 * h, Mm(400));
        }

        /// <summary>10.3.4.3: bước đai tối đa trên đoạn có lực cắt tính toán (vùng gối).</summary>
        public static double MaxStirrupSpacingDense(double h0, bool highStrengthConcrete)
        {
            return Math.Min(0.5 * h0, Mm(highStrengthConcrete ? 250 : 300));
        }

        /// <summary>10.3.4.3: bước đai tối đa trên đoạn lực cắt chỉ do bê tông chịu (giữa nhịp).</summary>
        public static double MaxStirrupSpacingMid(double h0, bool highStrengthConcrete)
        {
            return Math.Min(0.75 * h0, Mm(highStrengthConcrete ? 400 : 500));
        }

        /// <summary>10.3.4.2: đường kính đai tối thiểu (khung buộc) trong cấu kiện chịu uốn.</summary>
        public static double MinStirrupDia(double maxLongDia, bool highStrengthConcrete)
        {
            return Math.Max(0.25 * maxLongDia, Mm(highStrengthConcrete ? 8 : 6));
        }

        /// <summary>
        /// 10.3.5.5: chiều dài neo thực tế không nhỏ hơn 15ds và 200 mm.
        /// Dùng làm đoạn kéo dài tối thiểu của thanh lớp 2/3 khi cắt thép.
        /// </summary>
        public static double MinAnchorage(double dia)
        {
            return Math.Max(15.0 * dia, Mm(200));
        }
    }
}
