# BeamRebarBasic — add-in gắn thép cơ bản cho dầm (Revit 2025)

Add-in nhẹ, **1 file DLL ~31 KB**, không phụ thuộc thư viện ngoài (chỉ dùng Revit API + WinForms có sẵn trong .NET).

## 1. Cài đặt

```powershell
cd "C:\Users\Admin\Documents\Default Project\BeamRebarBasic"
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Sau đó **khởi động lại Revit**. Add-in được copy vào:

- `%APPDATA%\Autodesk\Revit\Addins\2025\BeamRebarBasic.addin`
- `%APPDATA%\Autodesk\Revit\Addins\2025\BeamRebarBasic.dll`

Gỡ cài đặt: `powershell -ExecutionPolicy Bypass -File .\uninstall.ps1`.

> Máy này chạy Revit 2025.5 với runtime **.NET 10** (`RevitAPI.runtimeconfig.json`: `tfm: net10.0`), nên project nhắm `net10.0-windows`.
> Nếu build cho bản Revit khác (ví dụ Revit 2025 dùng .NET 8), sửa `TargetFramework` trong `BeamRebarBasic.csproj` và truyền `-RevitDir` đúng thư mục cài Revit.

## 2. Sử dụng

1. Mở view 3D hoặc mặt đứng/mặt cắt có dầm.
2. Chọn một hoặc nhiều **dầm bê tông** (Structural Framing) — hoặc bấm nút rồi quét chọn dầm.
3. Vào tab **Rebar Basic** → nút **Thép dầm**.
4. Nhập thông số:
   - Thép dọc lớp trên / lớp dưới: đường kính (chọn từ Rebar Bar Type có trong mô hình) + số thanh.
   - Thép đai: đường kính + khoảng cách (mm).
   - Lớp bảo vệ: tự lấy từ Cover Type chung của cấu kiện, hoặc nhập tay.
   - Xóa thép cũ của add-in khi chạy lại (mặc định bật).
   - Giảm lag: tắt "unobscured" ở các 3D view khác.
5. Bấm **Tạo thép**. Kết quả báo số dầm thành công, số bộ thép, thời gian chạy (ms) và cảnh báo (nếu có).

Thông số được lưu tại `%APPDATA%\BeamRebarBasic\settings.txt` để lần sau mở lại đúng cấu hình cũ.

## 3. Add-in tạo ra gì?

Với mỗi dầm: **3 Rebar element (3 bộ thép)**:

| Bộ thép | Tạo bởi | Layout |
|---|---|---|
| Thép dọc lớp trên | 1 thanh thẳng + `SetLayoutAsFixedNumber` | Phân bố đều theo bề rộng dầm, đúng số thanh |
| Thép dọc lớp dưới | 1 thanh thẳng + `SetLayoutAsFixedNumber` | Phân bố đều theo bề rộng dầm, đúng số thanh |
| Thép đai | 1 vòng kín chữ nhật (móc 135° nếu mô hình có hook) + `SetLayoutAsMaximumSpacing` | Revit tự tính số đai, bước ≤ khoảng cách nhập |

- Tim thép đai cách mặt bê tông `cover + ds/2`; tim thép dọc nằm trong tim đai `+ ds/2 + dl/2`.
- Thép dọc chạy hết chiều dài bê tông, chừa cover ở 2 đầu.
- Hình học lấy từ **solid lớn nhất của dầm** (`GetInstanceGeometry()` đã tính cả join/cut với cột/dầm khác), nên dầm xiên vẫn xử lý đúng theo hệ trục cục bộ U (rộng) – V (cao) – W (trục dầm).
- Thép do add-in tạo được đánh dấu bằng tham số **Comments = `BeamRebarBasic`**; lần chạy sau sẽ tự xóa thép cũ đó (trong cùng transaction) rồi tạo lại, không sinh trùng.

## 4. Vì sao nhẹ và hạn chế lag khi số lượng thép lớn?

1. **Layout set thay vì tạo từng thanh**: 1 dầm = 3 Rebar element dù có 100 đai + 10 thanh dọc. Nếu tạo từng thanh sẽ là ~110 element → giảm hàng chục lần số element, số constraint, dung lượng file và chi phí regenerate.
2. **Một Transaction cho cả batch**: tất cả dầm được tạo trong một lần, Revit chỉ regenerate **một lần** lúc commit; `Ctrl+Z` hoàn tác cả batch.
3. **Không gọi `doc.Regenerate()` trong vòng lặp**, không dựng hình/boolean, không quét toàn bộ phần tử mỗi dầm — chỉ 1 lần lọc Bar Type/Shape/Hook/3D view ở đầu.
4. **Tắt cảnh báo tự động** bằng `IFailuresPreprocessor` để không có hộp thoại nào chặn giữa batch.
5. **Không bật "unobscured" ở các 3D view khác**: thép mới chỉ hiển thị rõ ở view đang mở; các 3D view khác không phải dựng hình toàn bộ thanh thép.
6. **Một dầm lỗi không kéo đổ cả batch**: lỗi được bắt riêng từng dầm, phần đã tạo dở của dầm đó bị xóa, các dầm còn lại vẫn tiếp tục.
7. **Không có updater / external event / WPF / data binding**: lúc Revit chạy add-in gần như không tiêu tốn tài nguyên; DLL chỉ ~31 KB, C# biên dịch Release tối ưu.

Mẹo khi mô hình rất lớn: chia thành từng nhóm dầm (theo tầng/khu vực) để chạy; mỗi lần chạy vẫn chỉ 1 transaction.

## 5. Giới hạn của bản "cơ bản"

- Chỉ dầm thẳng dạng `FamilyInstance` thuộc category Structural Framing (bỏ qua dầm cong, dầm in-place, dầm thép/không phải host bê tông hợp lệ — có cảnh báo).
- Tiết diện chữ nhật theo bao ngoài (dầm L/T sẽ lấy hình chữ nhật bao; chưa tách theo sườn/cánh).
- 1 lớp thép trên + 1 lớp thép dưới, chưa có thanh bổ sung gối, thép xiên, thép chờ, nối chồng, móc ở đầu thanh dọc.
- Thép đai 1 loại bước đều suốt dầm (chưa chia vùng dày ở gối như TCVN/ACI).
- Chưa kiểm tra hàm lượng/khoảng cách theo tiêu chuẩn thiết kế; mục đích là dựng hình thép nhanh và nhẹ.
- Không tự load Bar Type/Shape; nếu mô hình thiếu, add-in báo rõ. Thư viện shape có sẵn tại:
  `E:\rvt2025\Libraries\English\US\Structural Rebar Shapes` (load các file `M_*.rfa` cần dùng, thường `M_00` cho thanh thẳng và `M_51` cho đai kín chữ nhật).

## 6. Cấu trúc mã nguồn

| File | Vai trò |
|---|---|
| `App.cs` | `IExternalApplication`: tạo tab + nút ribbon |
| `CmdBeamRebar.cs` | `IExternalCommand`: nhận selection/pick dầm, mở hộp thoại, gọi engine, báo kết quả |
| `OptionsForm.cs` | Hộp thoại WinForms nhập thông số |
| `Options.cs` | `RebarOptions` (lưu/đọc settings), danh mục Bar Type |
| `BeamGeometry.cs` | Đọc hình học dầm 1 lần → hệ trục cục bộ U/V/W + kích thước B/H/L |
| `RebarEngine.cs` | Tạo thép: layout set, transaction, xử lý lỗi, dọn thép cũ, tắt unobscured view khác |
| `install.ps1` / `uninstall.ps1` | Build + copy/gỡ vào thư mục Addins của Revit 2025 |

## 7. Hướng phát triển tiếp (nếu cần)

- Dầm nhiều nhịp: tách theo gối, thêm thanh bổ sung gối, neo vào cột.
- Thép đai chia vùng (dày đầu dầm, thưa giữa nhịp) bằng nhiều Rebar set hoặc `SetBarIncluded`.
- Thêm móc cho thép dọc tại gối, nối chồng theo chiều dài neo.
- Xuất bảng thống kê thép (Rebar Schedule) — chỉ cần dùng đúng loại thanh/shape đã tạo.
- Tùy chọn xóa thép cũ theo từng dầm thay vì cả batch.
