using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace BeamRebarBasic
{
    /// <summary>
    /// Hệ tọa độ cục bộ của dầm:
    ///   U = phương bề rộng, V = phương chiều cao (hướng lên), W = phương trục dầm.
    ///   Gốc Origin = tâm tiết diện tại giữa chiều dài bê tông (s = 0).
    /// Mọi giá trị theo feet nội bộ của Revit.
    /// </summary>
    internal sealed class BeamSection
    {
        public XYZ Origin;
        public XYZ U;
        public XYZ V;
        public XYZ W;
        public double B;   // bề rộng
        public double H;   // chiều cao
        public double L;   // chiều dài phần bê tông

        public XYZ P(double u, double v, double s)
        {
            return Origin + U * u + V * v + W * s;
        }
    }

    /// <summary>
    /// Đọc hình học dầm một lần duy nhất từ solid lớn nhất (GetInstanceGeometry đã tính cả join/cut).
    /// Không dùng boolean, không quét toàn bộ document -> chi phí rất thấp.
    /// </summary>
    internal static class BeamGeometryReader
    {
        public static bool TryRead(FamilyInstance beam, Options geomOptions, out BeamSection section, out string error)
        {
            section = null;
            error = null;

            var loc = beam.Location as LocationCurve;
            var axis = loc != null ? loc.Curve as Line : null;
            if (axis == null)
            {
                error = "không phải dầm thẳng (LocationCurve không phải Line)";
                return false;
            }

            XYZ w = axis.Direction.Normalize();
            XYZ v = XYZ.BasisZ - w * w.DotProduct(XYZ.BasisZ);
            if (v.GetLength() < 1e-3)
            {
                error = "dầm đứng, không hỗ trợ";
                return false;
            }
            v = v.Normalize();
            XYZ u = v.CrossProduct(w).Normalize();

            Solid solid = FindMainSolid(beam, geomOptions);
            if (solid == null)
            {
                error = "không đọc được khối hình học (solid) của dầm";
                return false;
            }

            double minU = double.MaxValue, maxU = double.MinValue;
            double minV = double.MaxValue, maxV = double.MinValue;
            double minW = double.MaxValue, maxW = double.MinValue;

            EdgeArray edges = solid.Edges;
            int edgeCount = edges.Size;
            for (int i = 0; i < edgeCount; i++)
            {
                IList<XYZ> pts;
                try
                {
                    pts = edges.get_Item(i).Tessellate();
                }
                catch
                {
                    continue;
                }
                for (int k = 0; k < pts.Count; k++)
                {
                    XYZ p = pts[k];
                    double pu = p.DotProduct(u);
                    double pv = p.DotProduct(v);
                    double pw = p.DotProduct(w);
                    if (pu < minU) minU = pu;
                    if (pu > maxU) maxU = pu;
                    if (pv < minV) minV = pv;
                    if (pv > maxV) maxV = pv;
                    if (pw < minW) minW = pw;
                    if (pw > maxW) maxW = pw;
                }
            }

            if (minU > maxU)
            {
                error = "khối hình học rỗng";
                return false;
            }

            double b = maxU - minU;
            double h = maxV - minV;
            double l = maxW - minW;
            // Ngưỡng an toàn: 0.2 ft ~ 61 mm; dầm nhỏ hơn thế coi như hình học lỗi.
            if (b < 0.2 || h < 0.2 || l < 0.3)
            {
                error = "kích thước hình học không hợp lệ";
                return false;
            }

            double cu = (minU + maxU) * 0.5;
            double cv = (minV + maxV) * 0.5;
            double cw = (minW + maxW) * 0.5;

            section = new BeamSection
            {
                Origin = u * cu + v * cv + w * cw,
                U = u,
                V = v,
                W = w,
                B = b,
                H = h,
                L = l
            };
            return true;
        }

        internal static Solid FindMainSolid(FamilyInstance beam, Options geomOptions)
        {
            GeometryElement geom = beam.get_Geometry(geomOptions);
            if (geom == null) return null;
            Solid best = null;
            double bestVolume = 0.0;
            Collect(geom, ref best, ref bestVolume);
            return best;
        }

        private static void Collect(GeometryElement geom, ref Solid best, ref double bestVolume)
        {
            foreach (GeometryObject go in geom)
            {
                var s = go as Solid;
                if (s != null)
                {
                    if (s.Volume > bestVolume)
                    {
                        best = s;
                        bestVolume = s.Volume;
                    }
                    continue;
                }
                var gi = go as GeometryInstance;
                if (gi != null)
                {
                    // GetInstanceGeometry(): toạ độ project + đã áp dụng join/cut.
                    GeometryElement inst = gi.GetInstanceGeometry();
                    if (inst != null) Collect(inst, ref best, ref bestVolume);
                }
            }
        }
    }
}
