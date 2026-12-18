using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace BeamRebarBasic
{
    internal sealed class EngineResult
    {
        public int BeamsOk;
        public int SetsCreated;
        public int OldDeleted;
        public double ElapsedMs;
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Phần lõi: tính vị trí và tạo thép. Tối ưu hiệu năng theo hướng:
    ///   - Mỗi dầm chỉ 3 Rebar element (lớp trên, lớp dưới, đai) nhờ layout rule của Revit
    ///     (FixedNumber / MaximumSpacing) thay vì tạo từng thanh -> giảm hàng chục lần số element.
    ///   - Toàn bộ dầm trong 1 Transaction, không gọi Regenerate trong vòng lặp.
    ///   - Không tạo constraint thủ công; tận dụng constraint mặc định của Revit khi tạo shape-driven rebar.
    /// </summary>
    internal sealed class RebarEngine
    {
        public const string Marker = "BeamRebarBasic";
        private const double FtPerMm = 1.0 / 304.8;

        private static double Mm(double mm)
        {
            return mm * FtPerMm;
        }

        public EngineResult Run(Document doc, IList<FamilyInstance> beams, RebarOptions opt)
        {
            var sw = Stopwatch.StartNew();
            var result = new EngineResult();

            // ---------- 1. Chuẩn bị tài nguyên dùng chung: chỉ quét document vài lần ----------
            List<BarTypeItem> catalog = BarTypeCatalog.Load(doc);
            if (catalog.Count == 0)
            {
                throw new InvalidOperationException(
                    "Mô hình chưa có Rebar Bar Type (kiểu thanh thép). Hãy tạo hoặc load ít nhất một loại thanh thép (ví dụ Ø8, Ø20) rồi chạy lại.");
            }

            RebarBarType topBar = BarTypeCatalog.FindNearest(catalog, opt.TopDiaMm).Type;
            RebarBarType botBar = BarTypeCatalog.FindNearest(catalog, opt.BotDiaMm).Type;
            RebarBarType stirBar = BarTypeCatalog.FindNearest(catalog, opt.StirrupDiaMm).Type;

            List<RebarShape> shapes = new FilteredElementCollector(doc)
                .OfClass(typeof(RebarShape)).Cast<RebarShape>().ToList();
            if (shapes.Count == 0)
            {
                throw new InvalidOperationException(
                    "Mô hình chưa có Rebar Shape nào. Hãy load thư viện Rebar Shapes (Insert > Load Family > Structural Rebar Shapes, " +
                    @"ví dụ E:\rvt2025\Libraries\English\US\Structural Rebar Shapes) rồi chạy lại.");
            }
            if (!shapes.Any(s => s.RebarStyle == RebarStyle.Standard))
            {
                throw new InvalidOperationException("Mô hình chưa có Rebar Shape loại Standard (thanh thẳng). Hãy load thêm shape thanh thẳng rồi chạy lại.");
            }
            if (!shapes.Any(s => s.RebarStyle == RebarStyle.StirrupTie))
            {
                throw new InvalidOperationException("Mô hình chưa có Rebar Shape loại Stirrup/Tie (thép đai). Hãy load thêm shape đai kín rồi chạy lại.");
            }

            RebarHookType hook = PickStirrupHook(doc);
            var geomOptions = new Options
            {
                ComputeReferences = false,
                DetailLevel = ViewDetailLevel.Fine,
                IncludeNonVisibleObjects = false
            };

            // Danh sách 3D view khác view đang mở: tắt "unobscured" cho thép mới để các view 3D khác không phải dựng hình mọi thanh.
            List<View3D> other3DViews = null;
            if (opt.HideInOther3DViews)
            {
                ElementId activeId = doc.ActiveView != null ? doc.ActiveView.Id : ElementId.InvalidElementId;
                other3DViews = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                    .Where(v => v != null && !v.IsTemplate && !v.Id.Equals(activeId))
                    .ToList();
            }

            double stirSpacing = Mm(opt.StirrupSpacingMm);

            // ---------- 2. Một transaction duy nhất cho cả batch ----------
            using (var tx = new Transaction(doc, "Beam Rebar Basic"))
            {
                var fho = tx.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new WarningSwallower());
                fho.SetClearAfterRollback(true);
                fho.SetForcedModalHandling(false);
                tx.SetFailureHandlingOptions(fho);

                tx.Start();
                bool committed = false;
                try
                {
                    if (opt.ReplaceOld)
                    {
                        result.OldDeleted = DeleteOld(doc, beams);
                    }

                    foreach (FamilyInstance beam in beams)
                    {
                        var created = new List<ElementId>(3);
                        string err;
                        try
                        {
                            if (!RebarHostData.IsValidHost(beam))
                            {
                                result.Warnings.Add("Dầm " + beam.Id + ": bỏ qua - không phải cấu kiện bê tông có thể chứa thép (kiểm tra vật liệu kết cấu).");
                                continue;
                            }

                            BeamSection sec;
                            if (!BeamGeometryReader.TryRead(beam, geomOptions, out sec, out err))
                            {
                                result.Warnings.Add("Dầm " + beam.Id + ": bỏ qua - " + err + ".");
                                continue;
                            }

                            double cover = ResolveCover(beam, opt);
                            if (CreateForBeam(doc, beam, sec, cover, opt.TopCount, opt.BotCount, stirSpacing,
                                    topBar, botBar, stirBar, hook, other3DViews, created, out err))
                            {
                                result.BeamsOk++;
                                result.SetsCreated += created.Count;
                            }
                            else
                            {
                                DeleteQuietly(doc, created);
                                result.Warnings.Add("Dầm " + beam.Id + ": bỏ qua - " + err + ".");
                            }
                        }
                        catch (Exception ex)
                        {
                            // Một dầm lỗi không được kéo đổ cả batch.
                            DeleteQuietly(doc, created);
                            result.Warnings.Add("Dầm " + beam.Id + ": lỗi - " + ex.Message);
                        }
                    }

                    tx.Commit();
                    committed = true;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add("Lỗi giao dịch, đã hoàn tác toàn bộ: " + ex.Message);
                    if (tx.GetStatus() == TransactionStatus.Started)
                    {
                        try { tx.RollBack(); } catch { }
                    }
                }

                if (!committed)
                {
                    result.BeamsOk = 0;
                    result.SetsCreated = 0;
                    result.OldDeleted = 0;
                }
            }

            sw.Stop();
            result.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return result;
        }

        // =====================================================================
        //  Tạo thép cho 1 dầm
        // =====================================================================
        private static bool CreateForBeam(
            Document doc, Element beam, BeamSection sec, double cover, int topCount, int botCount, double stirSpacing,
            RebarBarType topBar, RebarBarType botBar, RebarBarType stirBar, RebarHookType hook,
            List<View3D> other3DViews, List<ElementId> created, out string error)
        {
            error = null;

            double ds = Diameter(stirBar);
            double inset = cover + ds * 0.5;               // tim thép đai cách mặt bê tông: cover + ds/2

            // Hình chữ nhật tim thép đai
            double uS0 = -sec.B * 0.5 + inset;
            double uS1 = sec.B * 0.5 - inset;
            double vS0 = -sec.H * 0.5 + inset;
            double vS1 = sec.H * 0.5 - inset;
            if (uS1 - uS0 < ds * 0.5 || vS1 - vS0 < ds * 0.5)
            {
                error = "tiết diện dầm quá nhỏ so với lớp bảo vệ + đường kính đai";
                return false;
            }

            // Thép dọc lớp trên + lớp dưới
            if (!CreateLongLayer(doc, beam, sec, cover, ds, topBar, topCount, true, uS0, uS1, vS0, vS1,
                    other3DViews, created, out error))
            {
                return false;
            }
            if (!CreateLongLayer(doc, beam, sec, cover, ds, botBar, botCount, false, uS0, uS1, vS0, vS1,
                    other3DViews, created, out error))
            {
                return false;
            }

            // Thép đai: vòng kín chữ nhật nằm trong mặt phẳng vuông góc trục dầm (normal = W),
            // bố trí dọc trục bằng Maximum Spacing (Revit tự tính số thanh, đảm bảo bước <= yêu cầu).
            double s0 = -sec.L * 0.5 + inset;
            double arrayLength = sec.L - 2.0 * inset;
            if (arrayLength <= 1e-4)
            {
                error = "chiều dài dầm quá nhỏ so với lớp bảo vệ";
                return false;
            }

            XYZ a = sec.P(uS0, vS0, s0);
            XYZ b = sec.P(uS1, vS0, s0);
            XYZ c = sec.P(uS1, vS1, s0);
            XYZ d = sec.P(uS0, vS1, s0);
            var loop = new List<Curve>(4)
            {
                Line.CreateBound(a, b),
                Line.CreateBound(b, c),
                Line.CreateBound(c, d),
                Line.CreateBound(d, a)
            };

            Rebar stirrup = CreateStirrup(doc, beam, stirBar, hook, sec.W, loop);
            if (stirrup == null)
            {
                error = "Revit không tạo được thép đai (thiếu Rebar Shape đai kín chữ nhật hoặc hook phù hợp)";
                return false;
            }
            Mark(stirrup);
            created.Add(stirrup.Id);
            HideInOtherViews(stirrup, other3DViews);
            stirrup.GetShapeDrivenAccessor().SetLayoutAsMaximumSpacing(stirSpacing, arrayLength, true, true, true);
            return true;
        }

        /// <summary>
        /// Tạo 1 bộ thép dọc (1 Rebar element) gồm 'count' thanh phân bố đều theo bề rộng dầm.
        /// </summary>
        private static bool CreateLongLayer(
            Document doc, Element beam, BeamSection sec, double cover, double ds,
            RebarBarType barType, int count, bool isTop, double uS0, double uS1, double vS0, double vS1,
            List<View3D> other3DViews, List<ElementId> created, out string error)
        {
            error = null;
            string name = isTop ? "lớp trên" : "lớp dưới";
            double dl = Diameter(barType);

            // Tim thanh dọc nằm bên trong tim thép đai: cộng thêm ds/2 (bán kính đai) + dl/2 (bán kính thanh)
            double u0 = uS0 + ds * 0.5 + dl * 0.5;
            double u1 = uS1 - ds * 0.5 - dl * 0.5;
            double vc = isTop ? vS1 - ds * 0.5 - dl * 0.5 : vS0 + ds * 0.5 + dl * 0.5;
            if (u1 < u0 - 1e-6)
            {
                error = name + ": tiết diện không đủ chỗ cho lớp bảo vệ + đai + thép dọc";
                return false;
            }

            // Thanh chạy hết chiều dài bê tông, chừa lớp bảo vệ ở 2 đầu.
            double sA = -sec.L * 0.5 + cover + dl * 0.5;
            double sB = sec.L * 0.5 - cover - dl * 0.5;
            if (sB <= sA)
            {
                error = name + ": dầm quá ngắn so với lớp bảo vệ";
                return false;
            }

            XYZ p0 = sec.P(u0, vc, sA);
            XYZ p1 = sec.P(u0, vc, sB);
            var curves = new List<Curve>(1) { Line.CreateBound(p0, p1) };

            // normal = +U: thanh nằm trong mặt phẳng (W, V), hướng phân bố (normal) là +U (bề rộng dầm).
            Rebar rb = CreateStandard(doc, beam, barType, sec.U, curves);
            if (rb == null)
            {
                error = name + ": Revit không tạo được thanh thép (thiếu Rebar Shape thanh thẳng?)";
                return false;
            }
            Mark(rb);
            created.Add(rb.Id);
            HideInOtherViews(rb, other3DViews);

            RebarShapeDrivenAccessor acc = rb.GetShapeDrivenAccessor();
            double dist = u1 - u0;
            if (count <= 1 || dist < 1e-5)
            {
                acc.SetLayoutAsSingle();
            }
            else
            {
                // includeFirstBar = includeLastBar = true -> tạo đúng 'count' thanh, thanh đầu ở u0, thanh cuối ở u1.
                acc.SetLayoutAsFixedNumber(count, dist, true, true, true);
            }
            return true;
        }

        // =====================================================================
        //  Tạo Rebar từ curves + các hàm phụ trợ
        // =====================================================================
        private static Rebar CreateStandard(Document doc, Element host, RebarBarType barType, XYZ normal, IList<Curve> curves)
        {
            try
            {
                Rebar rb = Rebar.CreateFromCurves(doc, RebarStyle.Standard, barType, null, null, host, normal, curves,
                    RebarHookOrientation.Left, RebarHookOrientation.Left, true, false);
                if (rb != null) return rb;
            }
            catch (Exception)
            {
                // Không tìm thấy shape phù hợp -> thử để Revit tự sinh shape từ các shape đang có.
            }
            try
            {
                return Rebar.CreateFromCurves(doc, RebarStyle.Standard, barType, null, null, host, normal, curves,
                    RebarHookOrientation.Left, RebarHookOrientation.Left, true, true);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Rebar CreateStirrup(Document doc, Element host, RebarBarType barType, RebarHookType hook, XYZ normal, IList<Curve> loop)
        {
            RebarHookOrientation[,] pairs =
            {
                { RebarHookOrientation.Left, RebarHookOrientation.Left },
                { RebarHookOrientation.Right, RebarHookOrientation.Right },
                { RebarHookOrientation.Left, RebarHookOrientation.Right },
                { RebarHookOrientation.Right, RebarHookOrientation.Left }
            };

            // Thứ tự thử: có hook + shape có sẵn -> không hook + shape có sẵn -> có hook + tự sinh shape -> không hook + tự sinh shape.
            RebarHookType[] hookOptions = hook != null ? new RebarHookType[] { hook, null } : new RebarHookType[] { null };
            bool[] newShapeOptions = { false, true };
            foreach (bool createNew in newShapeOptions)
            {
                foreach (RebarHookType h in hookOptions)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        RebarHookOrientation so = pairs[i, 0];
                        RebarHookOrientation eo = pairs[i, 1];
                        try
                        {
                            Rebar rb = Rebar.CreateFromCurves(doc, RebarStyle.StirrupTie, barType, h, h, host, normal, loop,
                                so, eo, true, createNew);
                            if (rb != null) return rb;
                        }
                        catch (Exception)
                        {
                            // Tổ hợp orientation/shape không phù hợp -> thử tổ hợp khác.
                        }
                    }
                }
            }
            return null;
        }

        private static RebarHookType PickStirrupHook(Document doc)
        {
            List<RebarHookType> hooks = new FilteredElementCollector(doc)
                .OfClass(typeof(RebarHookType)).Cast<RebarHookType>().ToList();
            if (hooks.Count == 0) return null;

            const double target = 135.0 * Math.PI / 180.0;
            RebarHookType best = null;
            int bestScore = int.MaxValue;
            double bestDiff = double.MaxValue;
            foreach (RebarHookType h in hooks)
            {
                // Ưu tiên hook dành cho đai, góc gần 135° nhất (móc đai tiêu chuẩn).
                int score = h.Style == RebarStyle.StirrupTie ? 0 : 1;
                double diff = Math.Abs(h.HookAngle - target);
                if (score < bestScore || (score == bestScore && diff < bestDiff))
                {
                    best = h;
                    bestScore = score;
                    bestDiff = diff;
                }
            }
            return best;
        }

        private static double Diameter(RebarBarType barType)
        {
            double d = barType.BarModelDiameter;
            if (d <= 1e-6) d = barType.BarNominalDiameter;
            return d;
        }

        private static double ResolveCover(Element beam, RebarOptions opt)
        {
            if (opt.AutoCover)
            {
                try
                {
                    RebarHostData hd = RebarHostData.GetRebarHostData(beam);
                    RebarCoverType ct = hd != null ? hd.GetCommonCoverType() : null;
                    if (ct != null)
                    {
                        double c = ct.CoverDistance;
                        if (c > Mm(5) && c < Mm(150)) return c;
                    }
                }
                catch
                {
                    // Không đọc được cover của host -> dùng giá trị người dùng nhập.
                }
            }
            return Mm(opt.CoverMm);
        }

        /// <summary>Đánh dấu thép do add-in tạo để lần chạy sau biết mà thay thế (dùng tham số Comments có sẵn, không cần shared parameter).</summary>
        private static void Mark(Rebar rb)
        {
            Parameter p = rb.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (p != null && !p.IsReadOnly) p.Set(Marker);
        }

        private static void HideInOtherViews(Rebar rb, List<View3D> views)
        {
            if (views == null || views.Count == 0) return;
            for (int i = 0; i < views.Count; i++)
            {
                try { rb.SetUnobscuredInView(views[i], false); } catch { }
            }
        }

        private static int DeleteOld(Document doc, IList<FamilyInstance> beams)
        {
            var ids = new List<ElementId>();
            foreach (FamilyInstance beam in beams)
            {
                RebarHostData hd;
                try { hd = RebarHostData.GetRebarHostData(beam); } catch { continue; }
                if (hd == null) continue;
                foreach (Rebar r in hd.GetRebarsInHost())
                {
                    if (r == null) continue;
                    Parameter p = r.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                    if (p != null && p.AsString() == Marker) ids.Add(r.Id);
                }
            }
            if (ids.Count == 0) return 0;
            // Xóa 1 lần cho cả danh sách (nhanh hơn doc.Delete từng thanh).
            ICollection<ElementId> deleted = doc.Delete(ids);
            return deleted != null ? deleted.Count : ids.Count;
        }

        private static void DeleteQuietly(Document doc, List<ElementId> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                try { doc.Delete(ids[i]); } catch { }
            }
        }

        /// <summary>Tắt mọi cảnh báo trong transaction để Revit không bật hộp thoại chặn giữa batch.</summary>
        private sealed class WarningSwallower : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                try { failuresAccessor.DeleteAllWarnings(); } catch { }
                return FailureProcessingResult.Continue;
            }
        }
    }
}
