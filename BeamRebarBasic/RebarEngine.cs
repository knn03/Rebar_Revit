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
        public int MergedRuns;
        public int MergedBeams;
        public int ColumnsOk;
        public int ColumnSetsCreated;
        public int AnchoredEnds;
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

    /// <summary>Dầm đã đọc hình học + lớp bảo vệ (đọc 1 lần trước transaction).</summary>
    internal sealed class BeamInput
    {
        public FamilyInstance Beam;
        public BeamSection Sec;
        public double Cover;
    }

    /// <summary>Toạ độ cột tại một đầu run dầm, quy về hệ trục cục bộ (U, W) của run.</summary>
    internal sealed class EndAnchor
    {
        public ColumnSection Col;
        public bool IsLeft;
        public double WMin, WMax;   // khoảng chiếu của cột lên trục W của run (toạ độ s cục bộ)
        public double UMin, UMax;   // khoảng chiếu của cột lên trục U của run
    }

    /// <summary>Nhóm dầm thẳng hàng được nối thép dọc liên tục (1 dầm = 1 nhóm).</summary>
    internal sealed class BeamRun
    {
        public readonly List<BeamInput> Beams = new List<BeamInput>();
        public BeamSection Sec;    // tiết diện gộp dùng cho thép dọc
        public double Cover;
        public FamilyInstance Host;
        public string Label;
        public EndAnchor LeftAnchor;   // cột tại đầu trái (s = -L/2), null nếu không có
        public EndAnchor RightAnchor;  // cột tại đầu phải (s = +L/2)

        public bool Merged
        {
            get { return Beams.Count > 1; }
        }
    }

    /// <summary>
    /// Phần lõi: tính vị trí và tạo thép theo TCVN 5574:2018 (chương 10).
    /// Tối ưu hiệu năng:
    ///   - Mỗi nhóm thanh là 1 Rebar element dùng layout rule của Revit (FixedNumber) thay vì tạo từng thanh.
    ///     Thép đai chia vùng: mỗi đoạn có bước khác nhau là 1 set (tối đa 3 set: gối trái - giữa nhịp - gối phải).
    ///   - Dầm thẳng hàng, cùng cao độ/tiết diện được gộp thành 1 "run": thép dọc chạy liên tục,
    ///     thép đai cũng trải liên tục theo run (vùng gối ở 2 đầu run, giữa nhịp ở giữa run).
    ///   - Toàn bộ dầm trong 1 Transaction, không gọi Regenerate trong vòng lặp.
    /// </summary>
    internal sealed class RebarEngine
    {
        public const string Marker = "BeamRebarBasic";
        private const double FtPerMm = 1.0 / 304.8;

        // Dung sai gom nhóm dầm thẳng hàng
        private const double JoinGapMm = 300;      // khe hở tối đa giữa 2 đầu dầm (bề rộng cột)
        private const double JoinOverlapMm = 300;  // cho phép chồng đầu dầm tại gối
        private const double AlignTolMm = 10;      // lệch tim theo phương ngang/đứng
        private const double SectionTolMm = 2;     // chênh bề rộng/chiều cao
        private const double CoverTolMm = 10;      // chênh lớp bảo vệ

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

            // ---------- 2. Đọc hình học + lớp bảo vệ 1 lần (chưa sửa model) ----------
            var inputs = new List<BeamInput>(beams.Count);
            foreach (FamilyInstance beam in beams)
            {
                if (!RebarHostData.IsValidHost(beam))
                {
                    result.Warnings.Add("Dầm " + beam.Id + ": bỏ qua - không phải cấu kiện bê tông có thể chứa thép (kiểm tra vật liệu kết cấu).");
                    continue;
                }
                BeamSection sec;
                string err;
                if (!BeamGeometryReader.TryRead(beam, geomOptions, out sec, out err))
                {
                    result.Warnings.Add("Dầm " + beam.Id + ": bỏ qua - " + err + ".");
                    continue;
                }
                inputs.Add(new BeamInput
                {
                    Beam = beam,
                    Sec = sec,
                    Cover = ResolveCover(beam, opt)
                });
            }

            if (inputs.Count == 0)
            {
                result.ElapsedMs = sw.Elapsed.TotalMilliseconds;
                return result;
            }

            // ---------- 3. Gom dầm thẳng hàng, cùng cao độ/tiết diện ----------
            List<BeamRun> runs = BuildRuns(inputs, opt, result.Warnings);
            result.MergedRuns = runs.Count(r => r.Merged);
            result.MergedBeams = runs.Where(r => r.Merged).Sum(r => r.Beams.Count);

            // ---------- 3b. Tìm cột bê tông tại 2 đầu mỗi run (đọc hình học 1 lần, chưa sửa model) ----------
            double maxLongDiaMm = MaxLongDiaMm(opt);
            BarTypeItem colBarItem = BarTypeCatalog.FindNearest(catalog, maxLongDiaMm > 0 ? maxLongDiaMm : 20.0);
            List<ColumnSection> columns = CollectColumnAnchors(doc, runs, opt, geomOptions, maxLongDiaMm, result);

            // ---------- 4. Một transaction duy nhất cho cả batch ----------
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
                        result.OldDeleted = DeleteOld(doc, beams, columns);
                    }

                    foreach (BeamRun run in runs)
                    {
                        var created = new List<ElementId>(12);
                        var runWarnings = new List<string>();
                        string err;
                        try
                        {
                            if (CreateForRun(doc, run, opt, catalog, stirBar, hook, other3DViews, created, runWarnings, out err))
                            {
                                result.BeamsOk += run.Beams.Count;
                                result.SetsCreated += created.Count;
                                result.Warnings.AddRange(runWarnings);
                            }
                            else
                            {
                                DeleteQuietly(doc, created);
                                result.Warnings.Add(run.Label + ": bỏ qua - " + err + ".");
                            }
                        }
                        catch (Exception ex)
                        {
                            DeleteQuietly(doc, created);
                            result.Warnings.Add(run.Label + ": lỗi - " + ex.Message);
                        }
                    }

                    // ---------- 5. Thép cột sơ bộ tại các gối neo (chỉ để thép dầm neo vào) ----------
                    if (opt.ColumnRebar && columns.Count > 0)
                    {
                        CreateColumnCages(doc, runs, colBarItem.Type, stirBar, hook, other3DViews, result);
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
                    result.ColumnsOk = 0;
                    result.ColumnSetsCreated = 0;
                }
            }

            sw.Stop();
            result.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return result;
        }

        // =====================================================================
        //  Gom nhóm dầm thẳng hàng
        // =====================================================================
        private static List<BeamRun> BuildRuns(List<BeamInput> inputs, RebarOptions opt, List<string> warnings)
        {
            var runs = new List<BeamRun>();
            if (!opt.MergeCollinear)
            {
                foreach (BeamInput b in inputs) runs.Add(MakeRun(new List<BeamInput> { b }, null));
                return runs;
            }

            var used = new bool[inputs.Count];
            for (int i = 0; i < inputs.Count; i++)
            {
                if (used[i]) continue;
                var members = new List<BeamInput> { inputs[i] };
                used[i] = true;

                bool changed = true;
                while (changed)
                {
                    changed = false;
                    for (int j = 0; j < inputs.Count; j++)
                    {
                        if (used[j]) continue;
                        if (!Compatible(members[0], inputs[j])) continue;
                        if (!Connects(members, inputs[j])) continue;
                        members.Add(inputs[j]);
                        used[j] = true;
                        changed = true;
                    }
                }

                BeamRun run = MakeRun(members, warnings);
                if (run != null) runs.Add(run);
            }
            return runs;
        }

        private static bool Compatible(BeamInput a, BeamInput b)
        {
            double dot = a.Sec.W.DotProduct(b.Sec.W);
            if (Math.Abs(Math.Abs(dot) - 1.0) > 1e-3) return false;
            if (Math.Abs(a.Sec.B - b.Sec.B) > Mm(SectionTolMm)) return false;
            if (Math.Abs(a.Sec.H - b.Sec.H) > Mm(SectionTolMm)) return false;

            XYZ d = b.Sec.Origin - a.Sec.Origin;
            if (Math.Abs(d.DotProduct(a.Sec.U)) > Mm(AlignTolMm)) return false;
            if (Math.Abs(d.DotProduct(a.Sec.V)) > Mm(AlignTolMm)) return false;
            if (Math.Abs(a.Cover - b.Cover) > Mm(CoverTolMm)) return false;
            return true;
        }

        private static bool Connects(List<BeamInput> members, BeamInput candidate)
        {
            BeamSection reference = members[0].Sec;
            double start, end;
            Interval(members, reference, out start, out end);
            double c = (candidate.Sec.Origin - reference.Origin).DotProduct(reference.W);
            double js = c - candidate.Sec.L * 0.5;
            double je = c + candidate.Sec.L * 0.5;

            double gap = Math.Max(js - end, start - je);
            return gap <= Mm(JoinGapMm) && gap >= -Mm(JoinOverlapMm);
        }

        private static void Interval(List<BeamInput> members, BeamSection reference, out double start, out double end)
        {
            start = double.MaxValue;
            end = double.MinValue;
            foreach (BeamInput m in members)
            {
                double c = (m.Sec.Origin - reference.Origin).DotProduct(reference.W);
                double s = c - m.Sec.L * 0.5;
                double e = c + m.Sec.L * 0.5;
                if (s < start) start = s;
                if (e > end) end = e;
            }
        }

        private static BeamRun MakeRun(List<BeamInput> members, List<string> warnings)
        {
            if (members.Count == 0) return null;
            BeamSection reference = members[0].Sec;

            double start, end;
            Interval(members, reference, out start, out end);
            double length = end - start;
            if (length <= 1e-4)
            {
                if (warnings != null) warnings.Add("Dầm " + members[0].Beam.Id + ": chiều dài gộp không hợp lệ, bỏ qua.");
                return null;
            }

            var runSec = new BeamSection
            {
                U = reference.U,
                V = reference.V,
                W = reference.W,
                B = reference.B,
                H = reference.H,
                Origin = reference.Origin + reference.W * ((start + end) * 0.5),
                L = length
            };

            BeamInput host = members[0];
            double hostStart = double.MaxValue;
            foreach (BeamInput m in members)
            {
                double c = (m.Sec.Origin - reference.Origin).DotProduct(reference.W);
                double s = c - m.Sec.L * 0.5;
                if (s < hostStart)
                {
                    hostStart = s;
                    host = m;
                }
            }

            double cover = members.Max(m => m.Cover);
            var run = new BeamRun
            {
                Sec = runSec,
                Cover = cover,
                Host = host.Beam
            };
            run.Beams.AddRange(members);
            run.Label = members.Count == 1
                ? "Dầm " + members[0].Beam.Id
                : "Nhóm dầm " + string.Join(", ", members.Select(m => m.Beam.Id.ToString()).ToArray());
            return run;
        }

        // =====================================================================
        //  Cột bê tông: dò cột tại đầu dầm + vẽ khung thép cột sơ bộ
        // =====================================================================
        private static double MaxLongDiaMm(RebarOptions opt)
        {
            double m = 0;
            if (opt.TopCount > 0) m = Math.Max(m, opt.TopDiaMm);
            if (opt.Top2Count > 0) m = Math.Max(m, opt.Top2DiaMm);
            if (opt.Top3Count > 0) m = Math.Max(m, opt.Top3DiaMm);
            if (opt.BotCount > 0) m = Math.Max(m, opt.BotDiaMm);
            if (opt.Bot2Count > 0) m = Math.Max(m, opt.Bot2DiaMm);
            if (opt.Bot3Count > 0) m = Math.Max(m, opt.Bot3DiaMm);
            return m;
        }

        private static IEnumerable<FamilyInstance> CollectColumnInstances(Document doc)
        {
            var seen = new HashSet<ElementId>();
            BuiltInCategory[] cats = { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns };
            foreach (BuiltInCategory cat in cats)
            {
                FilteredElementCollector fc = new FilteredElementCollector(doc).OfCategory(cat).OfClass(typeof(FamilyInstance));
                foreach (Element e in fc)
                {
                    var fi = e as FamilyInstance;
                    if (fi == null || fi.Category == null) continue;
                    if (seen.Add(fi.Id)) yield return fi;
                }
            }
        }

        /// <summary>
        /// Lọc nhanh cột gần 2 đầu các run dầm bằng bounding box, đọc hình học cột 1 lần,
        /// rồi gán LeftAnchor/RightAnchor cho từng run.
        /// </summary>
        private static List<ColumnSection> CollectColumnAnchors(Document doc, List<BeamRun> runs, RebarOptions opt,
            Options geomOptions, double maxLongDiaMm, EngineResult result)
        {
            var cols = new List<ColumnSection>();
            if (runs.Count == 0) return cols;

            var probes = new List<XYZ>(runs.Count * 2);
            foreach (BeamRun run in runs)
            {
                probes.Add(run.Sec.P(0, 0, -run.Sec.L * 0.5));
                probes.Add(run.Sec.P(0, 0, run.Sec.L * 0.5));
            }
            double margin = Mm(500);

            foreach (FamilyInstance fi in CollectColumnInstances(doc))
            {
                BoundingBoxXYZ bb;
                try { bb = fi.get_BoundingBox(null); } catch { continue; }
                if (bb == null) continue;

                bool near = false;
                for (int i = 0; i < probes.Count; i++)
                {
                    XYZ p = probes[i];
                    if (p.X >= bb.Min.X - margin && p.X <= bb.Max.X + margin &&
                        p.Y >= bb.Min.Y - margin && p.Y <= bb.Max.Y + margin &&
                        p.Z >= bb.Min.Z - Mm(50) && p.Z <= bb.Max.Z + Mm(50))
                    {
                        near = true;
                        break;
                    }
                }
                if (!near) continue;

                ColumnSection col;
                string err;
                if (!ColumnGeometryReader.TryRead(fi, geomOptions, out col, out err)) continue;

                double cov = ResolveCover(fi, opt);
                double covMin = Math.Max(Tcvn5574.MinCover(opt.CoverCondition), Math.Max(Mm(maxLongDiaMm), Mm(10)));
                col.Cover = Math.Max(cov, covMin);
                cols.Add(col);
            }

            if (cols.Count == 0)
            {
                foreach (BeamRun run in runs)
                {
                    result.Warnings.Add(run.Label + ": không tìm thấy cột bê tông nào gần đầu dầm — thép dọc không neo vào cột.");
                }
                return cols;
            }

            foreach (BeamRun run in runs)
            {
                run.LeftAnchor = FindColumnAtEnd(run, cols, true);
                run.RightAnchor = FindColumnAtEnd(run, cols, false);
                if (run.LeftAnchor != null) result.AnchoredEnds++;
                else result.Warnings.Add(run.Label + ": đầu trái không có cột bê tông — thép dọc không neo vào cột.");
                if (run.RightAnchor != null) result.AnchoredEnds++;
                else result.Warnings.Add(run.Label + ": đầu phải không có cột bê tông — thép dọc không neo vào cột.");
            }
            return cols;
        }

        private static EndAnchor FindColumnAtEnd(BeamRun run, List<ColumnSection> cols, bool isLeft)
        {
            BeamSection sec = run.Sec;
            double sEnd = isLeft ? -sec.L * 0.5 : sec.L * 0.5;

            double zBeamMin = double.MaxValue, zBeamMax = double.MinValue;
            for (int iu = -1; iu <= 1; iu += 2)
            {
                for (int iv = -1; iv <= 1; iv += 2)
                {
                    double z = sec.P(iu * sec.B * 0.5, iv * sec.H * 0.5, sEnd).Z;
                    if (z < zBeamMin) zBeamMin = z;
                    if (z > zBeamMax) zBeamMax = z;
                }
            }

            double tolZ = Mm(30);
            EndAnchor best = null;
            double bestScore = double.MinValue;
            foreach (ColumnSection col in cols)
            {
                // Cao độ cột phải giao với chiều cao dầm tại đầu dầm.
                if (col.MaxZ < zBeamMin + tolZ || col.MinZ > zBeamMax - tolZ) continue;

                double uMin = double.MaxValue, uMax = double.MinValue;
                double wMin = double.MaxValue, wMax = double.MinValue;
                for (int iu = -1; iu <= 1; iu += 2)
                {
                    for (int iv = -1; iv <= 1; iv += 2)
                    {
                        XYZ p = col.Origin + col.U * (iu * col.B * 0.5) + col.V * (iv * col.H * 0.5);
                        XYZ d = p - sec.Origin;
                        double lu = d.DotProduct(sec.U);
                        double ls = d.DotProduct(sec.W);
                        if (lu < uMin) uMin = lu;
                        if (lu > uMax) uMax = lu;
                        if (ls < wMin) wMin = ls;
                        if (ls > wMax) wMax = ls;
                    }
                }

                double depth = wMax - wMin;
                if (depth < Mm(80)) continue;

                double tolS = Mm(30);
                if (isLeft)
                {
                    if (!(wMin < sEnd - 1e-4 && wMax >= sEnd - tolS)) continue;
                }
                else
                {
                    if (!(wMax > sEnd + 1e-4 && wMin <= sEnd + tolS)) continue;
                }

                double overlapU = Math.Min(uMax, sec.B * 0.5) - Math.Max(uMin, -sec.B * 0.5);
                if (overlapU < Mm(30)) continue;

                double score = overlapU + ((uMin <= 0 && uMax >= 0) ? Mm(100) : 0) + depth * 0.01;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new EndAnchor
                    {
                        Col = col,
                        IsLeft = isLeft,
                        WMin = wMin,
                        WMax = wMax,
                        UMin = uMin,
                        UMax = uMax
                    };
                }
            }
            return best;
        }

        private static void CreateColumnCages(Document doc, List<BeamRun> runs, RebarBarType colBar,
            RebarBarType stirBar, RebarHookType hook, List<View3D> views, EngineResult result)
        {
            var used = new Dictionary<ElementId, ColumnSection>();
            foreach (BeamRun run in runs)
            {
                if (run.LeftAnchor != null && !used.ContainsKey(run.LeftAnchor.Col.Column.Id))
                    used.Add(run.LeftAnchor.Col.Column.Id, run.LeftAnchor.Col);
                if (run.RightAnchor != null && !used.ContainsKey(run.RightAnchor.Col.Column.Id))
                    used.Add(run.RightAnchor.Col.Column.Id, run.RightAnchor.Col);
            }

            foreach (ColumnSection col in used.Values)
            {
                var created = new List<ElementId>(8);
                var cWarn = new List<string>();
                int sets;
                try
                {
                    if (CreateColumnCage(doc, col, colBar, stirBar, hook, views, created, cWarn, out sets))
                    {
                        result.ColumnsOk++;
                        result.ColumnSetsCreated += sets;
                        result.Warnings.AddRange(cWarn);
                    }
                    else
                    {
                        DeleteQuietly(doc, created);
                        result.Warnings.AddRange(cWarn);
                    }
                }
                catch (Exception ex)
                {
                    DeleteQuietly(doc, created);
                    result.Warnings.Add("Cột " + col.Column.Id + ": lỗi tạo thép cột - " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Khung thép cột sơ bộ: 4 thanh dọc góc chạy suốt chiều cao cột + đai kín bước đều 150 mm.
        /// Chỉ nhằm minh hoạ gối neo cho thép dầm, không phải tính toán/thiết kế cốt thép cột.
        /// </summary>
        private static bool CreateColumnCage(Document doc, ColumnSection col, RebarBarType colBar,
            RebarBarType stirBar, RebarHookType hook, List<View3D> views, List<ElementId> created,
            List<string> warnings, out int sets)
        {
            sets = 0;
            string tag = "Cột " + col.Column.Id;
            try
            {
                if (!RebarHostData.IsValidHost(col.Column))
                {
                    warnings.Add(tag + ": không phải host bê tông, bỏ qua vẽ thép cột.");
                    return false;
                }
            }
            catch
            {
                warnings.Add(tag + ": không kiểm tra được host, bỏ qua vẽ thép cột.");
                return false;
            }

            double db = Diameter(colBar);
            double ds = Diameter(stirBar);
            double cover = col.Cover;
            double insetLoop = cover + ds * 0.5;
            double u0 = -col.B * 0.5 + insetLoop;
            double u1 = col.B * 0.5 - insetLoop;
            double v0 = -col.H * 0.5 + insetLoop;
            double v1 = col.H * 0.5 - insetLoop;
            if (u1 - u0 < ds * 0.5 || v1 - v0 < ds * 0.5)
            {
                warnings.Add(tag + ": tiết diện quá nhỏ cho thép đai cột, bỏ qua.");
                return false;
            }

            double insetBar = cover + ds + db * 0.5;
            double ub = col.B * 0.5 - insetBar;
            double vb = col.H * 0.5 - insetBar;
            double zBot = col.MinZ + insetBar;
            double zTop = col.MaxZ - insetBar;
            if (ub <= 0 || vb <= 0 || zTop - zBot < Mm(100))
            {
                warnings.Add(tag + ": tiết diện/chiều cao quá nhỏ cho thép dọc cột, bỏ qua.");
                return false;
            }

            // 4 thanh thép dọc góc, chạy suốt chiều cao cột.
            double[,] corners = { { -ub, -vb }, { ub, -vb }, { ub, vb }, { -ub, vb } };
            for (int i = 0; i < 4; i++)
            {
                XYZ p0 = col.P(corners[i, 0], corners[i, 1], zBot);
                XYZ p1 = col.P(corners[i, 0], corners[i, 1], zTop);
                var curves = new List<Curve>(1) { Line.CreateBound(p0, p1) };
                Rebar rb = CreateStandard(doc, col.Column, colBar, col.U, curves);
                if (rb == null)
                {
                    warnings.Add(tag + ": không tạo được thanh thép dọc cột.");
                    return false;
                }
                Mark(rb);
                created.Add(rb.Id);
                HideInOtherViews(rb, views);
                try { rb.GetShapeDrivenAccessor().SetLayoutAsSingle(); } catch { }
                sets++;
            }

            // Thép đai cột: đai kín chữ nhật, bước đều 150 mm trên suốt chiều cao cột.
            double zLoop0 = col.MinZ + insetLoop;
            double zLoop1 = col.MaxZ - insetLoop;
            double span = zLoop1 - zLoop0;
            if (span > Mm(20))
            {
                const double maxStirMm = 150.0;
                double stirMm = Math.Min(maxStirMm, Math.Max(50.0, 15.0 * ToMm(ds)));
                int count = (int)Math.Ceiling(ToMm(span) / stirMm - 1e-9) + 1;
                if (count < 2) count = 2;
                XYZ a = col.P(u0, v0, zLoop0);
                XYZ b = col.P(u1, v0, zLoop0);
                XYZ c = col.P(u1, v1, zLoop0);
                XYZ d = col.P(u0, v1, zLoop0);
                var loop = new List<Curve>(4)
                {
                    Line.CreateBound(a, b),
                    Line.CreateBound(b, c),
                    Line.CreateBound(c, d),
                    Line.CreateBound(d, a)
                };
                Rebar stirrup = CreateStirrup(doc, col.Column, stirBar, hook, XYZ.BasisZ, loop);
                if (stirrup == null)
                {
                    warnings.Add(tag + ": không tạo được thép đai cột (vẫn giữ 4 thanh dọc).");
                }
                else
                {
                    Mark(stirrup);
                    created.Add(stirrup.Id);
                    HideInOtherViews(stirrup, views);
                    RebarShapeDrivenAccessor acc = stirrup.GetShapeDrivenAccessor();
                    acc.SetLayoutAsFixedNumber(count, span, true, true, true);
                    sets++;
                }
            }
            return true;
        }

        // =====================================================================
        //  Tạo thép cho 1 nhóm dầm
        // =====================================================================
        private static bool CreateForRun(
            Document doc, BeamRun run, RebarOptions opt, List<BarTypeItem> catalog,
            RebarBarType stirBar, RebarHookType hook,
            List<View3D> other3DViews, List<ElementId> created, List<string> warnings, out string error)
        {
            error = null;
            BeamSection sec = run.Sec;
            string tag = run.Label;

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
            double cover = run.Cover;
            double coverMin = Tcvn5574.MinCover(opt.CoverCondition);
            coverMin = Math.Max(coverMin, Math.Max(maxLong, Mm(10)));
            if (cover < coverMin - 1e-9)
            {
                warnings.Add(tag + ": lớp bảo vệ " + Fmt(ToMm(cover)) + " mm < tối thiểu " + Fmt(ToMm(coverMin)) +
                             " mm (Bảng 19/10.3.1.2) — đã tăng lên.");
                cover = coverMin;
            }

            // ---------- 4. Hình học đai ----------
            double inset = cover + ds * 0.5;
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

            // ---------- 6. Chiều dài vùng đai dày (cho thép dọc cắt theo vùng) ----------
            double zoneLen = opt.ZoneLenMm > 0
                ? Mm(opt.ZoneLenMm)
                : Math.Max(sec.L * 0.25, Mm(500));
            zoneLen = Math.Min(zoneLen, sec.L / 3.0);

            // ---------- 7. Thép dọc: bố trí theo chiều cao (lớp 1..3) ----------
            List<PlacedLayer> topPlaced = LayoutVertical(vS0, vS1, ds, top, true);
            List<PlacedLayer> botPlaced = LayoutVertical(vS0, vS1, ds, bot, false);
            ResolveVerticalClashes(tag, topPlaced, botPlaced, warnings);
            if (topPlaced.Count == 0 && botPlaced.Count == 0)
            {
                error = "không đủ chiều cao tiết diện để bố trí thép dọc";
                return false;
            }

            // ---------- 8. Tạo thép dọc (chạy liên tục cả nhóm dầm) ----------
            if (!CreateLongitudinalSets(doc, run, cover, ds, topPlaced, true, zoneLen, opt,
                    uS0, uS1, vS0, vS1, other3DViews, created, warnings, out error))
            {
                return false;
            }
            if (!CreateLongitudinalSets(doc, run, cover, ds, botPlaced, false, zoneLen, opt,
                    uS0, uS1, vS0, vS1, other3DViews, created, warnings, out error))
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
            if (run.Merged)
            {
                // Run dầm thẳng hàng: đai trải liên tục trên cả run như một dầm dài
                // (vùng gối ở 2 đầu run, giữa nhịp ở giữa run).
                string err;
                if (!CreateStirrupsForSection(doc, run, run.Host, run.Sec, run.Cover, ds,
                        sDense, sMid, opt, stirBar, hook, other3DViews, created, warnings, out err))
                {
                    error = err;
                    return false;
                }
            }
            else
            {
                foreach (BeamInput b in run.Beams)
                {
                    string err;
                    if (!CreateStirrupsForSection(doc, run, b.Beam, b.Sec, b.Cover, ds,
                            sDense, sMid, opt, stirBar, hook, other3DViews, created, warnings, out err))
                    {
                        error = err;
                        return false;
                    }
                }
            }

            // ---------- 10. Thép cấu tạo mặt bên khi h > 700 mm (10.4.13) ----------
            if (opt.SideBars && sec.H > Mm(700) && topPlaced.Count > 0 && botPlaced.Count > 0)
            {
                CreateSideBars(doc, run.Host, sec, cover, ds, topPlaced, botPlaced, other3DViews, created);
            }

            return true;
        }

        /// <summary>Tạo thép đai chia vùng cho một tiết diện dầm (hoặc cả run dầm thẳng hàng).</summary>
        private static bool CreateStirrupsForSection(
            Document doc, BeamRun run, Element host, BeamSection sec, double cover, double ds,
            double sDense, double sMid, RebarOptions opt, RebarBarType stirBar, RebarHookType hook,
            List<View3D> views, List<ElementId> created, List<string> warnings, out string error)
        {
            error = null;
            string tag = run.Merged ? run.Label : "Dầm " + host.Id;

            double inset = cover + ds * 0.5;
            double uS0 = -sec.B * 0.5 + inset;
            double uS1 = sec.B * 0.5 - inset;
            double vS0 = -sec.H * 0.5 + inset;
            double vS1 = sec.H * 0.5 - inset;
            if (uS1 - uS0 < ds * 0.5 || vS1 - vS0 < ds * 0.5)
            {
                warnings.Add(tag + ": tiết diện quá nhỏ cho thép đai, bỏ qua đai.");
                return true;
            }
            double arrayLen = sec.L - 2.0 * inset;
            if (arrayLen <= 1e-4)
            {
                warnings.Add(tag + ": chiều dài quá nhỏ cho thép đai, bỏ qua đai.");
                return true;
            }

            double zoneLen = opt.ZoneLenMm > 0 ? Mm(opt.ZoneLenMm) : Math.Max(sec.L * 0.25, Mm(500));
            zoneLen = Math.Min(zoneLen, sec.L / 3.0);
            zoneLen = Math.Min(zoneLen, arrayLen * 0.5);
            if (zoneLen < sDense) zoneLen = Math.Min(sDense, arrayLen * 0.5);

            return CreateStirrupSets(doc, host, sec, inset, uS0, uS1, vS0, vS1, arrayLen,
                zoneLen, sDense, sMid, stirBar, hook, views, created, out error);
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
            Document doc, BeamRun run, double cover, double ds,
            List<PlacedLayer> placed, bool isTop, double zoneLen, RebarOptions opt,
            double uS0, double uS1, double vS0, double vS1, List<View3D> views, List<ElementId> created,
            List<string> warnings, out string error)
        {
            error = null;
            BeamSection sec = run.Sec;
            string tag = run.Label;

            foreach (PlacedLayer pl in placed)
            {
                LayerSpec layer = pl.Spec;
                string name = (isTop ? "lớp trên " : "lớp dưới ") + layer.Index;

                double u0 = uS0 + ds * 0.5 + layer.Dia * 0.5;
                double u1 = uS1 - ds * 0.5 - layer.Dia * 0.5;
                if (u1 <= u0 + 1e-6)
                {
                    warnings.Add(tag + ": " + name + " - tiết diện không đủ chỗ theo bề rộng, bỏ qua.");
                    continue;
                }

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

                // Neo vào cột tại 2 đầu run nếu có cột: kéo thanh tới gần mặt xa của cột
                // (chừa lớp bảo vệ cột + đai cột + bán kính thanh).
                EndAnchor ancL = run.LeftAnchor;
                EndAnchor ancR = run.RightAnchor;
                double sAext = sA, sBext = sB;
                bool extendedL = false, extendedR = false;
                if (ancL != null)
                {
                    double target = ancL.WMin + ancL.Col.Cover + ds + layer.Dia * 0.5;
                    if (target < sA - 1e-6)
                    {
                        sAext = target;
                        extendedL = true;
                    }
                    double gap = ancL.WMax - (-sec.L * 0.5);
                    if (gap < -Mm(2))
                    {
                        warnings.Add(tag + ": " + name + " - cột đầu trái cách mặt dầm " + Fmt(ToMm(-gap)) + " mm.");
                    }
                    if (u0 < ancL.UMin - Mm(2) || u1 > ancL.UMax + Mm(2))
                    {
                        warnings.Add(tag + ": " + name + " - một phần bề rộng thép nằm ngoài tiết diện cột đầu trái; kiểm tra neo.");
                    }
                }
                if (ancR != null)
                {
                    double target = ancR.WMax - ancR.Col.Cover - ds - layer.Dia * 0.5;
                    if (target > sB + 1e-6)
                    {
                        sBext = target;
                        extendedR = true;
                    }
                    double gap = sec.L * 0.5 - ancR.WMin;
                    if (gap < -Mm(2))
                    {
                        warnings.Add(tag + ": " + name + " - cột đầu phải cách mặt dầm " + Fmt(ToMm(-gap)) + " mm.");
                    }
                    if (u0 < ancR.UMin - Mm(2) || u1 > ancR.UMax + Mm(2))
                    {
                        warnings.Add(tag + ": " + name + " - một phần bề rộng thép nằm ngoài tiết diện cột đầu phải; kiểm tra neo.");
                    }
                }

                // Bẻ neo 90° ở đầu thanh (hướng vào trong tiết diện: lớp trên bẻ xuống, lớp dưới bẻ lên).
                double dir = isTop ? -1.0 : 1.0;
                double beamBend = 0;
                if (opt.BendAnchorage)
                {
                    double available = isTop
                        ? pl.Vc - (-sec.H * 0.5 + cover + ds)
                        : (sec.H * 0.5 - cover - ds) - pl.Vc;
                    beamBend = Math.Min(lan, available);
                    if (beamBend < Mm(100))
                    {
                        beamBend = 0;
                        warnings.Add(tag + ": " + name + " - không đủ chiều cao để bẻ neo 90°, để thanh thẳng.");
                    }
                }
                double bendColL = ColBend(ancL, sec, pl.Vc, layer.Dia, ds, isTop, lan, opt);
                double bendColR = ColBend(ancR, sec, pl.Vc, layer.Dia, ds, isTop, lan, opt);

                bool endZoneBars = layer.Index > 1 && layer.Scope == BarScope.EndZones;
                if (endZoneBars)
                {
                    warnings.Add(tag + ": " + name + " (vùng gối) kết thúc trong nhịp" +
                                 (opt.BendAnchorage ? " — đã bẻ neo 90°; kiểm tra lại chiều dài neo." : " — kiểm tra chiều dài neo."));
                }
                else if (opt.BendAnchorage && ancL == null && ancR == null && beamBend > 0 && beamBend < lan - 1e-6)
                {
                    warnings.Add(tag + ": " + name + " — chiều dài bẻ neo 90° chỉ " + Fmt(ToMm(beamBend)) +
                                 " mm < yêu cầu " + Fmt(ToMm(lan)) + " mm (10.3.5.5: ≥ 15d và ≥ 200 mm).");
                }

                // Kiểm tra chiều dài neo vào cột tại 2 đầu run (10.3.5.5: ≥ 15d và ≥ 200 mm;
                // cho phép kể cả đoạn bẻ móc 90° trong cột).
                bool reachesL = layer.Index == 1 || layer.Scope == BarScope.FullSpan || layer.Scope == BarScope.EndZones;
                bool reachesR = reachesL;
                if (ancL != null && reachesL)
                {
                    double embed = -sec.L * 0.5 - sAext;
                    double hook = extendedL ? bendColL : 0;
                    if (embed <= 1e-6 || embed + hook < lan - 1e-6)
                    {
                        warnings.Add(tag + ": " + name + " — neo vào cột trái " + Fmt(ToMm(Math.Max(0, embed))) +
                                     " mm" + (hook > 1e-6 ? " + móc " + Fmt(ToMm(hook)) + " mm" : "") +
                                     " < yêu cầu " + Fmt(ToMm(lan)) + " mm (10.3.5.5).");
                    }
                }
                if (ancR != null && reachesR)
                {
                    double embed = sBext - sec.L * 0.5;
                    double hook = extendedR ? bendColR : 0;
                    if (embed <= 1e-6 || embed + hook < lan - 1e-6)
                    {
                        warnings.Add(tag + ": " + name + " — neo vào cột phải " + Fmt(ToMm(Math.Max(0, embed))) +
                                     " mm" + (hook > 1e-6 ? " + móc " + Fmt(ToMm(hook)) + " mm" : "") +
                                     " < yêu cầu " + Fmt(ToMm(lan)) + " mm (10.3.5.5).");
                    }
                }

                foreach (double[] seg in segs)
                {
                    bool atS = Math.Abs(seg[0] - sA) < 1e-5;
                    bool atE = Math.Abs(seg[1] - sB) < 1e-5;
                    double segA = atS && extendedL ? sAext : seg[0];
                    double segB = atE && extendedR ? sBext : seg[1];
                    double bendA = atS && extendedL ? bendColL : beamBend;
                    double bendB = atE && extendedR ? bendColR : beamBend;
                    if (segB <= segA + 1e-6) continue;

                    List<Curve> curves = BarCurves(sec, u0, pl.Vc, segA, segB, bendA, bendB, dir);
                    Rebar rb = CreateStandard(doc, run.Host, layer.Bar, sec.U, curves);
                    if (rb == null && (bendA > 1e-6 || bendB > 1e-6))
                    {
                        // Một số mô hình không tạo được shape có móc -> thử thanh thẳng.
                        curves = BarCurves(sec, u0, pl.Vc, segA, segB, 0, 0, dir);
                        rb = CreateStandard(doc, run.Host, layer.Bar, sec.U, curves);
                        if (rb != null)
                        {
                            warnings.Add(tag + ": " + name + " - không tạo được thanh bẻ neo, đã dùng thanh thẳng.");
                        }
                    }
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

        /// <summary>Chiều dài móc 90° khả dụng bên trong cột (theo phương đứng) cho một thanh dọc dầm.</summary>
        private static double ColBend(EndAnchor anc, BeamSection sec, double vc, double barDia, double ds,
            bool isTop, double lan, RebarOptions opt)
        {
            if (anc == null || !opt.BendAnchorage) return 0;
            double z = sec.P(0, vc, 0).Z;
            double inset = anc.Col.Cover + ds + barDia * 0.5;
            double room = isTop ? z - (anc.Col.MinZ + inset) : (anc.Col.MaxZ - inset) - z;
            double len = Math.Min(lan, room);
            return len >= Mm(100) ? len : 0;
        }

        private static List<Curve> BarCurves(BeamSection sec, double u, double vc, double sA, double sB,
            double bendA, double bendB, double dir)
        {
            var pts = new List<XYZ>(4);
            if (bendA > 1e-6) pts.Add(sec.P(u, vc + dir * bendA, sA));
            pts.Add(sec.P(u, vc, sA));
            pts.Add(sec.P(u, vc, sB));
            if (bendB > 1e-6) pts.Add(sec.P(u, vc + dir * bendB, sB));

            var curves = new List<Curve>(pts.Count - 1);
            for (int i = 0; i < pts.Count - 1; i++) curves.Add(Line.CreateBound(pts[i], pts[i + 1]));
            return curves;
        }

        // =====================================================================
        //  Thép đai chia vùng
        // =====================================================================
        private static bool CreateStirrupSets(
            Document doc, Element beam, BeamSection sec, double inset,
            double uS0, double uS1, double vS0, double vS1, double arrayLen,
            double zoneLen, double sDense, double sMid, RebarBarType stirBar, RebarHookType hook,
            List<View3D> views, List<ElementId> created, out string error)
        {
            error = null;
            List<double> pos = RebarLayout.StirrupPositions(arrayLen, zoneLen, sDense, sMid);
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

        internal static double ResolveCover(Element beam, RebarOptions opt)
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

        private static int DeleteOld(Document doc, IList<FamilyInstance> beams, List<ColumnSection> columns)
        {
            var hosts = new List<Element>();
            var seenHosts = new HashSet<ElementId>();
            foreach (FamilyInstance beam in beams)
            {
                if (beam != null && seenHosts.Add(beam.Id)) hosts.Add(beam);
            }
            if (columns != null)
            {
                foreach (ColumnSection col in columns)
                {
                    if (col != null && col.Column != null && seenHosts.Add(col.Column.Id)) hosts.Add(col.Column);
                }
            }

            var ids = new List<ElementId>();
            foreach (Element host in hosts)
            {
                RebarHostData hd;
                try { hd = RebarHostData.GetRebarHostData(host); } catch { continue; }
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
