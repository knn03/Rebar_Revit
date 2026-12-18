using System;
using System.Reflection;
using Autodesk.Revit.UI;

namespace BeamRebarBasic
{
    /// <summary>
    /// Entry point của add-in: chỉ tạo 1 tab + 1 nút trên ribbon lúc Revit khởi động.
    /// Không đăng ký updater / external event / WPF nên không tốn tài nguyên khi Revit chạy.
    /// </summary>
    public sealed class App : IExternalApplication
    {
        private const string TabName = "Rebar Basic";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                application.CreateRibbonTab(TabName);
            }
            catch
            {
                // Tab đã tồn tại (ví dụ add-in cùng bộ đã tạo trước đó) -> dùng lại.
            }

            try
            {
                RibbonPanel panel = application.CreateRibbonPanel(TabName, "Dầm");
                var button = new PushButtonData(
                    "BeamRebarBasic",
                    "Thép\ndầm",
                    Assembly.GetExecutingAssembly().Location,
                    typeof(CmdBeamRebar).FullName)
                {
                    ToolTip = "Tạo thép dọc + thép đai cho dầm bê tông được chọn",
                    LongDescription =
                        "Chọn một hoặc nhiều dầm (Structural Framing) rồi bấm nút này. " +
                        "Mỗi dầm chỉ sinh 3 bộ thép (lớp trên, lớp dưới, thép đai) nhờ layout set của Revit, " +
                        "nên số lượng phần tử rất nhỏ và file nhẹ."
                };
                panel.AddItem(button);
            }
            catch
            {
                // Lỗi ribbon không bao giờ được làm hỏng quá trình khởi động Revit.
            }

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }
    }
}
