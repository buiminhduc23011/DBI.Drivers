# DBI.Drivers.Siemens

Thư viện S7 đồng bộ trên .NET 8, phụ thuộc Sharp7 1.1.84. Đã kiểm thử mô phỏng với peer ISO-on-TCP và DB trong bộ nhớ. Chưa xác nhận phần cứng hay quyền truy cập trên CPU đích.

## Chạy thử

Chạy `dotnet run --project samples/SiemensBlocks -c Release` để gom tag và giải mã dữ liệu giả. Không mở kết nối.

```csharp
using DBI.Drivers.Siemens;

var tag = new PlcTag { Address = "VD100", DataType = "Real" };
var block = SiemensS7Client.BuildReadBlocks([tag]).Single();
var bytes = PlcTypeConverter.SingleToBytes(12.5f);
Console.WriteLine(SiemensS7ValueCodec.ParseValueFromBuffer(bytes, 0, 0, tag.DataType, 0, block.AreaType));
```

## Cấu hình và giới hạn

- `UseTsapConnection` chọn TSAP local/remote hex thay cho rack và slot. Đối chiếu module và cấu hình thiết bị. Không thay thiết lập PUT/GET hay DB từ driver.
- S7-200/SMART có V-memory ánh xạ DB1, ví dụ V100.0, VB100, VW100, VD100. Timer/counter SMART trả word thô. Với DB tuyệt đối dùng DB1.DBX0.0, DB1.DBB0, DB1.DBW0 hoặc DB1.DBD0. Byte cao trước.
- Kiểm tra cả khoảng trống khi gom tag. ReadBlock có thể chia theo PDU, không đảm bảo nguyên tử. API ReadValue, WriteValue đồng bộ không nhận CancellationToken. Kiểm tra SiemensS7Exception.Code và IsTransportError, đối soát ghi mất xác nhận. Chạy lại test Sharp7 khi đổi phiên bản vì kiểm tra khung dùng buffer nội bộ.

[Hướng dẫn và giới hạn từng model](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/drivers/siemens.md) · [Tương thích DLL](https://github.com/buiminhduc23011/DBI.Drivers/blob/main/docs/compatibility.md) · MIT
