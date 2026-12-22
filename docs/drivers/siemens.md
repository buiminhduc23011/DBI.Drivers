# DBI.Drivers.Siemens

Thư viện đồng bộ hiện hữu, .NET 8, Sharp7 1.1.84. **Đã kiểm thử mô phỏng** bằng peer ISO-on-TCP trên loopback và DB trong bộ nhớ. Chưa nghiệm thu với CPU Siemens. Không thêm Core hay thay tham số kết nối.

## Thử cục bộ

`dotnet run --project samples/SiemensBlocks -c Release` ghi và giải mã REAL 12.5 cùng WORD 42 trong DB giả. `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Siemens` kiểm tra cả Sharp7 mở kết nối với peer trên cổng động. Chỉ test thay cổng của Sharp7 bằng cách gắn session vào trường nội bộ của wrapper.

```csharp
var tag = new PlcTag { Address = "VD100", DataType = "Real" };
var block = SiemensS7Client.BuildReadBlocks([tag]).Single();
var data = PlcTypeConverter.SingleToBytes(12.5f);
var value = SiemensS7ValueCodec.ParseValueFromBuffer(data, 0, 0, tag.DataType, 0, block.AreaType);
```

## Giới hạn API gốc

- `SiemensS7Client(PlcConfig)` dùng port 102. `UseTsapConnection=true` truyền hai TSAP hex 16 bit vào SetConnectionParams. Khi false, dùng ConnectTo với BASIC, rack, slot. Xác minh thông số theo CPU và module, không coi TSAP mặc định là thông số chung. Kiểm tra quyền truy cập từ xa với quản trị PLC. Với DB truy cập địa chỉ tuyệt đối trên S7-1200/1500 cần xem cấu hình PUT/GET và thuộc tính optimized block. Thư viện không sửa PLC.
- S7-200 SMART dùng `VB100`, `VW100`, `VD100`, `V100.7` tương ứng DB1.DBB, DBW, DBD, DBX. DB khác ghi rõ số DB. Địa chỉ I, Q, M tính theo byte và bit 0..7. Đọc/ghi bằng `ReadValue(tag)`, `WriteValue(tag, value)`. Ghi Bool qua lệnh bit. Byte order big endian, dùng Real cho float 32 bit, LReal cho double. Chuỗi S7 có hai byte độ dài, API cũ dùng ASCII và cắt theo độ dài tối đa. Kiểm tra giới hạn đầu vào trước khi ghi.
- `C7` hoặc `T12` trả word thô, không tự diễn giải BCD/thời gian. Nhánh rack/slot thử đọc trực tiếp SMART trước, có thể fallback native khi CPU từ chối. Test bắt được trường hợp phản hồi thành công thiếu dữ liệu. Nay kiểm tra độ dài TPKT, data và item ở từng PDU, đóng session sai khung trước khi đọc tiếp. Kiểm tra này dùng buffer nội bộ Sharp7 1.1.84 như đường C/T, cần test lại khi thay SDK.
- `BuildReadBlocks` giữ heuristic cũ ghép khi khoảng cách ≤ 32 byte và span sau ghép ≤ 120 byte. Tag đơn có thể lớn hơn, C/T tính theo số phần tử. Chỉ truyền tag thuộc cùng vùng đã được phép đọc cả khoảng trống, hoặc gọi riêng từng vùng. `ReadBlock` chia theo PDU thương lượng. Không dựa vào ghi nhiều PDU để bảo đảm nguyên tử, giới hạn payload trong một PDU trước khi gọi.
- Lỗi `SiemensS7Exception` có Code và IsTransportError. API đồng bộ không có CancellationToken hay trạng thái Unknown. Dừng polling ở ranh giới cuộc gọi, không tự retry ghi khi không nhận được xác nhận. Đối soát trước, giải phóng bằng Dispose.

Xem [nguồn](../protocol-sources.md) và [FAT](../driver-roadmap.md).
