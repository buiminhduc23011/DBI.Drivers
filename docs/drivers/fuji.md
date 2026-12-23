# Fuji Electric MICREX-SX SPH

Đã kiểm thử mô phỏng profile Modbus TCP với FB `_C_emods2` của SX-Programmer Expert. Dùng chung DBI.Drivers.Modbus.Profiles vì cấu trúc điện văn là Modbus TCP. Thư viện không chứa hoặc cài khối chức năng của Fuji.

## Chọn thiết bị và bảng dữ liệu

- SPH300 với NP1L-ET1 từ V2037. SPH2000/3000 dùng NP1L-ET1 hoặc Ethernet tích hợp ở CPU có hậu tố E. Căn cứ FEH321b, Expert từ V3.5.3. Chưa xác minh phần cứng, phiên bản FB thực tế hay các thay đổi trong FEH321d.
- Cần chương trình PLC xử lý địa chỉ, gán dữ liệu nhận và gửi phản hồi của FB. `ADD_O` là địa chỉ PDU cần giải mã phía PLC. Tên vùng do ứng dụng đặt, không phải địa chỉ bộ nhớ CPU. Khai báo trạm đúng Unit ID của chương trình và dùng lại `profile.Station`. Không nhầm với số trạm trên bus SX hoặc số cổng.
- Ví dụ trong manual về cách tính cổng Ethernet của FB cho `FujiSphModbusProfile.SlavePort(500, 2)` bằng 502. Đối số thứ hai là PARA[4]. Demo dùng cổng động loopback. Không tự thay đổi cấu hình PLC.

## Chạy thử

```powershell
dotnet run --project samples/FujiLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FujiSph
```

Đoạn mã dùng `port` của server giả, trong ví dụ đầy đủ có thêm một vùng coil.

```csharp
using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var profile = new FujiSphModbusProfile(FujiSphEthernet.Np1LEt1, 7, WordOrder.HighFirst,
    new FujiSphWindow("Speed", ModbusArea.HoldingRegister, 100, 2, Writable: true));
await using var client = new ModbusTcpClient(new("127.0.0.1", port), profile.Station, profile);
await client.ConnectAsync(ct);
var speed = new PlcTagRequest("speed", "Speed[0]", PlcDataType.Float32);
var ack = await client.WriteAsync(speed, 12.5f, ct);
if (ack.IsSuccess)
{
    var read = await client.ReadManyAsync([speed, new("high", "Speed[0]", PlcDataType.UInt16)], ct);
    Console.WriteLine(read.Results[0].GetValueOrThrow());
}
```

- Tối đa 256 vùng không chồng lấn trong từng bảng. Dùng tên bắt đầu bằng chữ ASCII, tiếp theo là chữ, số hoặc dấu gạch dưới, không phân biệt hoa thường. `Speed[0]` là phần tử đầu tiên, offset PDU 100. `Speed[1]` là 101. Mỗi vùng một đơn vị bit hoặc word. Địa chỉ tuyệt đối, chỉ số âm, vượt phạm vi và truy cập chéo vùng bị từ chối trước I/O.
- Bốn bảng CO/DI/HR/IR của Modbus. DI và IR chỉ đọc. Ghi CO/HR phải bật Writable tường minh. FC01–06, FC15/16. Tối đa 2000/1968 bit và 125/123 word đọc/ghi. Batch đọc có thể chia theo trần, giữ riêng từng vùng cả khi tiếp giáp. Không chia ghi hoặc cam kết snapshot nguyên tử.
- Bool trên bảng bit. Kiểu số, mảng, Bytes và String trên bảng word theo [Modbus.Profiles](modbus.profiles.md). Byte cao trước trong mỗi thanh ghi, phải khai báo thứ tự word của chương trình. Ví dụ mô phỏng dùng high first. Chưa có ánh xạ cố định của bộ nhớ %MW hoặc API loader riêng.
- Kiểm tra Transaction ID, Unit ID, độ dài và echo. Lỗi Modbus giữ NativeCode, ví dụ 02 sai địa chỉ. Đây là mã exception trên dây, khác với R_STS/S_STS nội bộ FB. Nếu chương trình PLC không trả lời, ghi có thể ở trạng thái Unknown, cần đối soát sau khi kết nối lại. Không tự ghi lại. Có thể cấu hình retry đọc với backoff.

Phụ thuộc Core, Modbus.Profiles và [Modbus](modbus.md) cùng dependency của DLL này. FAT cần đối chiếu phiên bản module, chương trình FB, địa chỉ theo từng FC, quyền, đầu vào/đầu ra của FB, cổng, word order và cách ứng dụng PLC trả lỗi.
