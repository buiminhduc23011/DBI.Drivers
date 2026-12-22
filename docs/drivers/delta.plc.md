# Delta PLC và ánh xạ Modbus

**Đã kiểm thử mô phỏng.** `dotnet run --project samples/DeltaLoopback -c Release` tạo server loopback, kiểm tra AS qua hai API và đọc lại giá trị âm trên AH. Dùng `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Delta`. [Căn cứ](../protocol-sources.md). Chưa xác minh phần cứng, firmware, tham số truyền hoặc quyền theo chương trình.

## Caller hiện tại

Giữ `DBI.Drivers.Delta.PLC.dll`, `DBI.Drivers.Modbus.dll` và System.IO.Ports 9.0.8 đúng runtime. API đồng bộ, có thể gọi theo block, không nhận CancellationToken. Với cổng của server mô phỏng ở trên dùng như sau.

```csharp
using var plc = new DeltaClient("127.0.0.1", port, DeltaConnectionType.TcpAS);
plc.Connect();
plc.WriteDInt(2, 0x12345678);
int value = plc.ReadDInt(2);
bool output = plc.ReadY(16, 1)[0];  // Y1.0
```

`TcpDVP`, `Rtu` và `Ascii` dùng bảng DVP cũ. `TcpAS` dùng bảng AS cũ. Tham số X/Y là index tuyến tính. Trên DVP, `ReadX(8,1)` đọc điểm X10 bát phân. Hàm cũ `Read("X10")` đọc index 10 thập phân, ứng với X12 bát phân. `GetDAddress(4096)` cũ ra 2000h, khác DVP-EH ở 9000h. AS cũ cho T512, C512 hoặc E10 nhưng chặn S1024 và SR512. Luôn kiểm tra cả cuối block theo đúng tài liệu thiết bị. Không áp dụng các giả định cũ cho EH mở rộng hoặc AH. Giữ nguyên hợp đồng cũ để tránh âm thầm chuyển địa chỉ khi nâng DLL.

## Profile mới

Tham chiếu `DBI.Drivers.Modbus.Profiles`, Core, Modbus và runtime Ports. Dùng chung [client TCP, RTU và ASCII](modbus.profiles.md). Chọn model tường minh, không có fallback. Không cần DLL Delta cũ cho profile mới.

```csharp
await using var client = new ModbusTcpClient(new("127.0.0.1", port), 1,
    new DeltaModbusProfile(DeltaModel.AhCpu510En));
await client.ConnectAsync(ct);
var d = new PlcTagRequest("n", "D32000", PlcDataType.Int32);
var write = await client.WriteAsync(d, -42, ct);
var batch = await client.ReadManyAsync([d, new("x", "X1.0", PlcDataType.Bool)], ct);
```

Dùng `ModbusSerialClient(new PlcStreamOptions(openCleanStream), 1, new DeltaModbusProfile(DeltaModel.DvpEh), ModbusSerialMode.Rtu, 9600)` với stream giả hoặc chọn `Ascii`. Baud ví dụ cần khớp thiết lập thực. EH qua TCP chỉ biểu diễn gateway giữ nguyên PDU. Bảng bên dưới ghi offset PDU hệ hex, còn số thiết bị thập phân trừ X/Y của EH.

| Model và giao diện | X/Y | D | Phần khác |
| --- | --- | --- | --- |
| DVP-EH, COM1/COM2 slave | X0..377 DI 0400h, Y0..377 coil 0500h, bát phân | 0..4095 từ 1000h, 4096..9999 từ 9000h | M0..1535 từ 0800h, 1536..4095 từ B000h. S0..1023 từ 0000h. T0..255 từ 0600h, C0..199 từ 0E00h, C200..255 chỉ trạng thái |
| AS228T-A, Ethernet | X/Y 0..63 và .0..15 | 0..29999 | SM0..4095, T/C0..511, HC0..255, E0..9 |
| AHCPU500-EN | X/Y 0..63 và .0..15 | 0..16383 | SM0..2047, T/C0..2047, HC0..63, E0..31 |
| AHCPU510-EN | X/Y 0..127 và .0..15 | 0..32767 | như 500-EN |
| AHCPU520-EN | X/Y 0..255 và .0..15 | 0..32767 | như 500-EN |
| AHCPU530-EN | X/Y 0..511 và .0..15 | 0..32767 | như 500-EN |

- AS/AH dùng DI 6000h cho Xn.b và coil A000h cho Yn.b, offset n×16+b. Xn dùng IR 8000h, Yn dùng HR A000h. D là HR từ 0. M0..8191, SM, S0..2047 lần lượt từ 0000h, 4000h, 5000h. SR0..2047 ở C000h. T/C E000h/F000h, trạng thái HC FC00h, E FE00h. D cao trên AH520/530 nằm ngoài cửa sổ B.1. Địa chỉ logic không bảo đảm có I/O vật lý.
- D nhận các kiểu word, số nhiều word, chuỗi/byte chẵn của Core, byte cao trước và word thấp trước. T/C dùng Bool cho trạng thái, UInt16 cho PV thô. Chưa hỗ trợ PV counter 32 bit. Chính sách driver chỉ đọc X, T, C, HC, SM, SR, E và D/M1000..1999 trên EH. Không quy đổi BCD hay đơn vị thời gian. Y dạng word ghi toàn bộ 16 điểm. Ghi bit dùng lệnh coil, không đọc sửa ghi.
- EH giới hạn 255 bit, 18 word đọc, 16 word ghi mỗi lệnh theo V1.0. AS và AH áp dụng trần Modbus, cần xác nhận thêm theo firmware. Không cho một tag vượt cửa sổ hoặc quyền. Batch tách các cửa sổ và khối vượt giới hạn đọc, không bảo đảm snapshot nguyên tử. Ghi quá dài trả NotSent. Kiểm tra `result.IsGood`, `Error.NativeCode`, `write.Outcome`. Sau timeout hoặc hủy khi đã gửi ghi, Unknown cần đối soát. API cũ trả exception, xem [master](modbus.md).
