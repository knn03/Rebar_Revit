using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace BeamRebarBasic
{
    /// <summary>
    /// Hình học cột bê tông (tiết diện chữ nhật, trục đứng) — chỉ đủ dùng để:
    ///   1) tìm cột tại 2 đầu dầm cho thép dọc dầm neo vào;
    ///   2) vẽ khung thép cột sơ bộ (4 thanh góc + đai) làm gối neo.
    /// Chưa phải thiết kế cốt thép cột đầy đủ.
    /// </summary>
    internal sealed class ColumnSection
    {
        public FamilyInstance Column;
        public XYZ Origin;      // tâm hình học (toạ độ project); Origin.Z = cao độ giữa cột
        public XYZ U, V;        // trục ngang của cột (V = Z × U)
        public double B;        // kích thước tiết diện theo U (feet)
        public double H;        // kích thước tiết diện theo V (feet)
        public double MinZ;     // cao độ chân cột
        public double MaxZ;     // cao độ đỉnh cột
        public double Cover;    // lớp bảo vệ dùng cho cột (feet)

        /// <summary>Điểm trong hệ cột: u, v theo trục ngang; z là cao độ tuyệt đối (world Z).</summary>
        public XYZ P(double u, double v, double z)
        {
            return new XYZ(Origin.X + U.X * u + V.X * v, Origin.Y + U.Y * u + V.Y * v, z);
        }
    }

    internal static class ColumnGeometryReader
    {
        public static bool TryRead(FamilyInstance column, Options geomOptions, out ColumnSection section, out string error)
        {
            section = null;
            error = null;
            if (column == null)
            {
                error = "cột null";
                return false;
            }

            // Chỉ hỗ trợ cột thẳng đứng.
            var loc = column.Location as LocationCurve;
            var axis = loc != null ? loc.Curve as Line : null;
            if (axis != null)
            {
                XYZ dir = axis.Direction;
                if (Math.Abs(dir.Z) < 0.9)
                {
                    error = "cột không thẳng đứng";
                    return false;
                }
            }

            // Trục ngang lấy từ hướng family instance, chiếu lên mặt phẳng ngang.
            XYZ u;
            try
            {
                XYZ bx = column.GetTransform().BasisX;
                u = new XYZ(bx.X, bx.Y, 0);
            }
            catch
            {
                u = XYZ.BasisX;
            }
            if (u.GetLength() < 1e-3)
            {
                try
                {
                    XYZ by = column.GetTransform().BasisY;
                    u = new XYZ(by.X, by.Y, 0);
                }
                catch
                {
                    u = XYZ.BasisX;
                }
            }
            if (u.GetLength() < 1e-3) u = XYZ.BasisX;
            u = u.Normalize();
            XYZ v = XYZ.BasisZ.CrossProduct(u).Normalize();

            Solid solid = BeamGeometryReader.FindMainSolid(column, geomOptions);
            if (solid == null)
            {
                error = "không đọc được khối hình học cột";
                return false;
            }

            double minU = double.MaxValue, maxU = double.MinValue;
            double minV = double.MaxValue, maxV = double.MinValue;
            double minZ = double.MaxValue, maxZ = double.MinValue;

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
                    if (pu < minU) minU = pu;
                    if (pu > maxU) maxU = pu;
                    if (pv < minV) minV = pv;
                    if (pv > maxV) maxV = pv;
                    if (p.Z < minZ) minZ = p.Z;
                    if (p.Z > maxZ) maxZ = p.Z;
                }
            }

            if (minU > maxU || minZ > maxZ)
            {
                error = "khối hình học cột rỗng";
                return false;
            }

            double b = maxU - minU;
            double h = maxV - minV;
            double height = maxZ - minZ;
            if (b < 0.2 || h < 0.2 || height < 0.3)
            {
                error = "kích thước cột không hợp lệ";
                return false;
            }

            XYZ origin = u * ((minU + maxU) * 0.5) + v * ((minV + maxV) * 0.5) + XYZ.BasisZ * ((minZ + maxZ) * 0.5);
            section = new ColumnSection
            {
                Column = column,
                Origin = origin,
                U = u,
                V = v,
                B = b,
                H = h,
                MinZ = minZ,
                MaxZ = maxZ
            };
            return true;
        }
    }
}
