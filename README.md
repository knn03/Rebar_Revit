# Rebar_Revit

Bộ add-in Revit tự phát triển cho công tác bố trí cốt thép (rebar), ưu tiên **nhẹ – nhanh – hạn chế lag** khi số lượng thép lớn.

## Cấu trúc repo

| Thư mục | Mô tả |
|---|---|
| `BeamRebarBasic/` | Add-in thép dầm cơ bản (Revit 2025 / .NET 10): thép dọc lớp trên + lớp dưới + thép đai |

Xem chi tiết từng add-in trong README riêng:

- [`BeamRebarBasic/README.md`](BeamRebarBasic/README.md)

## Build & cài đặt nhanh (BeamRebarBasic)

```powershell
cd BeamRebarBasic
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Yêu cầu: .NET SDK có hỗ trợ `net10.0-windows` (máy đang dùng Revit 2025.5 với runtime .NET 10) và Revit API DLL trong thư mục cài Revit (truyền `-RevitDir` nếu khác `E:\revit2025\Revit 2025`).

## Quy ước đóng góp

- Không commit file build (`bin/`, `obj/`, `*.dll`), mô hình Revit (`*.rvt`, `*.rfa`) hay cấu hình cá nhân.
- Mỗi tính năng làm trên branch riêng, commit message mô tả rõ thay đổi, rồi mở Pull Request để review trước khi merge vào `main`.
- Mỗi add-in nên có README nêu rõ: cách cài, cách dùng, thiết kế hiệu năng và giới hạn.
