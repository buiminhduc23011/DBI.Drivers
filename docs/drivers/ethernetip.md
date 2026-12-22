# DBI.Drivers.EtherNetIP

**Đã kiểm thử mô phỏng**, .NET 8, chỉ cần DLL này và Core. UCMM Explicit Messaging qua TCP. Không có implicit I/O, Class 3, motion, safety, CIP Security, broadcast hay tự dò mạng. Chưa kiểm tra phần cứng, chưa có bằng chứng về quyền phân phối sản phẩm dùng công nghệ ODVA hoặc chứng nhận conformance. Kiểm tra [điều kiện và nguồn](../protocol-sources.md) trước khi đưa ra ngoài môi trường thử. Không đi kèm SDK hoặc tài liệu thuê bao.

## Đọc thử

`dotnet run --project samples/EtherNetIpLoopback -c Release` tạo peer kiểm tra từng byte trên loopback, cấp handle và trả thuộc tính Identity giả. Port của peer là cổng động. Port TCP chuẩn của giao thức là 44818.

```csharp
await using var client = new EtherNetIpClient(new(new("127.0.0.1", port)));
await client.ConnectAsync(ct);
var response = await client.GetAttributeAsync(1, 1, 1, ct);
if (response.IsSuccess)
    Console.WriteLine(BinaryPrimitives.ReadUInt16LittleEndian(response.Data.Span));
await client.DisconnectAsync(ct);
```

- `BackplaneSlot = null` chọn direct. Với cầu 1756-ENBT, chỉ hỗ trợ một hop qua port 1, slot 0..16 do caller kiểm tra theo chassis. Slot 0 vẫn có route. Bọc bằng Unconnected Send 52h class 6 instance 1, timeout tick 0Ah/0Ch. Đệm 00 nếu lẻ. Dữ liệu không bao gồm byte đệm. Hạn phía ứng dụng là ConnectTimeout và TransactionTimeout.
- RegisterSession 65h version 1, SendRRData 6Fh với CPF 2 item (null và B2h), UnRegisterSession 66h không đợi trả lời. Kiểm tra context, session, chiều dài, service và status. Trần thư viện `MaxCipBytes` từ 64 đến 500 byte, giảm thêm 14 byte và căn chẵn cho request qua slot. Không suy ra dung lượng PLC từ trần này.
- `CipPath.Logical(classId, instance, attribute)` và `CipPath.Symbol("Parts").Element(2).Member("Count")` tạo EPATH. `ExecuteAsync(new CipRequest(service, path, data), ct)` cho dịch vụ tường minh. Ví dụ test `Backplane_slot_zero_is_explicit_including_an_odd_payload_pad` dùng 10h với peer giả để kiểm tra đường ghi và lỗi route. Không áp dụng ghi cho đối tượng thật khi chưa xác nhận quyền ghi. `GetAttributeAsync` cho phép retry đọc theo [Core](core.md). Raw không tự retry, không có batch ngầm.
- Kiểm tra `GeneralStatus`, `AdditionalStatus`, `RouteError`, `Data` theo service. Với service 52h trùng mã router, xem thêm status khi phân biệt lỗi đích. Lỗi encapsulation nằm ở `PlcException.Error.NativeCode`, ví dụ 64h mất session. Nếu `WriteMayHaveExecuted` sau gián đoạn, cần đối soát. Khi response lỗi hợp lệ, kiểm tra ý nghĩa theo từng service trước khi quyết định.
- Một yêu cầu tại mỗi thời điểm. Phiên được thương lượng lại khi retry đọc. Hủy giữa frame hoặc mất đồng bộ đóng socket. Đóng bình thường gửi UnRegisterSession một lần. Test `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~EtherNetIpTests`.
