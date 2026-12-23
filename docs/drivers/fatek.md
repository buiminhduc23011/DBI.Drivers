# FATEK FBs-20MC

Đã kiểm thử mô phỏng với giao thức FATEK chuẩn trên stream serial và TCP cho FBs-CBE ở chế độ server. Chưa xác minh firmware hoặc phần cứng. Không dùng Modbus, UDP, điều khiển RUN/STOP hay lệnh ép I/O.

## Chạy thử

```powershell
dotnet run --project samples/FatekLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Fbs
```

Trong simulator TCP, dùng cổng động `port` của listener. Cổng module thật do người vận hành cấu hình, mặc định 500 theo tài liệu. Cách chọn serial là thay `PlcConnectionOptions` bằng `PlcStreamOptions` mở một stream song công mới cho mỗi lần nối. Client sở hữu và đóng stream. Xác nhận cấu hình FATEK, thông số đường truyền và kiểm tra số trạm ở hai đầu.

```csharp
using DBI.Drivers.Core;
using DBI.Drivers.Fatek;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
await using var client = new FbsClient(new(new PlcConnectionOptions("127.0.0.1", port), 1));
await client.ConnectAsync(ct);
var pair = new PlcTagRequest("pair", "R12", PlcDataType.UInt16, 2);
var ack = await client.WriteAsync(pair, new ushort[] { 0x10A5, 0x7FC4 }, ct);
if (ack.IsSuccess)
{
    var batch = await client.ReadManyAsync([pair, new("dword", "R12", PlcDataType.UInt32),
        new("next", "R14", PlcDataType.UInt16)], ct);
    Console.WriteLine(batch.Results[1].GetValueOrThrow());
}
```

## Vùng và kiểu

Địa chỉ thập phân. Cho phép số 0 đầu tới độ rộng giao thức. Số trạm 1..254 mã hóa hex 01..FE, không broadcast. Giới hạn dưới đây chủ ý loại thanh ghi hệ thống và các thao tác cần xác nhận riêng.

| Vùng | Khoảng | Đơn vị và quyền |
|---|---|---|
| X, Y | X0..11, Y0..7 mặc định. Khai báo tổng số điểm đã lắp qua InputCount, OutputCount tới 256 | Bool, X chỉ đọc, Y đọc ghi |
| M, S | M0..1911, S0..999 | Bool đọc ghi |
| WX, WY, WM, WS | Theo vùng X/Y/M/S, căn 8 điểm, bước 16, không vượt cuối dải | Cả word, quyền tương ứng, không tự đọc sửa ghi |
| T, C | 0..255 | Bool trạng thái chỉ đọc |
| RT, RC | RT0..255, RC0..199 | Chỉ đọc Int16 hoặc UInt16 thô, không quy đổi thời gian, không áp dụng counter 32 bit |
| R, D | R0..3839, D0..3999 | Word đọc ghi |
| R | R5000..8071 | Chỉ đọc vì có thể cấu hình ROR |

Một word truyền dạng 4 chữ số hex, giữ thứ tự word thấp trước, ví dụ R13:R12. Int/UInt 16, 32 và Float32 theo bố cục PLC. 64 bit và Float64 là quy ước ghép word của ứng dụng. Bytes và String phải chỉ định thứ tự byte, kích thước chẵn. Không suy ra encoding của chương trình PLC.

Lệnh 44/45 tới 256 bit (00 là 256), 46/47 tới 64 word. Batch chỉ gộp các khoảng tiếp giáp hoặc chồng nhau cùng kiểu truy cập. Tách đọc theo trần, từ chối ghi quá dài. Không đảm bảo nguyên tử. `ReadRetries` mặc định tắt. Hủy hoặc timeout sau khi gửi ghi có thể trả Unknown. Đọc lại để đối soát, không tự phát lại.

## Lỗi và FAT

Kiểm tra STX/ETX, command, station, LRC cộng cả STX modulo 256, độ dài và dữ liệu. Trạng thái 2, 4, 5, 6, 7, 9, A là lỗi thiết bị, giữ mã số trong NativeCode. Mã A là địa chỉ sai. Ví dụ 47 trong manual ghi FF cho phản hồi thành công, phép tính cho `02h + "01470"` là FE. Test giữ cả hai vector, từ chối FF. Xem [căn cứ](../protocol-sources.md#fatek-fbs).

Phụ thuộc .NET 8 và Core. FAT phải đối chiếu LRC lệnh 47, trạm, model module, vùng I/O mở rộng, ROR, timer, thứ tự word và các dữ liệu bị chương trình PLC ghi lại sau mỗi scan.
