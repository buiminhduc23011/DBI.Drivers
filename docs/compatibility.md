# Tương thích nhị phân

Mốc gốc `22c7bcaa27f979c445a34241776026c06589a790`. Cả bốn project SDK-style dùng net8.0, nullable và implicit usings, NuGet MIT kèm README và snupkg. Không có strong name. Bản build Release gốc không phát sinh cảnh báo hoặc lỗi.

| Assembly | AssemblyVersion | Package trực tiếp | DLL dự án cần thêm |
| --- | --- | --- | --- |
| DBI.Drivers.Modbus | 1.1.1.0 | System.IO.Ports 9.0.8 | — |
| DBI.Drivers.Delta.PLC | 1.1.2.0 | System.IO.Ports 9.0.8 | DBI.Drivers.Modbus |
| DBI.Drivers.Omron | 1.0.0.0 | — | — |
| DBI.Drivers.Siemens | 1.0.0.0 | Sharp7 1.1.84 | — |

`System.IO.Ports` kéo theo runtime.native và tài sản native theo RID. Để NuGet chọn runtime khi dùng serial. Sharp7 1.1.84 dùng netstandard2.0. Bốn thư viện này không yêu cầu Core. Giữ nguyên API đồng bộ, giao diện, exception và giá trị mặc định.

[Danh sách gốc](api/) được tạo từ Release bằng reflection trước khi sửa code. `tests/DBI.Drivers.Tests/Compatibility` so sánh định danh, tham chiếu assembly, lớp cơ sở, interface, thành viên public/protected, overload, accessor, enum và hằng, tham số và default. Các test hành vi kiểm tra kiểu ngoại lệ và kết quả cụ thể. Không tạo lại mốc từ DLL mới khi test thất bại. Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~LegacyTests`.

`samples/LegacyConsumer` biên dịch với DLL gốc trong thư mục tạm, sau đó chạy cùng binary với DLL mới. Tệp nhị phân nền nằm ngoài Git. Mặc định script đồng bộ chỉ xử lý tên DLL đã có ở đích, nhận danh sách thư mục tường minh, kiểm SHA-256 và hỗ trợ `-Check`.
