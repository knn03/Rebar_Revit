using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace BeamRebarBasic
{
    /// <summary>Thông số người dùng nhập. Đơn vị ngoài cùng là mm (khác với feet nội bộ của Revit).</summary>
    internal sealed class RebarOptions
    {
        public double TopDiaMm = 20;
        public int TopCount = 2;
        public double BotDiaMm = 20;
        public int BotCount = 3;
        public double StirrupDiaMm = 8;
        public double StirrupSpacingMm = 150;
        public bool AutoCover = true;
        public double CoverMm = 25;
        public bool ReplaceOld = true;
        public bool HideInOther3DViews = true;

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BeamRebarBasic", "settings.txt");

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
                        case "BotDia": if (TryDouble(val, out d)) o.BotDiaMm = d; break;
                        case "BotCount": if (int.TryParse(val, out n)) o.BotCount = n; break;
                        case "StirrupDia": if (TryDouble(val, out d)) o.StirrupDiaMm = d; break;
                        case "StirrupSpacing": if (TryDouble(val, out d)) o.StirrupSpacingMm = d; break;
                        case "AutoCover": if (bool.TryParse(val, out b)) o.AutoCover = b; break;
                        case "Cover": if (TryDouble(val, out d)) o.CoverMm = d; break;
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
                    "TopDia=" + TopDiaMm.ToString("R", CultureInfo.InvariantCulture),
                    "TopCount=" + TopCount.ToString(CultureInfo.InvariantCulture),
                    "BotDia=" + BotDiaMm.ToString("R", CultureInfo.InvariantCulture),
                    "BotCount=" + BotCount.ToString(CultureInfo.InvariantCulture),
                    "StirrupDia=" + StirrupDiaMm.ToString("R", CultureInfo.InvariantCulture),
                    "StirrupSpacing=" + StirrupSpacingMm.ToString("R", CultureInfo.InvariantCulture),
                    "AutoCover=" + AutoCover,
                    "Cover=" + CoverMm.ToString("R", CultureInfo.InvariantCulture),
                    "ReplaceOld=" + ReplaceOld,
                    "HideInOther3DViews=" + HideInOther3DViews
                });
            }
            catch
            {
                // Ghi cấu hình thất bại không ảnh hưởng chức năng chính.
            }
        }

        private static bool TryDouble(string s, out double d)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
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
    }
}
