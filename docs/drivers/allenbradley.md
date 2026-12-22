# DBI.Drivers.AllenBradley

**Đã kiểm thử mô phỏng** cho symbolic tag Logix. Dùng .NET 8, DBI.Drivers.AllenBradley, [EtherNetIP](ethernetip.md) và Core. Không có SDK hãng. Xem [nguồn và điều kiện ODVA](../protocol-sources.md) trước khi dùng cho sản phẩm. Chưa có FAT.

`dotnet run --project samples/LogixLoopback -c Release` đặt và đọc lại CartonSize = 14 trên peer loopback cổng động.

```csharp
await using var plc = new LogixClient(new(new("127.0.0.1", port), LogixController.CompactLogix5069));
await plc.ConnectAsync(ct);
var tag = new PlcTagRequest("size", "CartonSize", PlcDataType.Int32);
var outcome = await plc.WriteAsync(tag, 14, ct);
var value = await plc.ReadAsync<int>(tag, ct);
```

## Chọn đích và tag

- CompactLogix 5069 direct qua Ethernet, hoặc chỉ định route slot 0 nếu đích hỗ trợ. ControlLogix 1756 qua bridge như 1756-ENBT phải chỉ định `BackplaneSlot` của CPU. Không dò hay tự đổi route, không hỗ trợ PLC-5, SLC, Micro800, safety hoặc cấu trúc UDT tùy ý.
- Tên controller scope từ 1 đến 40 ký tự ASCII mỗi thành phần. Ví dụ `TotalCount`, `Batch[300].Weight`, `Table[1,2,3]`. Dùng đủ các chiều. Ứng dụng chịu trách nhiệm về kích thước đã khai báo và quyền external access. Đọc nguyên cụm phần tử từ chỉ số đầu, không tự đổi nghĩa bit. Program scope `Program:P.A[300]` chỉ bật bằng `EnableProgramTags = true` khi đã biết đích hỗ trợ. PM020D tr. 12 mô tả giới hạn với program scope. Bài test dùng quy ước địa chỉ được tài liệu driver khác mô tả, chưa có xác minh theo firmware. Không tự chuyển sang tag global.
- INT/Int16, DINT/Int32, LINT/Int64, REAL/Float32, DWORD/UInt32, SINT thô/Bytes dùng little endian. Count là số phần tử, lớn hơn 1 trả mảng. Bytes luôn trả byte[]. BOOL đơn truyền 00/FF. Từ chối BOOL array đóng gói và ghi bit của word. Không ngầm read-modify-write.
- STRING đơn dùng LEN DINT, DATA 82 byte ASCII trong trường 88 byte. Khai báo `StringHandles` theo tên đầy đủ và template handle đã kiểm tra trên thiết bị. Không tự đoán handle, không dùng template lạ. Count bằng 1, LEN quyết định độ dài. Không cắt chuỗi. Xác minh lại khi thay chương trình PLC.

## Giới hạn và lỗi

- `ReadManyAsync` dùng Multiple Service Packet 0Ah cho các lệnh 4Ch vừa giới hạn hai chiều, tách khi vượt. Mỗi đường dẫn có thông điệp riêng, tránh đọc xuyên khoảng trống. Tag trùng nội dung dùng chung kết quả, mảng trả về độc lập. Tối đa 1.024 tag, 64 KiB mỗi tag, 256 KiB mỗi batch, 256 request đọc kể cả phần tiếp theo. Một packet và các fragment của nó dùng chung thời hạn. Kiểm tra quality cho từng tag. Mã chung nằm ở NativeCode và mã mở rộng ở Message. 1Eh cho lỗi service con, 06h cho phần đọc còn tiếp. Không có trạng thái từng phần tử từ PLC cho một Read Tag mảng lỗi. Khi cần phân biệt, truyền từng chỉ số thành tag riêng trong batch.
- Đọc lớn dùng 52h và byte offset. `WriteAsync` chỉ dùng 4Dh và từ chối khi cần nhiều lệnh. `WriteFragmentedAsync` dùng 53h khi caller chủ động chọn, tối đa 256 fragment và chỉ cho dữ liệu số hoặc SINT thô. Số phần tử giữ nguyên, offset tính theo byte. Kiểm tra `Result.Outcome`, `ConfirmedBytes` và `TotalBytes`. Mất xác nhận hoặc lỗi sau một phần đã ghi trả Unknown. Không phát lại, không rollback. Cần đối soát sau hủy, timeout hay lỗi router.
- Không bảo đảm nguyên tử cho batch hay phân đoạn. Không trả dữ liệu thiếu như Good. Chạy `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~LogixTests` cho các ví dụ theo manual, kết nối lại, timeout, hủy giữa ghi và lỗi riêng từng request.
