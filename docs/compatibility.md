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

## Chạy lại kiểm tra consumer

Chạy `./scripts/test-legacy-consumer.ps1` bằng PowerShell từ checkout đủ lịch sử. Script dùng git archive cho đúng commit đã nêu trong thư mục thử dưới `artifacts/`, build 4 DLL gốc, build [consumer](../samples/LegacyConsumer) với HintPath và các package cũ. Chạy lần đầu, thay đúng bốn DLL bằng Release mới, kiểm tra SHA-256 của từng DLL và chạy lại cùng binary consumer. Thư mục tạm độc lập mỗi lần chạy. Khi chỉ có source snapshot không chứa commit gốc, vẫn có thể chạy toàn bộ test reflection mặc định.

## Chuyển ứng dụng từng bước

Mỗi hàng ghi tên DLL sau tiền tố `DBI.Drivers.`. Luôn lấy đủ phụ thuộc và runtime đúng RID như bảng trên. DLL tùy chọn cần thêm Core. Có thể giữ nguyên lời gọi đồng bộ nếu chỉ nâng DLL. Không đăng ký hay đồng bộ ứng dụng khác trong các ví dụ.

| Lời gọi cũ | Lựa chọn khi cần thêm tính năng | DLL dự án và ví dụ |
| --- | --- | --- |
| `ModbusTCPMaster.ReadHoldingRegisters(1,10,2)` | `ReadAsync<ushort[]>(new("n","HR10",PlcDataType.UInt16,2),ct)` trên ModbusTcpClient cùng unit. ModbusSerialClient cho RTU và ASCII | Modbus, Modbus.Profiles, Core. [Đọc nhóm](../samples/ModbusProfileLoopback) |
| `DeltaClient.ReadDInt(2)` trên AS | `ReadAsync<int>(new("n","D2",PlcDataType.Int32),ct)` dùng DeltaModbusProfile theo CPU | Modbus, Modbus.Profiles, Core. [Chạy cả hai API](../samples/DeltaLoopback) cần thêm Delta.PLC. Kiểm tra riêng [X/Y và D](drivers/delta.plc.md) |
| `OmronClient.ReadDMInt(10)` | Giữ nguyên FINS/TCP. Nếu chủ động chọn UDP hoặc Host Link dùng `ReadAsync<int>(new("n","DM10",PlcDataType.Int32),ct)` | Omron cho [TCP](../samples/OmronTcpLoopback). Thêm Omron.Fins và Core cho [UDP](../samples/OmronLoopback) hoặc FA |
| `SiemensS7Client.ReadValue(tag)` | Giữ nguyên API, chỉ gom phạm vi đã kiểm tra bằng BuildReadBlocks và ReadBlock | Siemens, Sharp7 1.1.84. [DB giả](../samples/SiemensBlocks) |

`ct` là CancellationToken do ứng dụng quản lý. Client mới phải ConnectAsync trước khi đọc hoặc ghi và DisposeAsync khi kết thúc. Phân biệt kết quả Bad với giá trị số 0. Kiểm tra Unknown trước khi quyết định đối soát. Với API cũ, lỗi phản hồi sau ghi cũng cần đối soát thủ công. Modbus và Delta giữ logic cũ. Omron đã chặn sai route, node và payload TCP. Siemens đã chặn phản hồi S7 thiếu dữ liệu. Đây là các thay đổi xử lý frame lỗi có chủ đích.
