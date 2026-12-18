# BeamRebarBasic — add-in gắn thép dầm theo TCVN 5574:2018 (Revit 2025)

Add-in nhẹ, **1 file DLL ~77 KB**, không phụ thuộc thư viện ngoài (chỉ dùng Revit API + WinForms có sẵn trong .NET).

Tính năng chính:
- **Xem trước mặt cắt ngang**: hộp thoại vẽ sơ đồ tiết diện dầm (bê tông, lớp bảo vệ, đai, thép dọc lớp 1–3, thép mặt bên) và bước đai thực dùng, cập nhật ngay khi đổi thông số.
- **Thép đai chia vùng**: bước dày ở 2 đầu dầm (vùng gối), bước thưa giữa nhịp — tự động giới hạn theo TCVN 5574:2018 (10.3.4.3).
- **Thép dọc lớp 2, lớp 3** (cả trên và dưới): bố trí thêm lớp phụ, có thể chọn phạm vi **suốt dầm**, **vùng gối 2 đầu** (lớp trên) hoặc **giữa nhịp** (lớp dưới).
- **Nối thép dọc qua dầm thẳng hàng**: các dầm cùng đường tim, cùng cao độ, cùng tiết diện (sai số vài mm) được gộp thành 1 "run" — thanh dọc chạy liên tục qua các dầm, không cắt rời ở gối; thép đai cũng trải liên tục trên cả run (vùng gối ở 2 đầu run, giữa nhịp ở giữa run).
- **Bẻ neo 90° đầu thanh dọc**: hai đầu thanh được uốn vào trong tiết diện (lớp trên bẻ xuống, lớp dưới bẻ lên) với chiều dài bẻ `≥ 15d` và `≥ 200 mm` trong phạm vi tiết diện (10.3.5.5); áp dụng cho thanh suốt dầm và thanh lớp 2/3 cắt tại vùng gối/giữa nhịp.
- **Neo thép dọc dầm vào cột**: tự dò cột bê tông tại 2 đầu dầm/run (Structural Columns hoặc Columns, cột đứng), kéo thanh dọc tới gần mặt xa của cột (chừa cover cột + đai cột + bán kính thanh), bẻ móc 90° trong cột nếu bật bẻ neo; kiểm tra chiều dài neo `≥ 15d` và `≥ 200 mm` (10.3.5.5), cảnh báo nếu cột quá nông/không có cột.
- **Vẽ khung thép cột sơ bộ tại gối neo** (tùy chọn *ColumnRebar*, mặc định bật): 4 thanh dọc góc chạy suốt chiều cao cột (đường kính theo thanh dọc dầm lớn nhất) + đai kín bước đều `≤ min(150; 15d_đai)`; chỉ nhằm minh hoạ/định vị gối neo cho thép dầm, **không phải thiết kế cốt thép cột**.
- **Kiểm tra cấu tạo theo TCVN 5574:2018 chương 10**: lớp bảo vệ (Bảng 19), khoảng cách thông thủy tối thiểu (10.3.2), khoảng cách tim tối đa (10.3.3.3), số thanh tối thiểu (10.3.3.4), thép kéo vào gối (10.3.3.5), đường kính đai tối thiểu (10.3.4.2), chống phình thép nén (10.3.4.4), neo tối thiểu (10.3.5.5), thép mặt bên khi h > 700 mm (10.4.13).

## 1. Cài đặt

