# Schneider Modicon qua Modbus

**Đã kiểm thử mô phỏng**. Profile mỏng trong [DBI.Drivers.Modbus.Profiles](modbus.profiles.md) dùng lại master, phụ thuộc Modbus, Core và các runtime tương ứng. [Nguồn theo CPU](../protocol-sources.md#schneider-electric).

## Chạy thử

`dotnet run --project samples/SchneiderLoopback -c Release` tạo server loopback, đọc cùng dữ liệu theo hai cách ghi địa chỉ. Dùng namespace `DBI.Drivers.Modbus.Profiles`, `DBI.Drivers.Core`, cổng động của peer và token hủy của ứng dụng.

```csharp
var profile = new SchneiderModbusProfile(SchneiderCpu.Tm221Ce24R);
await using var client = new ModbusTcpClient(new("127.0.0.1", port), 255, profile);
await client.ConnectAsync(ct);
var pair = new PlcTagRequest("counter", "%MW0", PlcDataType.UInt32);
var write = await client.WriteAsync(pair, 0x12345678u, ct);
if (write.IsSuccess)
{
    var result = await client.ReadManyAsync([pair, new("first", "40001", PlcDataType.UInt16)], ct);
    Console.WriteLine(result.Results[1].GetValueOrThrow());
}
```

| CPU | Bit | Word |
|---|---|---|
| TM221CE24R | %M0..1023. Đặt `m221BeforeV13: true` nếu phiên bản phần mềm trước 1.3, trần 511 | %MW0..7999, mặc định `WordOrder.LowFirst` |
| TM241CE24R, TM251MESE, TM262L01MESE8T | Không ánh xạ %M. %I/%Q cần bảng I/O của cấu hình cụ thể, chưa mở | %MW0..59999, chỉ đọc chẩn đoán 60000..60199 khi controller có ánh xạ. Cần truyền thứ tự word |

- Địa chỉ IEC bắt đầu tại 0. Tham chiếu Modicon 5 hoặc 6 chữ số có chữ số đầu chỉ bảng, phần sau bắt đầu tại 1. `40001`, `400001` và `%MW0` cùng dùng offset 0 FC03. `00001` và `%M0` cùng dùng offset 0 FC01 trên M221. Không nhận số PDU trần, địa chỉ bit trong word, %MD, %IWM/%QWM hoặc bảng relocation. Cấm chuyển tiếp qua biên vùng.
- Dùng server Modbus TCP tích hợp với Unit ID 255, xác nhận chức năng đã bật theo cấu hình hiện trường. Unit 1..247 có thể đi vào bảng riêng trên TCP nên profile từ chối. Serial RTU/ASCII dùng `ModbusSerialClient` và station unicast thực, stream mới mỗi phiên.
- FC03/06/16 cho word, FC01/05/15 cho %M M221. Trần M221 bảo thủ 128 bit, 125 word đọc, 123 word ghi. Kiểu dữ liệu, batch, token hủy và thời hạn theo adapter. Không giả định nhiều word nhất quán theo chu kỳ quét. Nếu `Outcome` là `Unknown` hãy đối soát. Lỗi Modbus giữ mã gốc như 02h.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Schneider`. Cần FAT theo firmware, phân bổ bộ nhớ, quyền ghi và word order của từng ứng dụng.
