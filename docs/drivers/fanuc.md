# FANUC FOCAS2 Ethernet

Đã kiểm thử mô phỏng phần đọc cho 0i-D và 0i-F, loại M (machining) hoặc T (turning) một path. Adapter native dùng Windows x86 hoặc x64, kiểm thử bằng DLL giả tự biên dịch trên cả hai kiến trúc. Chưa xác nhận SDK hãng, CNC thật, firmware hay tùy chọn Ethernet của từng máy. Không có HSSB, nhiều path, chế độ compound, đọc PMC, ghi hay thay đổi tham số. Không dùng trạng thái lấy mẫu cho liên động an toàn.

## Chạy thử

```powershell
dotnet run --project samples/FanucLoopback -c Release
dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Focas
```

Ví dụ trong project sample chỉ tạo SDK giả. Không mở TCP.

```csharp
using DBI.Drivers.Core;
using DBI.Drivers.Fanuc;
using Samples.Fanuc;

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
var ct = deadline.Token;
var settings = new FocasConfiguration("127.0.0.1", 8193, FocasModel.Series0iF, FocasMachine.Machining);
await using var cnc = new FocasClient(settings, () => new SimulatedFocas());
await cnc.ConnectAsync(ct);
var response = await cnc.ReadManyAsync([
    new("run", "status.run", PlcDataType.Int16),
    new("aut", "status.aut", PlcDataType.Int16),
    new("s", "actual.spindle", PlcDataType.Int32),
    new("f", "actual.feed", PlcDataType.Int32)], ct);
foreach (var item in response.Results)
    Console.WriteLine($"{item.Id} {item.Quality} {item.Value} {item.Error?.Message}");
await cnc.DisconnectAsync(ct);
```

## Tag và vòng đời

| Địa chỉ phân biệt hoa thường | Kiểu | Hàm và ý nghĩa |
| --- | --- | --- |
| `status.hdck`, `status.aut`, `status.run`, `status.motion` | Int16 | cnc_statinfo, lần lượt là retrace, chế độ, trạng thái chạy, chuyển động |
| `status.mstb`, `status.emergency`, `status.alarm`, `status.edit` | Int16 | cùng ODBST, mã MSTB, dừng, cảnh báo, chỉnh sửa |
| `actual.spindle` | Int32 | cnc_acts, giá trị S thực của trục chính |
| `actual.feed` | Int32 | cnc_actf, giá trị F thực của các trục điều khiển |

Mỗi tag là một scalar với ByteOrder và WordOrder bằng Device. Mã trạng thái, S và F giữ nguyên giá trị có dấu theo SDK. Đối chiếu đơn vị, chế độ, cấu hình trục và mã edit trên màn hình CNC. Trường tmmode của chế độ compound nằm ngoài profile. Không suy diễn giá trị khi lỗi. `WriteAsync` luôn trả NotSent / Unsupported, không gọi SDK.

- Connect cấp handle, trạng thái Open, sau đó đọc cnc_sysinfo (ODBSYS). Chỉ chuyển Communicating nếu họ máy, model, M/T và số trục phù hợp. Đọc qua `ReadAsync<short>`, `ReadAsync<int>` hoặc batch đến 1024 tag. Mỗi batch đọc tối đa 3 nhóm khi tắt retry, duy trì thứ tự và tag lặp. Từng nhóm có giờ UTC của client. Các nhóm không đồng thời hoặc nguyên tử.
- Factory tạo SDK riêng cho từng phiên. Cấp, đọc, thu hồi handle và dispose SDK trên đúng một luồng. Không mở kết nối lúc khởi tạo. Đặt timeout native 1..120 giây vì giá trị 0 có nghĩa chờ vô hạn. Timeout phía .NET bao gồm xếp hàng và các lượt thử của thao tác. Hủy trước admission không đóng phiên đang hoạt động. Sau khi bắt đầu gọi native, hủy hoặc timeout trả lỗi, loại bỏ kết quả đến trễ, dừng nhận việc. Phải chờ SDK trả về mới có thể giải phóng handle. Nếu đóng quá hạn, theo dõi `Cleanup` và `LastCleanupError`. Không thể ngắt cưỡng bức lời gọi DLL bị kẹt.
- `FocasError.Status` giữ mã short có dấu, `NativeCode` chứa 16 bit gốc. Lỗi hàm hợp lệ như 6 chỉ ảnh hưởng nhóm tương ứng. EW_BUSY (-1) có thể thử lại trên cùng handle. EW_SOCKET (-16) hoặc EW_HANDLE (-8) cần cấp lại handle và kiểm tra CNC. EW_PROTOCOL (-17), EW_NODLL (-15) hoặc sai phiên bản (-7) dừng phiên. ReadRetries mặc định 0, tối đa 3, backoff tuyến tính. Theo dõi `Generation` để biết thay đổi phiên. SDK có thể chia sẻ một kết nối TCP giữa nhiều handle cùng IP trong một tiến trình.

## SDK và kiểm tra tại chỗ

Thư viện .NET 8 chỉ tham chiếu DBI.Drivers.Core. Để nối CNC khi đã được phép, cài FOCAS2 từ nguồn FANUC có giấy phép với module Ethernet và thư viện đúng dòng máy, dùng `FocasClient.FromInstalledSdk(settings, fullDllPath)`. Chỉ cấp đường dẫn tuyệt đối tại máy tới DLL đã xác minh trong thư mục tin cậy. Tiến trình x86 dùng Fwlib32.dll, x64 dùng Fwlib64.dll. Kiểm tra đúng kiến trúc của toàn bộ module nạp động theo hướng dẫn của nhà cung cấp. Không kèm SDK, header, công cụ hãng hay quyền sử dụng trong NuGet hoặc artifacts/drivers.

Kiểm tra giao diện native tùy chọn trên Windows x64 có MSVC x86/x64, Windows SDK và .NET bằng `./scripts/test-focas-abi.ps1`. Script biên dịch `tests/FocasInterop/FakeFocas.c` dưới artifacts, chạy fixture với runtime .NET 8 của từng kiến trúc. Không cần cài SDK hãng. Đây là test chữ ký gọi, kích thước trường, thứ tự và cùng luồng. Để nâng mức xác minh cần bản SDK và điều khoản tương ứng, đối chiếu header, series/version, đơn vị S/F, code trạng thái, mất đường truyền, timeout và số handle trên CNC được cấp phép.
