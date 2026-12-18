using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace BeamRebarBasic
{
    /// <summary>
    /// Lệnh chính: lấy dầm đang chọn (hoặc cho phép pick nếu chưa chọn) -> hỏi thông số -> chạy engine.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class CmdBeamRebar : IExternalCommand
    {
        private static readonly ElementId FramingCategoryId = new ElementId(BuiltInCategory.OST_StructuralFraming);

        // Giữ thông số trong phiên Revit; file settings.txt giữ qua các lần mở Revit.
        private static RebarOptions _lastOptions;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            // Bắt mọi lỗi bất ngờ để không bao giờ hiện hộp thoại lỗi hệ thống của Revit.
            try
            {
                return Run(commandData);
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Thép dầm - lỗi", ex.Message);
                return Result.Cancelled;
            }
        }

        private static Result Run(ExternalCommandData commandData)
        {
            UIApplication uiApp = commandData.Application;
            UIDocument uidoc = uiApp != null ? uiApp.ActiveUIDocument : null;
            Document doc = uidoc != null ? uidoc.Document : null;
            if (doc == null) return Result.Cancelled;

            // 1. Lấy dầm: ưu tiên selection hiện tại, nếu chưa có thì cho người dùng pick.
            List<FamilyInstance> beams = CollectBeams(doc, uidoc.Selection.GetElementIds());
            if (beams.Count == 0)
            {
                try
                {
                    IList<Reference> refs = uidoc.Selection.PickObjects(
                        ObjectType.Element, new BeamSelectionFilter(),
                        "Chọn dầm bê tông (có thể quét nhiều dầm), xong bấm Finish");
                    beams = CollectBeams(doc, refs.Select(r => r.ElementId));
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }
            }
            if (beams.Count == 0)
            {
                TaskDialog.Show("Thép dầm",
                    "Không có dầm hợp lệ (Structural Framing) nào được chọn.\n" +
                    "Hãy chọn dầm trong mô hình rồi bấm lại nút Thép dầm.");
                return Result.Cancelled;
            }

            // 2. Kiểm tra tài nguyên tối thiểu trước khi mở hộp thoại.
            List<BarTypeItem> barTypes = BarTypeCatalog.Load(doc);
            if (barTypes.Count == 0)
            {
                TaskDialog.Show("Thép dầm",
                    "Mô hình chưa có Rebar Bar Type (kiểu thanh thép).\n" +
                    "Hãy tạo hoặc load ít nhất một loại thanh thép (ví dụ Ø8, Ø20) rồi chạy lại.");
                return Result.Cancelled;
            }

            // 3. Hộp thoại thông số (modal theo cửa sổ Revit).
            RebarOptions current = _lastOptions ?? RebarOptions.Load();

            // Đọc nhanh tiết diện 1 dầm để vẽ hình xem trước mặt cắt ngang (chưa sửa model).
            double bMm, hMm, hostCoverMm;
            ReadPreviewSection(doc, beams, current, out bMm, out hMm, out hostCoverMm);

            RebarOptions chosen;
            using (var form = new OptionsForm(beams.Count, barTypes, current, bMm, hMm, hostCoverMm))
            {
                DialogResult dr = form.ShowDialog(new OwnerWindow(uiApp.MainWindowHandle));
                if (dr != DialogResult.OK) return Result.Cancelled;
                chosen = form.Result;
            }
            if (chosen == null) return Result.Cancelled;
            _lastOptions = chosen;
            chosen.Save();

            // 4. Chạy engine.
            EngineResult res;
            try
            {
                res = new RebarEngine().Run(doc, beams, chosen);
            }
            catch (Exception ex)
            {
                TaskDialog.Show("Thép dầm - lỗi", ex.Message);
                return Result.Cancelled;
            }

            // 5. Báo cáo kết quả.
            var sb = new StringBuilder();
            sb.AppendLine("Dầm đã tạo thép: " + res.BeamsOk + "/" + beams.Count);
            sb.AppendLine("Số bộ thép (Rebar set) đã tạo: " + res.SetsCreated);
            if (res.MergedRuns > 0)
            {
                sb.AppendLine("Nhóm dầm thẳng hàng nối thép dọc liên tục: " + res.MergedRuns +
                              " (gồm " + res.MergedBeams + " dầm)");
            }
            if (res.AnchoredEnds > 0) sb.AppendLine("Đầu run dầm có cột để neo thép dọc vào: " + res.AnchoredEnds);
            if (res.ColumnsOk > 0)
            {
                sb.AppendLine("Cột đã vẽ khung thép sơ bộ (4 thanh góc + đai): " + res.ColumnsOk +
                              " cột (" + res.ColumnSetsCreated + " bộ thép)");
            }
            if (res.OldDeleted > 0) sb.AppendLine("Đã xóa thép cũ của add-in: " + res.OldDeleted);
            sb.AppendLine("Thời gian: " + res.ElapsedMs.ToString("0") + " ms");
            if (res.Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Cảnh báo (" + res.Warnings.Count + "):");
                foreach (string w in res.Warnings.Take(12)) sb.AppendLine("• " + w);
                if (res.Warnings.Count > 12) sb.AppendLine("… và " + (res.Warnings.Count - 12) + " cảnh báo khác.");
            }

            var td = new TaskDialog("Thép dầm – TCVN 5574:2018")
            {
                MainInstruction = res.BeamsOk > 0 ? "Đã tạo thép dầm theo TCVN 5574:2018" : "Không tạo được thép",
                MainContent = sb.ToString()
            };
            td.Show();
            return Result.Succeeded;
        }

        /// <summary>Đọc tiết diện và lớp bảo vệ của dầm đầu tiên đọc được, phục vụ hình xem trước.</summary>
        private static void ReadPreviewSection(Document doc, List<FamilyInstance> beams, RebarOptions opt,
            out double bMm, out double hMm, out double coverMm)
        {
            bMm = 220;
            hMm = 400;
            coverMm = opt.CoverMm;

            var geomOptions = new Options
            {
                ComputeReferences = false,
                DetailLevel = ViewDetailLevel.Fine,
                IncludeNonVisibleObjects = false
            };

            foreach (FamilyInstance beam in beams)
            {
                try
                {
                    if (!RebarHostData.IsValidHost(beam)) continue;
                    BeamSection sec;
                    string err;
                    if (!BeamGeometryReader.TryRead(beam, geomOptions, out sec, out err)) continue;
                    bMm = Tcvn5574.ToMm(sec.B);
                    hMm = Tcvn5574.ToMm(sec.H);
                    coverMm = Tcvn5574.ToMm(RebarEngine.ResolveCover(beam, opt));
                    return;
                }
                catch
                {
                    // Dầm lỗi hình học -> thử dầm tiếp theo, cuối cùng dùng giá trị mặc định.
                }
            }
        }

        private static List<FamilyInstance> CollectBeams(Document doc, IEnumerable<ElementId> ids)
        {
            var list = new List<FamilyInstance>();
            if (ids == null) return list;
            var seen = new HashSet<ElementId>();
            foreach (ElementId id in ids)
            {
                if (id == null || !seen.Add(id)) continue;
                Element e = doc.GetElement(id);
                var fi = e as FamilyInstance;
                if (fi != null && fi.Category != null && fi.Category.Id.Equals(FramingCategoryId))
                {
                    list.Add(fi);
                }
            }
            return list;
        }

        /// <summary>Bọc IntPtr của cửa sổ Revit để WinForms dùng làm owner (hộp thoại luôn nổi trên Revit).</summary>
        private sealed class OwnerWindow : IWin32Window
        {
            public IntPtr Handle { get; }

            public OwnerWindow(IntPtr handle)
            {
                Handle = handle;
            }
        }

        private sealed class BeamSelectionFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                var fi = elem as FamilyInstance;
                return fi != null && fi.Category != null && fi.Category.Id.Equals(FramingCategoryId);
            }

            public bool AllowReference(Reference reference, XYZ position)
            {
                return false;
            }
        }
    }
}
