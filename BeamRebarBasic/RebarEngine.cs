using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

    /// <summary>Một lớp thép dọc đã chọn bar type.</summary>
    internal sealed class LayerSpec
    {
        public int Index;          // 1..3 (1 = sát mặt bê tông)
        public bool IsTop;
        public RebarBarType Bar;
        public double Dia;         // feet
        public int Count;
        public BarScope Scope;
    }

    internal sealed class PlacedLayer
    {
        public LayerSpec Spec;
        public double Vc;          // cao độ tim lớp theo trục V cục bộ (feet)
    }

    /// <summary>
    /// Phần lõi: tính vị trí và tạo thép theo TCVN 5574:2018 (chương 10).
    /// Tối ưu hiệu năng:
    ///   - Mỗi nhóm thanh là 1 Rebar element dùng layout rule của Revit (FixedNumber) thay vì tạo từng thanh.
    ///     Thép đai chia vùng: mỗi đoạn có bước khác nhau là 1 set (tối đa 3 set: gối trái - giữa nhịp - gối phải).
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

        private static double ToMm(double ft)
        {
            return ft / FtPerMm;
        }

        private static string Fmt(double mm)
        {
            return mm.ToString("0.#", CultureInfo.InvariantCulture);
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

            // ---------- 2. Một transaction duy nhất cho cả batch ----------
            using (var tx = new Transaction(doc, "Beam Rebar TCVN 5574:2018"))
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
                        var created = new List<ElementId>(10);
                        var beamWarnings = new List<string>();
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
                            if (CreateForBeam(doc, beam, sec, cover, opt, catalog, stirBar, hook, other3DViews, created, beamWarnings, out err))
                            {
                                result.BeamsOk++;
                                result.SetsCreated += created.Count;
                                result.Warnings.AddRange(beamWarnings);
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
            Document doc, Element beam, BeamSection sec, double cover,
            RebarOptions opt, List<BarTypeItem> catalog, RebarBarType stirBar, RebarHookType hook,
            List<View3D> other3DViews, List<ElementId> created, List<string> warnings, out string error)
        {
            error = null;
            string tag = "Dầm " + beam.Id;

            // ---------- 1. Danh sách lớp thép dọc ----------
            var top = new List<LayerSpec>();
            var bot = new List<LayerSpec>();
            AddLayer(top, true, 1, opt.TopDiaMm, opt.TopCount, BarScope.FullSpan, catalog);
            AddLayer(top, true, 2, opt.Top2DiaMm, opt.Top2Count, opt.Top2Scope, catalog);
            AddLayer(top, true, 3, opt.Top3DiaMm, opt.Top3Count, opt.Top3Scope, catalog);
            AddLayer(bot, false, 1, opt.BotDiaMm, opt.BotCount, BarScope.FullSpan, catalog);
            AddLayer(bot, false, 2, opt.Bot2DiaMm, opt.Bot2Count, opt.Bot2Scope, catalog);
            AddLayer(bot, false, 3, opt.Bot3DiaMm, opt.Bot3Count, opt.Bot3Scope, catalog);

            if (top.Count == 0 && bot.Count == 0)
            {
                error = "chưa chọn thép dọc";
                return false;
            }
            if (top.Count > 1 && top[1].Index == 3) warnings.Add(tag + ": có lớp trên 3 nhưng không có lớp trên 2.");
            if (bot.Count > 1 && bot[1].Index == 3) warnings.Add(tag + ": có lớp dưới 3 nhưng không có lớp dưới 2.");

            double maxLong = 0;
            for (int i = 0; i < top.Count; i++) maxLong = Math.Max(maxLong, top[i].Dia);
            for (int i = 0; i < bot.Count; i++) maxLong = Math.Max(maxLong, bot[i].Dia);

            // ---------- 2. Đường kính đai: 10.3.4.2 ----------
            double ds = Diameter(stirBar);
            double dsMin = Tcvn5574.MinStirrupDia(maxLong, opt.HighStrengthConcrete);
            if (ds < dsMin - 1e-9)
            {
                BarTypeItem better = BarTypeCatalog.FindAtLeast(catalog, ToMm(dsMin));
                if (better != null)
                {
                    warnings.Add(tag + ": đai Ø" + Fmt(ToMm(ds)) + " < yêu cầu Ø" + Fmt(ToMm(dsMin)) +
                                 " (10.3.4.2) — đã dùng " + better.Text + ".");
                    stirBar = better.Type;
                    ds = Diameter(stirBar);
                }
                else
                {
                    warnings.Add(tag + ": đai Ø" + Fmt(ToMm(ds)) + " < yêu cầu Ø" + Fmt(ToMm(dsMin)) +
                                 " (10.3.4.2) nhưng mô hình chưa có Bar Type lớn hơn.");
                }
            }

            // ---------- 3. Lớp bảo vệ: 10.3.1.2 - Bảng 19 ----------
            double coverMin = Tcvn5574.MinCover(opt.CoverCondition);
            coverMin = Math.Max(coverMin, Math.Max(maxLong, Mm(10)));
            if (cover < coverMin - 1e-9)
            {
                warnings.Add(tag + ": lớp bảo vệ " + Fmt(ToMm(cover)) + " mm < tối thiểu " + Fmt(ToMm(coverMin)) +
                             " mm (Bảng 19/10.3.1.2) — đã tăng lên.");
                cover = coverMin;
            }

            // ---------- 4. Hình học đai ----------
            double inset = cover + ds * 0.5;               // tim thép đai cách mặt bê tông: cover + ds/2
            double uS0 = -sec.B * 0.5 + inset;
            double uS1 = sec.B * 0.5 - inset;
            double vS0 = -sec.H * 0.5 + inset;
            double vS1 = sec.H * 0.5 - inset;
            if (uS1 - uS0 < ds * 0.5 || vS1 - vS0 < ds * 0.5)
            {
                error = "tiết diện dầm quá nhỏ so với lớp bảo vệ + đường kính đai";
                return false;
            }

            // Chiều cao làm việc h0: từ mép bê tông chịu kéo (đáy) tới trọng tâm cốt thép chịu kéo.
            double tensionDia = bot.Count > 0 ? bot[0].Dia : maxLong;
            double h0 = sec.H - (cover + ds + tensionDia * 0.5);
            if (h0 <= Mm(50))
            {
                error = "chiều cao làm việc h0 quá nhỏ";
                return false;
            }

            // ---------- 5. Bước đai theo TCVN 5574:2018 - 10.3.4.3 ----------
            double sDenseMax = Tcvn5574.MaxStirrupSpacingDense(h0, opt.HighStrengthConcrete);
            double sMidMax = Tcvn5574.MaxStirrupSpacingMid(h0, opt.HighStrengthConcrete);

            double sDense = opt.StirrupDenseMm > 0 ? Mm(opt.StirrupDenseMm) : RoundDown10(sDenseMax);
            if (sDense > sDenseMax + 1e-9)
            {
                warnings.Add(tag + ": bước đai vùng gối " + Fmt(ToMm(sDense)) + " mm > " + Fmt(ToMm(sDenseMax)) +
                             " mm = min(0,5h0; 300) (10.3.4.3) — đã giảm còn " + Fmt(ToMm(RoundDown10(sDenseMax))) + " mm.");
                sDense = RoundDown10(sDenseMax);
            }

            double sMid = opt.StirrupMidMm > 0 ? Mm(opt.StirrupMidMm) : RoundDown10(sMidMax);
            if (sMid > sMidMax + 1e-9)
            {
                warnings.Add(tag + ": bước đai giữa nhịp " + Fmt(ToMm(sMid)) + " mm > " + Fmt(ToMm(sMidMax)) +
                             " mm = min(0,75h0; 500) (10.3.4.3) — đã giảm còn " + Fmt(ToMm(RoundDown10(sMidMax))) + " mm.");
                sMid = RoundDown10(sMidMax);
            }

            // 10.3.4.4: chống phình thép dọc chịu nén (chỉ cảnh báo vì còn phụ thuộc tính toán).
            if (top.Count > 0)
            {
                double sBuck = Math.Min(15.0 * top[0].Dia, Mm(opt.HighStrengthConcrete ? 400 : 500));
                if (sDense > sBuck + 1e-9)
                {
                    warnings.Add(tag + ": bước đai vùng gối " + Fmt(ToMm(sDense)) + " mm > min(15d; 500) = " +
                                 Fmt(ToMm(sBuck)) + " mm (10.3.4.4) — kiểm tra điều kiện chống phình thép nén.");
                }
            }

            // ---------- 6. Chiều dài vùng đai dày ----------
            double arrayLen = sec.L - 2.0 * inset;
            if (arrayLen <= 1e-4)
            {
                error = "chiều dài dầm quá nhỏ so với lớp bảo vệ";
                return false;
            }
            double zoneLen = opt.ZoneLenMm > 0
                ? Mm(opt.ZoneLenMm)
                : Math.Max(sec.L * 0.25, Mm(500));
            zoneLen = Math.Min(zoneLen, sec.L / 3.0);
            zoneLen = Math.Min(zoneLen, arrayLen * 0.5);
            if (zoneLen < sDense) zoneLen = Math.Min(sDense, arrayLen * 0.5);

            // ---------- 7. Thép dọc: bố trí theo chiều cao (lớp 1..3) ----------
            List<PlacedLayer> topPlaced = LayoutVertical(vS0, vS1, ds, top, true);
            List<PlacedLayer> botPlaced = LayoutVertical(vS0, vS1, ds, bot, false);
            ResolveVerticalClashes(tag, topPlaced, botPlaced, warnings);
            if (topPlaced.Count == 0 && botPlaced.Count == 0)
            {
                error = "không đủ chiều cao tiết diện để bố trí thép dọc";
                return false;
            }

            // ---------- 8. Tạo thép dọc ----------
            if (!CreateLongitudinalSets(doc, beam, sec, cover, ds, topPlaced, true, zoneLen,
                    uS0, uS1, other3DViews, created, warnings, out error))
            {
                return false;
            }
            if (!CreateLongitudinalSets(doc, beam, sec, cover, ds, botPlaced, false, zoneLen,
                    uS0, uS1, other3DViews, created, warnings, out error))
            {
                return false;
            }

            // 10.3.3.5: tại gối, thép dọc chịu kéo phải kéo vào gối ≥ 1/2 diện tích thép trong nhịp và ≥ 2 thanh.
            double spanArea = 0;
            double supportArea = 0;
            int supportBars = 0;
            for (int i = 0; i < bot.Count; i++)
            {
                LayerSpec l = bot[i];
                double a = l.Count * Math.PI * l.Dia * l.Dia * 0.25;
                spanArea += a;
                if (l.Index == 1 || l.Scope == BarScope.FullSpan)
                {
                    supportArea += a;
                    supportBars += l.Count;
                }
            }
            if (spanArea > 0 && (supportArea < 0.5 * spanArea - 1e-9 || supportBars < 2))
            {
                warnings.Add(tag + ": thép dọc lớp dưới kéo vào gối chỉ " +
                             Fmt(100.0 * supportArea / spanArea) + "% diện tích thép nhịp (" + supportBars +
                             " thanh) — 10.3.3.5 yêu cầu ≥ 50% và ≥ 2 thanh.");
            }

            // ---------- 9. Thép đai chia vùng ----------
            if (!CreateStirrupSets(doc, beam, sec, inset, uS0, uS1, vS0, vS1, arrayLen,
                    zoneLen, sDense, sMid, stirBar, hook, other3DViews, created, out error))
            {
                return false;
            }

            // ---------- 10. Thép cấu tạo mặt bên khi h > 700 mm (10.4.13) ----------
            if (opt.SideBars && sec.H > Mm(700) && topPlaced.Count > 0 && botPlaced.Count > 0)
            {
                CreateSideBars(doc, beam, sec, cover, ds, topPlaced, botPlaced, other3DViews, created);
            }

            return true;
        }

        private static void AddLayer(List<LayerSpec> list, bool isTop, int index, double diaMm, int count,
            BarScope scope, List<BarTypeItem> catalog)
        {
            if (count <= 0) return;
            BarTypeItem item = BarTypeCatalog.FindNearest(catalog, diaMm);
            list.Add(new LayerSpec
            {
                Index = index,
                IsTop = isTop,
                Bar = item.Type,
                Dia = Diameter(item.Type),
                Count = count,
                Scope = index == 1 ? BarScope.FullSpan : scope
            });
        }

        private static List<PlacedLayer> LayoutVertical(double vS0, double vS1, double ds, List<LayerSpec> layers, bool isTop)
        {
            var res = new List<PlacedLayer>();
            LayerSpec prev = null;
            double cursor = 0;
            foreach (LayerSpec layer in layers.OrderBy(l => l.Index))
            {
                if (prev == null)
                {
                    cursor = ds * 0.5 + layer.Dia * 0.5;
                }
                else
                {
                    double gap = Math.Max(prev.Dia, layer.Dia);
                    gap = Math.Max(gap, Tcvn5574.MinClearSpacing(isTop, layer.Index));
                    cursor += prev.Dia * 0.5 + gap + layer.Dia * 0.5;
                }
                double vc = isTop ? vS1 - cursor : vS0 + cursor;
                res.Add(new PlacedLayer { Spec = layer, Vc = vc });
                prev = layer;
            }
            return res;
        }

        private static void ResolveVerticalClashes(string tag, List<PlacedLayer> top, List<PlacedLayer> bot, List<string> warnings)
        {
            while (true)
            {
                PlacedLayer t = top.OrderBy(p => p.Vc).FirstOrDefault();
                PlacedLayer b = bot.OrderByDescending(p => p.Vc).FirstOrDefault();
                if (t == null || b == null) return;
                double clear = (t.Vc - t.Spec.Dia * 0.5) - (b.Vc + b.Spec.Dia * 0.5);
                if (clear >= Mm(25) - 1e-9) return;

                PlacedLayer drop;
                if (t.Spec.Index >= b.Spec.Index && t.Spec.Index > 1) drop = t;
                else if (b.Spec.Index > 1) drop = b;
                else
                {
                    warnings.Add(tag + ": thép dọc lớp trên và lớp dưới chồng nhau, không đủ chiều cao tiết diện — bỏ qua thép dọc.");
                    top.Clear();
                    bot.Clear();
                    return;
                }
                warnings.Add(tag + ": bỏ lớp " + (drop.Spec.IsTop ? "trên " : "dưới ") + drop.Spec.Index +
                             " vì không đủ chiều cao tiết diện.");
                if (drop.Spec.IsTop) top.Remove(drop); else bot.Remove(drop);
            }
        }

        private static List<double[]> LongSegments(LayerSpec layer, double sA, double sB, double zoneLen, double lan)
        {
            var segs = new List<double[]>();
            double len = sB - sA;
            if (layer.Index == 1 || layer.Scope == BarScope.FullSpan || len <= 0)
            {
                segs.Add(new[] { sA, sB });
                return segs;
            }

            if (layer.Scope == BarScope.EndZones)
            {
                double l = zoneLen + lan; // đoạn vùng gối + neo tối thiểu 15ds/200mm
                if (l * 2.0 >= len)
                {
                    segs.Add(new[] { sA, sB });
                }
                else
                {
                    segs.Add(new[] { sA, sA + l });
                    segs.Add(new[] { sB - l, sB });
                }
            }
            else // MidSpan
            {
                double off = zoneLen - lan;
                if (off <= 0)
                {
                    segs.Add(new[] { sA, sB });
                }
                else
                {
                    segs.Add(new[] { sA + off, sB - off });
                }
            }
            return segs;
        }

        private static bool CreateLongitudinalSets(
            Document doc, Element beam, BeamSection sec, double cover, double ds,
            List<PlacedLayer> placed, bool isTop, double zoneLen,
            double uS0, double uS1, List<View3D> views, List<ElementId> created,
            List<string> warnings, out string error)
        {
            error = null;
            foreach (PlacedLayer pl in placed)
            {
                LayerSpec layer = pl.Spec;
                string name = (isTop ? "lớp trên " : "lớp dưới ") + layer.Index;
                string tag = "Dầm " + beam.Id;

                double u0 = uS0 + ds * 0.5 + layer.Dia * 0.5;
                double u1 = uS1 - ds * 0.5 - layer.Dia * 0.5;
                if (u1 <= u0 + 1e-6)
                {
                    warnings.Add(tag + ": " + name + " - tiết diện không đủ chỗ theo bề rộng, bỏ qua.");
                    continue;
                }
                // Nếu không có lớp dưới nhưng có lớp trên (hoặc ngược lại), vẫn cần đủ chiều cao; đã xử lý ở ResolveVerticalClashes.

                int count = layer.Count;
                double minClear = Math.Max(Tcvn5574.MinClearSpacing(isTop, layer.Index), layer.Dia);
                if (count > 1)
                {
                    int maxCount = (int)Math.Floor((u1 - u0) / (layer.Dia + minClear)) + 1;
                    if (maxCount < 2)
                    {
                        warnings.Add(tag + ": " + name + " - bề rộng không đủ cho 2 thanh với khoảng cách thông thủy tối thiểu, bỏ qua.");
                        continue;
                    }
                    if (count > maxCount)
                    {
                        warnings.Add(tag + ": " + name + " - chỉ xếp được " + maxCount + "/" + count +
                                     " thanh với khoảng cách thông thủy ≥ " + Fmt(ToMm(minClear)) +
                                     " mm (10.3.2) — đã giảm còn " + maxCount + " thanh.");
                        count = maxCount;
                    }
                    double axis = (u1 - u0) / (count - 1);
                    double maxAxis = Tcvn5574.MaxAxisSpacing(sec.H);
                    if (axis > maxAxis + 1e-9)
                    {
                        int need = (int)Math.Ceiling((u1 - u0) / maxAxis) + 1;
                        warnings.Add(tag + ": " + name + " - khoảng cách tim thanh " + Fmt(ToMm(axis)) + " mm > " +
                                     Fmt(ToMm(maxAxis)) + " mm (10.3.3.3); nên dùng " + need + " thanh.");
                    }
                }
                else if (sec.B > Mm(150))
                {
                    warnings.Add(tag + ": " + name + " chỉ có 1 thanh — 10.3.3.4 yêu cầu tối thiểu 2 thanh khi bề rộng > 150 mm.");
                }

                // Thanh chạy hết chiều dài bê tông, chừa lớp bảo vệ ở 2 đầu.
                double sA = -sec.L * 0.5 + cover + layer.Dia * 0.5;
                double sB = sec.L * 0.5 - cover - layer.Dia * 0.5;
                if (sB <= sA)
                {
                    warnings.Add(tag + ": " + name + " - dầm quá ngắn so với lớp bảo vệ, bỏ qua.");
                    continue;
                }

                double lan = Tcvn5574.MinAnchorage(layer.Dia);
                List<double[]> segs = LongSegments(layer, sA, sB, zoneLen, lan);
                bool endZoneBars = layer.Index > 1 && layer.Scope == BarScope.EndZones;
                if (endZoneBars)
                {
                    warnings.Add(tag + ": " + name + " (vùng gối) kết thúc tại 2 đầu dầm, chưa neo vào cột — cần kiểm tra/neo thủ công.");
                }

                foreach (double[] seg in segs)
                {
                    XYZ p0 = sec.P(u0, pl.Vc, seg[0]);
                    XYZ p1 = sec.P(u0, pl.Vc, seg[1]);
                    var curves = new List<Curve>(1) { Line.CreateBound(p0, p1) };

                    // normal = +U: thanh nằm trong mặt phẳng (W, V), hướng phân bố (normal) là +U (bề rộng dầm).
                    Rebar rb = CreateStandard(doc, beam, layer.Bar, sec.U, curves);
                    if (rb == null)
                    {
                        error = name + ": Revit không tạo được thanh thép (thiếu Rebar Shape thanh thẳng?)";
                        return false;
                    }
                    Mark(rb);
                    created.Add(rb.Id);
                    HideInOtherViews(rb, views);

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
                }
            }
            return true;
        }

        // =====================================================================
        //  Thép đai chia vùng
        // =====================================================================
        private static List<double> StirrupPositions(double arrayLen, double zoneLen, double sDense, double sMid)
        {
            const double eps = 1e-6;
            var pos = new List<double>();
            zoneLen = Math.Max(0, Math.Min(zoneLen, arrayLen * 0.5));

            // Vùng gối trái + phải: bước ≤ sDense
            AddRange(pos, 0.0, zoneLen, sDense);
            AddRange(pos, arrayLen - zoneLen, arrayLen, sDense);

            // Giữa nhịp: các thanh trung gian giữa 2 biên (biên đã có thanh của vùng gối), bước ≤ sMid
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
                if (res.Count == 0 || pos[i] - res[res.Count - 1] > 1e-5) res.Add(pos[i]);
            }
            if (res.Count == 0 || Math.Abs(res[res.Count - 1] - arrayLen) > 1e-5) res.Add(arrayLen);
            return res;
        }

        /// <summary>Thêm các vị trí từ a đến b (bao gồm cả hai đầu) với bước đều ≤ s.</summary>
        private static void AddRange(List<double> pos, double a, double b, double s)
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

        private static bool CreateStirrupSets(
            Document doc, Element beam, BeamSection sec, double inset,
            double uS0, double uS1, double vS0, double vS1, double arrayLen,
            double zoneLen, double sDense, double sMid, RebarBarType stirBar, RebarHookType hook,
            List<View3D> views, List<ElementId> created, out string error)
        {
            error = null;
            List<double> pos = StirrupPositions(arrayLen, zoneLen, sDense, sMid);
            if (pos.Count == 0)
            {
                error = "không tính được vị trí thép đai";
                return false;
            }

            // Gom các vị trí liên tiếp có cùng bước thành 1 đoạn -> mỗi đoạn là 1 Rebar set (tối đa 3: gối trái, giữa nhịp, gối phải).
            var runs = new List<List<double>>();
            var cur = new List<double> { pos[0] };
            double prevStep = double.NaN;
            for (int i = 1; i < pos.Count; i++)
            {
                double step = pos[i] - pos[i - 1];
                if (!double.IsNaN(prevStep) && Math.Abs(step - prevStep) > Math.Max(1e-9, prevStep * 0.02))
                {
                    runs.Add(cur);
                    cur = new List<double>();
                }
                cur.Add(pos[i]);
                prevStep = step;
            }
            runs.Add(cur);

            for (int r = 0; r < runs.Count; r++)
            {
                List<double> run = runs[r];
                double sFirst = run[0];
                double sLast = run[run.Count - 1];
                double s = -sec.L * 0.5 + inset + sFirst;
                XYZ a = sec.P(uS0, vS0, s);
                XYZ b = sec.P(uS1, vS0, s);
                XYZ c = sec.P(uS1, vS1, s);
                XYZ d = sec.P(uS0, vS1, s);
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
                HideInOtherViews(stirrup, views);

                double span = sLast - sFirst;
                RebarShapeDrivenAccessor acc = stirrup.GetShapeDrivenAccessor();
                if (run.Count <= 1 || span < 1e-5)
                {
                    acc.SetLayoutAsSingle();
                }
                else
                {
                    acc.SetLayoutAsFixedNumber(run.Count, span, true, true, true);
                }
            }
            return true;
        }

        // =====================================================================
        //  Thép cấu tạo mặt bên (10.4.13) cho dầm cao > 700 mm
        // =====================================================================
        private static void CreateSideBars(
            Document doc, Element beam, BeamSection sec, double cover, double ds,
            List<PlacedLayer> topPlaced, List<PlacedLayer> botPlaced,
            List<View3D> views, List<ElementId> created)
        {
            PlacedLayer topLow = topPlaced.OrderBy(p => p.Vc).First();
            PlacedLayer botHigh = botPlaced.OrderByDescending(p => p.Vc).First();
            double dl = Math.Max(topLow.Spec.Dia, botHigh.Spec.Dia);
            double vTop = topLow.Vc;
            double vBot = botHigh.Vc;
            double span = vTop - vBot;
            if (span <= Mm(400)) return;

            int n = (int)Math.Ceiling(span / Mm(400)) - 1;
            if (n < 1) return;

            double step = span / (n + 1);
            double vFirst = vBot + step;
            double layoutLen = step * (n - 1);
            double sA = -sec.L * 0.5 + cover + dl * 0.5;
            double sB = sec.L * 0.5 - cover - dl * 0.5;
            if (sB <= sA) return;

            for (int side = 0; side < 2; side++)
            {
                double u = side == 0
                    ? -sec.B * 0.5 + cover + ds + dl * 0.5
                    : sec.B * 0.5 - cover - ds - dl * 0.5;
                XYZ p0 = sec.P(u, vFirst, sA);
                XYZ p1 = sec.P(u, vFirst, sB);
                var curves = new List<Curve>(1) { Line.CreateBound(p0, p1) };

                // normal = +V: thanh nằm ngang theo trục dầm, phân bố theo chiều cao.
                Rebar rb = CreateStandard(doc, beam, topLow.Spec.Bar, sec.V, curves);
                if (rb == null) continue;
                Mark(rb);
                created.Add(rb.Id);
                HideInOtherViews(rb, views);

                RebarShapeDrivenAccessor acc = rb.GetShapeDrivenAccessor();
                if (n <= 1 || layoutLen < 1e-5) acc.SetLayoutAsSingle();
                else acc.SetLayoutAsFixedNumber(n, layoutLen, true, true, true);
            }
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
                // Ưu tiên hook dành cho đai, góc gần 135° nhất (móc đai tiêu chuẩn - 10.3.4.9).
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

        private static double RoundDown10(double ft)
        {
            double mm = Math.Floor(ToMm(ft) / 10.0) * 10.0;
            if (mm < 50) mm = 50;
            return Mm(mm);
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