```powershell
cd "E:\Rebar_Revit\BeamRebarBasic"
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
   - **Thép dọc lớp trên/dưới**: mỗi hướng có lớp 1 (bắt buộc), lớp 2, lớp 3 (số thanh = 0 để tắt). Lớp 2/3 chọn phạm vi: *Suốt dầm* / *Vùng gối (2 đầu)* cho lớp trên, hoặc *Suốt dầm* / *Giữa nhịp* cho lớp dưới.
   - **Thép đai**: đường kính, bước vùng gối, bước giữa nhịp (0 = tự động lấy giới hạn lớn nhất theo 10.3.4.3), chiều dài vùng gối mỗi đầu (0 = L/4, ≥ 500 mm, ≤ L/3). Tùy chọn bê tông cấp B70–B100 (giới hạn 250/400 mm).
   - **Lớp bảo vệ**: tự lấy từ Cover Type chung của cấu kiện, hoặc nhập tay; chọn điều kiện làm việc theo Bảng 19 (≥20/25/30/40 mm). Engine luôn đảm bảo cover ≥ đường kính thanh lớn nhất và ≥ 10 mm.
   - **Tùy chọn**: thép cấu tạo mặt bên khi h > 700 mm, bẻ neo 90° đầu thanh dọc, nối thanh dọc liên tục qua dầm thẳng hàng, vẽ thép cột sơ bộ tại gối neo, xóa thép cũ của add-in khi chạy lại, tắt "unobscured" ở các 3D view khác.
   - **Xem trước mặt cắt ngang** (khung bên phải): hình vẽ cập nhật trực tiếp theo mọi thay đổi — tiết diện B×H của dầm đầu tiên đọc được, lớp bảo vệ thực dùng, đai, thép dọc lớp 1–3 (đỏ = trên, xanh = dưới), thép mặt bên, bước đai thực dùng sau khi kẹp theo TCVN và ghi chú bẻ neo/neo vào cột.
5. Bấm **Tạo thép**. Kết quả báo số dầm thành công, số bộ thép (Rebar set), số nhóm dầm thẳng hàng đã nối, số đầu dầm có cột neo, số cột đã vẽ khung thép sơ bộ, thời gian chạy (ms) và **cảnh báo cấu tạo** (nếu có, kèm số điều khoản TCVN).

Thông số được lưu tại `%APPDATA%\BeamRebarBasic\settings.txt` để lần sau mở lại đúng cấu hình cũ.

## 3. Add-in tạo ra gì?

Với mỗi dầm, mỗi nhóm thanh là **1 Rebar element** (layout set của Revit):

| Bộ thép | Số Rebar set | Layout |
|---|---|---|
| Thép dọc lớp 1 trên / dưới | 2 | 1 thanh thẳng + `SetLayoutAsFixedNumber` phân bố đều theo bề rộng |
| Thép dọc lớp 2, 3 (nếu bật) | 1–4 | Tương tự; nếu chọn *Vùng gối* → 2 set (đầu trái + đầu phải); nếu *Giữa nhịp* → 1 set |
| Thép đai chia vùng | 1–3 | Mỗi đoạn bước đều (gối trái – giữa nhịp – gối phải) là 1 set với `SetLayoutAsFixedNumber`; run gộp dầm dùng chung 1 bộ đai cho cả run |
| Thép mặt bên (h > 700 mm) | 2 | 1 set mỗi mặt, phân bố theo chiều cao (bước ≤ 400 mm) |
| Bẻ neo 90° đầu thanh dọc | 0 | Polyline 3–4 điểm trong mỗi set dọc (không tăng số Rebar) |
| Thép cột sơ bộ (tùy chọn) | 5 / cột | 4 Rebar element thanh dọc góc (single) + 1 Rebar set đai kín chữ nhật chạy suốt chiều cao cột; gom cột trùng giữa các run và chỉ tạo 1 lần |

Ví dụ dầm thường (1 lớp trên + 1 lớp dưới + đai chia 3 vùng) = **5 Rebar element** thay vì hàng trăm thanh rời.

### Cách tính vị trí

- Tim đai cách mặt bê tông `cover + ds/2`; thanh dọc lớp 1 nằm trong đai, tim cách mặt `cover + ds + dl/2`.
- Các lớp dọc phía trên xếp từ trên xuống, phía dưới xếp từ dưới lên. Khe hở thông thủy giữa 2 lớp kề nhau: `max(dl; 30 mm)` cho lớp trên, `max(dl; 25 mm)` cho lớp dưới, và `≥ 50 mm` khi lớp thứ 3 trở lên (10.3.2).
- Thanh lớp 2/3 *Vùng gối* (trên): mỗi đầu dầm 1 đoạn dài `chiều dài vùng gối + 15d (≥ 200 mm)`; *Giữa nhịp* (dưới): thanh phủ đoạn giữa, mỗi đầu kéo quá mốc vùng gối `max(0; chiều dài vùng gối − 15d)`.
- Thép đai: vùng gối mỗi đầu dài `Lzone`, thanh đầu tiên và cuối cùng sát lớp bảo vệ (cách tim `cover + ds/2`); các thanh giữa nhịp được chia đều sao cho bước ≤ bước giữa nhịp.
- Hình học lấy từ **solid lớn nhất của dầm** (`GetInstanceGeometry()` đã tính cả join/cut với cột/dầm khác), nên dầm xiên vẫn xử lý đúng theo hệ trục cục bộ U (rộng) – V (cao) – W (trục dầm).
- Thép do add-in tạo được đánh dấu bằng tham số **Comments = `BeamRebarBasic`**; lần chạy sau sẽ tự xóa thép cũ đó trên các dầm được chọn và các cột tại gối neo (trong cùng transaction) rồi tạo lại, không sinh trùng.

### Neo thép dọc vào cột (`ColumnRebar` / `BendAnchorage`)

- **Dò cột**: quét `Structural Columns` và `Columns` (FamilyInstance), lọc nhanh bằng bounding box quanh 2 đầu dầm/run, rồi đọc solid lớn nhất để lấy tiết diện chữ nhật, trục ngang, cao độ chân/đỉnh và lớp bảo vệ (tự động theo Cover Type cột nếu bật, luôn ≥ Bảng 19 và ≥ đường kính thanh).
- **Chọn cột tại đầu dầm**: cột phải giao cao độ với dầm, có mặt ngang nằm trong vùng đầu dầm (dung sai 30 mm) và chồng bề rộng với dầm; nếu có nhiều cột thì ưu tiên cột chứa tim dầm và cột "sâu" theo phương dầm hơn.
- **Kéo thanh dọc vào cột**: tại đầu có cột, thanh được kéo từ vị trí chừa cover dầm tới `mặt xa cột − cover cột − đai cột − bán kính thanh`; thanh dọc lớp 1 và lớp 2/3 *Vùng gối* đều được kéo vào cột. Nếu bật bẻ neo, đoạn móc 90° được bẻ trong cột với chiều dài `min(max(15d; 200 mm); khoảng trống đứng trong cột)` (lớp trên bẻ xuống, lớp dưới bẻ lên).
- **Kiểm tra neo**: cảnh báo nếu chiều sâu kéo vào cột + móc < `max(15d; 200 mm)` (10.3.5.5), nếu cột cách mặt dầm, hoặc nếu bề rộng dải thanh vượt quá bề rộng cột theo phương vuông góc dầm. Nếu không tìm thấy cột tại đầu nào, thanh giữ cách neo cũ trong dầm và có cảnh báo.
- **Khung thép cột sơ bộ**: 4 thanh dọc góc (cùng Bar Type gần nhất với đường kính thép dọc dầm lớn nhất), đai kín bước `≤ min(150 mm; 15d_đai)` chạy suốt chiều cao cột. Mỗi cột chỉ tạo 1 lần dù được nhiều run dầm dùng chung. Đây chỉ là cốt thép minh hoạ gối neo, chưa tính toán/thiết kế cột.
- Bỏ chọn *Vẽ thép cột sơ bộ...* → không tạo thép cột, nhưng thanh dọc dầm vẫn có thể kéo vào cột nếu đọc được cột.

### Nối dầm thẳng hàng thành run (`MergeCollinear`)

- Hai dầm được coi là cùng một run khi: trục dầm song song (cùng hoặc ngược hướng), lệch tim ngang ≤ 10 mm, lệch cao độ ≤ 10 mm, chênh B và H ≤ 2 mm, chênh lớp bảo vệ ≤ 10 mm, và khoảng hở giữa hai đầu dầm ≤ 300 mm (cho phép chồng đầu ≤ 300 mm tại gối).
- Gom theo kiểu lan truyền: dầm A nối B, B nối C, … tạo thành một dãy; mỗi dãy là 1 run. Thanh dọc của cả run là **một Rebar set duy nhất** đặt trên dầm đầu tiên (host), chạy suốt chiều dài gộp.
- Thép đai của cả run được tạo **liên tục như một dầm dài**: 1–3 set (gối đầu run – giữa run – gối cuối run), dùng tiết diện/lớp bảo vệ chung của run. Nếu cần vùng đai dày tại gối giữa (dầm nhiều nhịp) thì bỏ chọn nối run để mỗi dầm có vùng gối riêng.
- Vị trí cắt thanh lớp 2/3, vùng đai dày và chiều dài run đều tính theo chiều dài run gộp (`L_run/4`, ≥ 500, ≤ `L_run/3`).
- Bỏ chọn tùy chọn *Nối thanh dọc liên tục…* → mỗi dầm tạo thép riêng như cũ.

### Bẻ neo 90° đầu thanh dọc (`BendAnchorage`)

- Mỗi đoạn thanh dọc được tạo từ polyline: đoạn bẻ cuối `bendLen` theo phương V (lớp trên bẻ xuống, lớp dưới bẻ lên) + đoạn chạy dọc + đoạn bẻ cuối đối xứng, tạo thành shape móc 2 đầu.
- `bendLen = min(max(15d; 200 mm); chiều cao khả dụng)` — chiều cao khả dụng tính từ tim lớp tới mặt trong đai ở phía đối diện. Nếu `< 100 mm` thì để thanh thẳng và cảnh báo; nếu `< max(15d; 200 mm)` thì vẫn bẻ nhưng cảnh báo chưa đủ chiều dài neo.
- Engine thử tạo shape chuẩn trước; nếu thư viện shape không có dạng móc 2 đầu, Revit sẽ tự sinh shape mới; nếu vẫn không được thì lùi về thanh thẳng và cảnh báo.
- Khi đầu thanh neo vào cột, chiều dài móc được tính theo khoảng trống đứng **bên trong cột** (thay vì chiều cao dầm) và đầu thanh được kéo dài tới gần mặt xa của cột.
- Bỏ chọn tùy chọn *Bẻ neo 90°…* → thanh thẳng như phiên bản cũ.

## 4. Cấu tạo theo TCVN 5574:2018 (chương 10)

| Điều khoản | Nội dung | Cách add-in xử lý |
|---|---|---|
| 10.3.1.2 – Bảng 19 | Chiều dày tối thiểu lớp bê tông bảo vệ: 20 / 25 / 30 / 40 mm theo điều kiện làm việc | Chọn điều kiện trong hộp thoại; nếu cover (tự động hoặc nhập tay) nhỏ hơn tối thiểu, bằng đường kính thanh lớn nhất hoặc < 10 mm → **tự tăng** và cảnh báo |
| 10.3.2 | Khoảng cách thông thủy tối thiểu giữa thanh dọc: lớp dưới 1–2 ≥ max(d; 25 mm); lớp trên 1–2 ≥ max(d; 30 mm); lớp thứ 3 trở lên ≥ max(d; 50 mm) | Dùng để tính vị trí lớp và kiểm tra bề rộng; nếu không đủ chỗ → **giảm số thanh** cho vừa và cảnh báo |
| 10.3.3.3 | Khoảng cách tối đa giữa trục thanh dọc: 200 mm (h ≤ 150 mm); min(1,5h; 400 mm) (h > 150 mm) | Cảnh báo kèm số thanh tối thiểu nên dùng |
| 10.3.3.4 | Dầm bề rộng > 150 mm: ≥ 2 thanh chịu kéo | Cảnh báo nếu lớp chỉ có 1 thanh |
| 10.3.3.5 | Tại gối, thép chịu kéo kéo vào gối ≥ 1/2 diện tích thép trong nhịp và ≥ 2 thanh | Cảnh báo nếu lớp dưới chỉ có lớp 1 chạy suốt mà diện tích < 50% |
| 10.3.4.2 | Đường kính đai khung buộc chịu uốn ≥ 6 mm (8 mm với B70–B100) và ≥ 0,25 đường kính thép dọc lớn nhất | **Tự nâng** lên Bar Type gần nhất đủ yêu cầu và cảnh báo |
| 10.3.4.3 | Bước đai: vùng có lực cắt tính toán ≤ min(0,5h0; 300 mm) (250 mm với B70–B100); vùng chỉ bê tông chịu cắt ≤ min(0,75h0; 500 mm) (400 mm với B70–B100) | Tự động lấy giới hạn (làm tròn xuống 10 mm) nếu nhập 0; nếu nhập vượt → **tự giảm** và cảnh báo. `h0 = h − (cover + ds + d_thép_kéo/2)` |
| 10.3.4.4 | Bước đai chống phình thép dọc chịu nén ≤ min(15d; 500 mm) (400 mm với B70–B100) | Cảnh báo khi vượt |
| 10.3.4.9 | Đai phải neo chắc ở đầu (móc 135° hoặc hàn) | Dùng Rebar Hook Type gần 135° nhất có trong mô hình |
| 10.3.5.5 | Chiều dài neo thực tế ≥ 15ds và ≥ 200 mm | Đoạn kéo dài tối thiểu của thanh lớp 2/3 khi cắt thép; chiều dài bẻ neo 90° đầu thanh dọc; chiều sâu kéo thanh vào cột + móc trong cột (cảnh báo nếu thiếu) |
| 10.4.11 | Vùng neo thép dầm trong nút khung dầm–cột cần cốt thép ngang (đai kín/U) | Khung đai cột sơ bộ bước ≤ min(150 mm; 15d) bao quanh vùng neo tại gối |
| 10.4.13 | Dầm cao h > 700 mm: thép dọc cấu tạo mặt bên, bước ≤ 400 mm | Toggle (mặc định bật): tự tạo 1 set mỗi mặt bên |

**Chiều dài vùng đai dày:** TCVN 5574:2018 không quy định cứng chiều dài vùng gối mà phụ thuộc biểu đồ lực cắt. Add-in mặc định lấy `L/4` (không nhỏ hơn 500 mm, không lớn hơn `L/3`) và cho phép người dùng nhập chiều dài vùng gối theo thiết kế; mọi giới hạn bước đai vẫn theo 10.3.4.3.

## 5. Vì sao nhẹ và hạn chế lag khi số lượng thép lớn?

1. **Layout set thay vì tạo từng thanh**: 1 dầm chỉ vài Rebar element (thường 5–8) dù có hàng trăm thanh. Nếu tạo từng thanh sẽ là hàng trăm element → giảm hàng chục lần số element, constraint, dung lượng file và chi phí regenerate.
2. **Một Transaction cho cả batch**: tất cả dầm được tạo trong một lần, Revit chỉ regenerate **một lần** lúc commit; `Ctrl+Z` hoàn tác cả batch.
3. **Không gọi `doc.Regenerate()` trong vòng lặp**, không boolean, không quét toàn bộ phần tử mỗi dầm — chỉ 1 lần lọc Bar Type/Shape/Hook/3D view ở đầu.
4. **Tắt cảnh báo tự động** bằng `IFailuresPreprocessor` để không có hộp thoại nào chặn giữa batch.
5. **Không bật "unobscured" ở các 3D view khác**: thép mới chỉ hiển thị rõ ở view đang mở.
6. **Một dầm lỗi không kéo đổ cả batch**: lỗi được bắt riêng từng dầm, phần tạo dở bị xóa, các dầm còn lại vẫn tiếp tục.
7. **Không có updater / external event / WPF / data binding**: lúc Revit chạy add-in gần như không tiêu tốn tài nguyên; DLL chỉ ~77 KB.

Mẹo khi mô hình rất lớn: chia thành từng nhóm dầm (theo tầng/khu vực) để chạy; mỗi lần chạy vẫn chỉ 1 transaction.

## 6. Giới hạn hiện tại

- Chỉ dầm thẳng dạng `FamilyInstance` thuộc Structural Framing (bỏ qua dầm cong, dầm in-place, dầm thép — có cảnh báo).
- Tiết diện chữ nhật theo bao ngoài (dầm L/T sẽ lấy hình chữ nhật bao; chưa tách sườn/cánh).
- Thép đai 2 nhánh (1 vòng kín); chưa tạo nhánh đai phụ/giằng giữa cho các thanh dọc trung gian (10.3.4.1) — cần bổ sung thủ công khi lớp có nhiều thanh.
- Thanh dọc được kéo vào cột và bẻ móc trong cột khi nhận diện được cột **thẳng đứng dạng FamilyInstance** tại đầu dầm; cột nghiêng, cột in-place, vách/tường hoặc nút khung không có FamilyInstance cột sẽ không được nhận diện (thanh giữ neo trong dầm + cảnh báo). Tiết diện cột chỉ lấy theo hình chữ nhật bao ngoài của solid lớn nhất.
- Khung thép cột chỉ là **sơ bộ** (4 thanh góc + 1 vòng đai kín): chưa tính toán tải trọng, chưa bố trí thép theo chu vi, chưa có đai phụ/giằng, chưa bẻ móc neo chân/đỉnh cột, chưa xử lý cột lệch tâm hoặc cột có tiết diện thay đổi; không thay thế thiết kế cốt thép cột.
- Nếu dầm rộng hơn cột hoặc bố trí thép dọc vượt quá bề rộng cột, add-in chỉ cảnh báo chứ chưa tự dồn/gập thanh vào cột.
- Chiều dài neo vào cột chỉ kiểm tra theo mức tối thiểu 10.3.5.5 (15d và 200 mm, có kể móc 90°); chưa tính `l0,an` đầy đủ theo cấp bê tông/cốt thép và chưa kiểm tra 10.4.11 bằng tính toán.
- Nối dầm thẳng hàng chỉ áp dụng cho dầm thẳng cùng tim/cao độ/tiết diện và khe hở ≤ 300 mm; không nối qua dầm gãy khúc, dầm khác tiết diện hoặc dầm có lớp bảo vệ chênh > 10 mm.
- Chưa nối chồng thanh (10.3.6), chưa bẻ góc 45° cho thanh gia cường, chưa tính chiều dài neo đầy đủ theo 10.3.5 (chỉ dùng mức tối thiểu 15ds/200 mm).
- Chưa kiểm tra hàm lượng thép tối thiểu 0,1% (10.3.3.1) và chưa tính toán nội lực; add-in dựng hình theo thông số người dùng + kiểm tra các giới hạn cấu tạo ở trên.
- Vùng đai dày mặc định `L/4` chỉ là quy ước kỹ thuật, cần người dùng chỉnh theo biểu đồ lực cắt.
- Không tự load Bar Type/Shape; nếu mô hình thiếu, add-in báo rõ. Thư viện shape có sẵn tại:
  `E:\rvt2025\Libraries\English\US\Structural Rebar Shapes` (thường `M_00` cho thanh thẳng và `M_51` cho đai kín chữ nhật).

## 7. Cấu trúc mã nguồn

| File | Vai trò |
|---|---|
| `App.cs` | `IExternalApplication`: tạo tab + nút ribbon |
| `CmdBeamRebar.cs` | `IExternalCommand`: nhận selection/pick dầm, mở hộp thoại, gọi engine, báo kết quả |
| `OptionsForm.cs` | Hộp thoại WinForms nhập thông số + gắn hình xem trước cập nhật trực tiếp |
| `SectionPreview.cs` | Control vẽ mặt cắt ngang dầm (bê tông, cover, đai, thép dọc 1–3, thép mặt bên, bước đai thực dùng) |
| `Options.cs` | `RebarOptions` (lưu/đọc settings), danh mục Bar Type |
| `BeamGeometry.cs` | Đọc hình học dầm 1 lần → hệ trục cục bộ U/V/W + kích thước B/H/L (dùng chung `FindMainSolid`) |
| `ColumnGeometry.cs` | Đọc hình học cột đứng dạng FamilyInstance → tiết diện B×H, trục ngang, cao độ chân/đỉnh, lớp bảo vệ; dùng cho nhận diện gối neo và khung thép cột sơ bộ |
| `Tcvn5574.cs` | Các giới hạn cấu tạo TCVN 5574:2018 chương 10 (cover, khoảng cách, bước đai, đường kính đai, neo) |
| `RebarLayout.cs` | Tính vị trí đai chia vùng (dùng chung cho engine và hình xem trước) |
| `RebarEngine.cs` | Tạo thép: gom run dầm thẳng hàng, dò cột tại gối, lớp dọc 1–3 có bẻ neo/neo vào cột, đai chia vùng, thép mặt bên, khung thép cột sơ bộ, layout set, transaction, xử lý lỗi, dọn thép cũ |
| `install.ps1` / `uninstall.ps1` | Build + copy/gỡ vào thư mục Addins của Revit 2025 |

## 8. Hướng phát triển tiếp

- Nhánh đai phụ / giằng (crosstie) cho lớp có nhiều thanh (10.3.4.1).
- Thêm thép cột bài bản (đai phụ, neo chân/đỉnh, thép theo chu vi) và tùy chọn thiết kế cột khi người dùng cần.
- Móc 135°/bẻ góc cho thanh gia cường lớp 2/3; dồn/gập thanh dọc dầm khi dầm rộng hơn cột.
- Tính chiều dài neo đầy đủ theo 10.3.5 (Rbond, α1, α2…) và nối chồng theo 10.3.6.
- Tách dầm nhiều nhịp theo gối, kiểm tra hàm lượng thép tối thiểu 10.3.3.1.
- Tự nhận diện nhịp/gối theo cột để đặt chiều dài vùng đai dày và điểm cắt thép lớp 2/3.
- Xuất bảng thống kê thép (Rebar Schedule).
