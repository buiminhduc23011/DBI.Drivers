# DBI.Drivers.Delta.PLC

API đồng bộ .NET 8 cho Delta DVP và AS. Tham chiếu DBI.Drivers.Modbus 1.1.1 và System.IO.Ports 9.0.8. Đã kiểm thử mô phỏng qua TCP, ASCII và khung RTU với adapter giả. Chưa FAT.

## Chạy thử

Chạy `dotnet run --project samples/DeltaLoopback -c Release` để so sánh API cũ và profile model. Đoạn sau sử dụng thêm DBI.Drivers.Modbus.Server cho bộ nhớ giả, cổng động và bind loopback.

```csharp
using DBI.Drivers.Delta.PLC;
using DBI.Drivers.Modbus.Server;

await using var server = new ModbusTcpServer(new ModbusStore(65536, 65536, 65536, 65536));
await server.StartAsync();
using var plc = new DeltaClient("127.0.0.1", server.LocalEndpoint!.Port, DeltaConnectionType.TcpAS);
plc.Connect();
plc.WriteDInt(2, 0x12345678);
Console.WriteLine(plc.ReadDInt(2));
```

## Chọn mapping

`TcpAS` dùng bảng AS. `TcpDVP`, `Ascii` và `Rtu` dùng bảng DVP hiện hữu. Với X/Y, tham số là chỉ số tuyến tính, kể cả khi địa chỉ in trên máy là bát phân. Kiểm tra riêng D4096 và vùng đặc biệt. Để chọn DVP-EH, AS228T-A hoặc AHCPU500/510/520/530-EN tường minh, dùng DBI.Drivers.Modbus.Profiles và Core.

AutoReconnect mặc định tắt. Nếu bật, đặt MaxRetry hữu hạn và ReconnectInterval theo mili giây. Không tự phát lại ghi mất xác nhận. API đồng bộ không hỗ trợ CancellationToken. Các đoạn sau dùng bộ nhớ giả của ví dụ trên.

## Các API chính

### Word (D Register)

```csharp
short[] d100 = plc.ReadD(100, 5);        // đọc D100 ~ D104
plc.WriteD(200, new short[] { 123, 456 });
```

### DINT (Double Word)

```csharp
int v = plc.ReadDInt(300);               // đọc D300-D301
plc.WriteDInt(400, 123456);
```

### Float (REAL)

```csharp
float f = plc.ReadFloat(700);            // đọc D700-D701
plc.WriteFloat(710, 3.14159f);
```

### Coil (M, Y, S)

```csharp
bool[] m0 = plc.ReadM(0, 8);             // đọc M0 ~ M7
plc.WriteM(10, new bool[] { true, false, true });

bool[] y0 = plc.ReadY(0, 4);             // đọc Y0 ~ Y3
plc.WriteY(5, new bool[] { true, true });
```

### Input (X)

```csharp
bool[] x0 = plc.ReadX(0, 8);             // đọc X0 ~ X7
```

### Counter (C)

```csharp
short[] c0 = plc.ReadC(0, 5);            // giá trị Counter
bool[] cStatus = plc.ReadCStatus(0, 8);  // trạng thái Counter
```

### Timer (T)

```csharp
short[] t0 = plc.ReadT(0, 3);            // giá trị Timer
bool[] tStatus = plc.ReadTStatus(0, 4);  // trạng thái Timer
```

### BCD

```csharp
int bcd = plc.ReadBCD(1000);             // đọc D1000 dạng BCD
plc.WriteBCD(1010, 1234);                // ghi số 1234
```

---

## Generic API

Có thể đọc/ghi trực tiếp bằng địa chỉ chuỗi:

```csharp
var d100 = plc.Read("D100");             // 1 word
var d200 = (short[])plc.Read("D200", 10);

var dint = (int)plc.Read("DI300");       // DINT
plc.Write("DI400", 123456);

var real = (float)plc.Read("R500");      // REAL
plc.Write("R600", 3.14f);

var m10 = (bool[])plc.Read("M10", 8);    // M10~M17
plc.Write("M20", new bool[] { true, false, true });
```

[Hướng dẫn và giới hạn từng model](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/drivers/delta.plc.md) · [Tương thích DLL](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/compatibility.md) · MIT
