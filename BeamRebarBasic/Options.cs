using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace BeamRebarBasic
{
    /// <summary>Phạm vi bố trí của lớp thép dọc phụ (lớp 2, 3).</summary>
    internal enum BarScope
    {
        FullSpan = 0,   // suốt dầm
        EndZones = 1,   // chỉ 2 đầu dầm (vùng gối)
        MidSpan = 2     // chỉ giữa nhịp
    }

    /// <summary>Thông số người dùng nhập. Đơn vị ngoài cùng là mm (khác với feet nội bộ của Revit).</summary>
    internal sealed class RebarOptions
    {
        // Thép dọc lớp trên
        public double TopDiaMm = 20;
        public int TopCount = 2;
        public double Top2DiaMm = 18;
        public int Top2Count = 0;
        public BarScope Top2Scope = BarScope.EndZones;
        public double Top3DiaMm = 18;
        public int Top3Count = 0;
        public BarScope Top3Scope = BarScope.EndZones;

        // Thép dọc lớp dưới
        public double BotDiaMm = 20;
        public int BotCount = 3;
        public double Bot2DiaMm = 18;
        public int Bot2Count = 0;
        public BarScope Bot2Scope = BarScope.MidSpan;
        public double Bot3DiaMm = 18;
        public int Bot3Count = 0;
        public BarScope Bot3Scope = BarScope.MidSpan;

        // Thép đai (0 = tự động lấy giới hạn lớn nhất theo TCVN 5574:2018 - 10.3.4.3)
        public double StirrupDiaMm = 8;
        public double StirrupDenseMm = 0;
        public double StirrupMidMm = 0;

        // Chiều dài vùng đai dày ở mỗi đầu dầm (0 = tự động: L/4, không nhỏ hơn 500 mm, không lớn hơn L/3)
        public double ZoneLenMm = 0;

        public bool HighStrengthConcrete = false; // bê tông cấp B70 - B100 (10.3.4.3)

        public bool AutoCover = true;
        public double CoverMm = 25;
        public int CoverCondition = 1;            // Bảng 19

        public bool SideBars = true;              // thép cấu tạo mặt bên khi h > 700 mm (10.4.13)
        public bool BendAnchorage = true;         // bẻ neo 90° ở đầu thanh dọc (đoạn kết thúc)
        public bool MergeCollinear = true;        // nối thanh dọc liên tục qua dầm thẳng hàng, cùng cao độ/tiết diện
        public bool ColumnRebar = true;           // vẽ thép cột sơ bộ (4 thanh góc + đai) làm gối neo cho thép dầm
        public bool ReplaceOld = true;
        public bool HideInOther3DViews = true;

        private static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BeamRebarBasic", "settings.txt");
            }
        }

        public static RebarOptions Load()
        {
            var o = new RebarOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    double d;
                    int n;
                    bool b;
                    switch (key)
                    {
                        case "TopDia": if (TryDouble(val, out d)) o.TopDiaMm = d; break;
                        case "TopCount": if (int.TryParse(val, out n)) o.TopCount = n; break;
                        case "Top2Dia": if (TryDouble(val, out d)) o.Top2DiaMm = d; break;
                        case "Top2Count": if (int.TryParse(val, out n)) o.Top2Count = n; break;
                        case "Top2Scope": if (TryInt(val, out n)) o.Top2Scope = (BarScope)n; break;
                        case "Top3Dia": if (TryDouble(val, out d)) o.Top3DiaMm = d; break;
                        case "Top3Count": if (int.TryParse(val, out n)) o.Top3Count = n; break;
                        case "Top3Scope": if (TryInt(val, out n)) o.Top3Scope = (BarScope)n; break;
                        case "BotDia": if (TryDouble(val, out d)) o.BotDiaMm = d; break;
                        case "BotCount": if (int.TryParse(val, out n)) o.BotCount = n; break;
                        case "Bot2Dia": if (TryDouble(val, out d)) o.Bot2DiaMm = d; break;
                        case "Bot2Count": if (int.TryParse(val, out n)) o.Bot2Count = n; break;
                        case "Bot2Scope": if (TryInt(val, out n)) o.Bot2Scope = (BarScope)n; break;
                        case "Bot3Dia": if (TryDouble(val, out d)) o.Bot3DiaMm = d; break;
                        case "Bot3Count": if (int.TryParse(val, out n)) o.Bot3Count = n; break;
                        case "Bot3Scope": if (TryInt(val, out n)) o.Bot3Scope = (BarScope)n; break;
                        case "StirrupDia": if (TryDouble(val, out d)) o.StirrupDiaMm = d; break;
                        case "StirrupDense": if (TryDouble(val, out d)) o.StirrupDenseMm = d; break;
                        case "StirrupMid": if (TryDouble(val, out d)) o.StirrupMidMm = d; break;
                        case "ZoneLen": if (TryDouble(val, out d)) o.ZoneLenMm = d; break;
                        case "HighStrength": if (bool.TryParse(val, out b)) o.HighStrengthConcrete = b; break;
                        case "AutoCover": if (bool.TryParse(val, out b)) o.AutoCover = b; break;
                        case "Cover": if (TryDouble(val, out d)) o.CoverMm = d; break;
                        case "CoverCondition": if (int.TryParse(val, out n)) o.CoverCondition = n; break;
                        case "SideBars": if (bool.TryParse(val, out b)) o.SideBars = b; break;
                        case "BendAnchorage": if (bool.TryParse(val, out b)) o.BendAnchorage = b; break;
                        case "MergeCollinear": if (bool.TryParse(val, out b)) o.MergeCollinear = b; break;
                        case "ColumnRebar": if (bool.TryParse(val, out b)) o.ColumnRebar = b; break;
                        case "ReplaceOld": if (bool.TryParse(val, out b)) o.ReplaceOld = b; break;
                        case "HideInOther3DViews": if (bool.TryParse(val, out b)) o.HideInOther3DViews = b; break;
                    }
                }
            }
            catch
            {
                // Không đọc được file cấu hình thì dùng mặc định.
            }
            return o;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[]
                {
                    "TopDia=" + R(TopDiaMm),
                    "TopCount=" + TopCount.ToString(CultureInfo.InvariantCulture),
                    "Top2Dia=" + R(Top2DiaMm),
                    "Top2Count=" + Top2Count.ToString(CultureInfo.InvariantCulture),
                    "Top2Scope=" + ((int)Top2Scope).ToString(CultureInfo.InvariantCulture),
                    "Top3Dia=" + R(Top3DiaMm),
                    "Top3Count=" + Top3Count.ToString(CultureInfo.InvariantCulture),
                    "Top3Scope=" + ((int)Top3Scope).ToString(CultureInfo.InvariantCulture),
                    "BotDia=" + R(BotDiaMm),
                    "BotCount=" + BotCount.ToString(CultureInfo.InvariantCulture),
                    "Bot2Dia=" + R(Bot2DiaMm),
                    "Bot2Count=" + Bot2Count.ToString(CultureInfo.InvariantCulture),
                    "Bot2Scope=" + ((int)Bot2Scope).ToString(CultureInfo.InvariantCulture),
                    "Bot3Dia=" + R(Bot3DiaMm),
                    "Bot3Count=" + Bot3Count.ToString(CultureInfo.InvariantCulture),
                    "Bot3Scope=" + ((int)Bot3Scope).ToString(CultureInfo.InvariantCulture),
                    "StirrupDia=" + R(StirrupDiaMm),
                    "StirrupDense=" + R(StirrupDenseMm),
                    "StirrupMid=" + R(StirrupMidMm),
                    "ZoneLen=" + R(ZoneLenMm),
                    "HighStrength=" + HighStrengthConcrete,
                    "AutoCover=" + AutoCover,
                    "Cover=" + R(CoverMm),
                    "CoverCondition=" + CoverCondition.ToString(CultureInfo.InvariantCulture),
                    "SideBars=" + SideBars,
                    "BendAnchorage=" + BendAnchorage,
                    "MergeCollinear=" + MergeCollinear,
                    "ColumnRebar=" + ColumnRebar,
                    "ReplaceOld=" + ReplaceOld,
                    "HideInOther3DViews=" + HideInOther3DViews
                });
            }
            catch
            {
                // Ghi cấu hình thất bại không ảnh hưởng chức năng chính.
            }
        }

        private static string R(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool TryDouble(string s, out double d)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        private static bool TryInt(string s, out int n)
        {
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
        }
    }

    /// <summary>Một dòng trong combobox chọn loại thanh thép (RebarBarType).</summary>
    internal sealed class BarTypeItem
    {
        public readonly RebarBarType Type;
        public readonly double DiaMm;
        public readonly string Text;

        public BarTypeItem(RebarBarType type)
        {
            Type = type;
            DiaMm = type.BarNominalDiameter * 304.8;
            Text = type.Name + "   (" + DiaMm.ToString("0.#", CultureInfo.InvariantCulture) + " mm)";
        }

        public override string ToString()
        {
            return Text;
        }
    }

    internal static class BarTypeCatalog
    {
        public static List<BarTypeItem> Load(Document doc)
        {
            var items = new List<BarTypeItem>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)))
            {
                var t = e as RebarBarType;
                if (t != null) items.Add(new BarTypeItem(t));
            }
            items.Sort((a, b) =>
            {
                int c = a.DiaMm.CompareTo(b.DiaMm);
                return c != 0 ? c : string.CompareOrdinal(a.Text, b.Text);
            });
            return items;
        }

        public static BarTypeItem FindNearest(List<BarTypeItem> items, double diaMm)
        {
            BarTypeItem best = items[0];
            double bestDiff = Math.Abs(best.DiaMm - diaMm);
            for (int i = 1; i < items.Count; i++)
            {
                double diff = Math.Abs(items[i].DiaMm - diaMm);
                if (diff < bestDiff)
                {
                    best = items[i];
                    bestDiff = diff;
                }
            }
            return best;
        }

        /// <summary>Chọn loại thanh có đường kính nhỏ nhất nhưng không nhỏ hơn yêu cầu (dùng cho đai).</summary>
        public static BarTypeItem FindAtLeast(List<BarTypeItem> items, double diaMm)
        {
            BarTypeItem best = null;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].DiaMm + 1e-6 >= diaMm)
                {
                    if (best == null || items[i].DiaMm < best.DiaMm) best = items[i];
                }
            }
            return best;
        }
    }
}
