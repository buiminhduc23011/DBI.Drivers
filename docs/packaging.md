# Đóng gói và kiểm tra bản Release

Các lệnh dùng PowerShell ở gốc checkout Git. Cần SDK .NET đọc được `.slnx`, runtime .NET 8 và nguồn [nuget.org](https://api.nuget.org/v3/index.json). SDK đã dùng để kiểm chứng là 11.0.101. Bộ thư viện hướng tới `net8.0`, ứng dụng đích cung cấp runtime .NET. [Lệnh build và test mặc định](../README.md) chạy độc lập với bước đóng gói.

## Tạo bộ DLL

```powershell
git status --short
./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64
./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64 -Check
./scripts/test-dll-consumer.ps1
```

[Script đóng gói](../scripts/package-drivers.ps1) tự restore theo runtime identifier (RID), build Release và gọi `dotnet pack`. Nếu bỏ `-RuntimeIdentifier`, script chọn RID của SDK. Chọn RID theo **tiến trình ứng dụng đích**, ví dụ `win-x86` cho ứng dụng Windows 32 bit. Dùng cùng RID để kiểm lại. Tạo được thư mục cho một RID chỉ xác nhận lựa chọn file. Còn phải thử hệ điều hành, SDK và thiết bị đích.

- `artifacts/drivers/<module>/` chứa DLL chính, các DLL tham chiếu, file native theo RID nếu cần, `LICENSE.txt`, thư mục `licenses/` và `manifest.json`. Ví dụ `artifacts/drivers/FactoryIO/DBI.Drivers.FactoryIO.dll` đi cùng `DBI.Drivers.Core.dll`.
- `artifacts/packages/` chứa 23 nupkg và 4 snupkg của các thư viện gốc. Nupkg khai báo dependency NuGet và chứa riêng DLL của project. Script kiểm tên, phiên bản, commit, giấy phép, dependency, danh sách file, DLL và symbol so với bản build. Không publish. Phiên bản thư viện cũ được giữ để thử tương thích. Khi thử NuGet cục bộ, dùng cache riêng để tránh lấy nhầm bản trùng tên và phiên bản.
- Bộ file mới được kiểm ở thư mục tạm, bộ trước được giữ dưới `artifacts/previous-drivers-<id>/` và `artifacts/previous-packages-<id>/` khi thay. Không lưu tài liệu hay file ứng dụng vào thư mục đầu ra. Các thư mục sinh ra được Git bỏ qua.
- `-Check` restore và build lại, kiểm bộ hiện có theo source, commit, trạng thái Git, SDK, RID, manifest và hash. Tham số này không tạo lại bộ phân phối. Dùng `-Test` để kiểm như `-Check` và chạy thêm các trường hợp lỗi, bao gồm thiếu hoặc sai DLL, license, SDK FOCAS lẫn vào gói và dependency xung đột trên bản sao tạm.
- `manifest.json` ghi trường `commit` và `workingTreeDirty` tại lúc bắt đầu. Nếu có thay đổi chưa commit thì SHA của commit chưa đại diện đầy đủ cho bản build. `libraries` cho biết phiên bản các thư viện cung cấp file runtime, URL, license và hash do NuGet ghi nhận. `files` liệt kê đường dẫn, chủ sở hữu, nguồn, kích thước, phiên bản assembly khi có và SHA-256 từng file ngoài manifest. Hash giúp đối chiếu với bản build tin cậy, không thay thế chữ ký nhà phát hành.

## Chọn phụ thuộc

Trong bảng, tên DLL dự án bỏ tiền tố `DBI.Drivers.` và phần mở rộng `.dll`. Mỗi hàng cần DLL chính của module đã chọn và các DLL bổ sung cùng hàng. Cột cuối nêu package chính hoặc điều kiện ngoài. Danh sách đầy đủ theo RID nằm trong manifest.

| Thư mục module | DLL dự án bổ sung | Package hoặc yêu cầu khác |
| --- | --- | --- |
| Core, Omron | — | — |
| Modbus | — | System.IO.Ports 9.0.8 |
| Delta.PLC | Modbus | System.IO.Ports 9.0.8 |
| Siemens | — | Sharp7 1.1.84 |
| McProtocol, FactoryIO, EtherNetIP, LS, Panasonic, Fatek, Bacnet | Core | — |
| Mitsubishi, Keyence | Core, McProtocol | — |
| Omron.Fins | Core, Omron | — |
| Modbus.Server | Modbus | System.IO.Ports 9.0.8 |
| Modbus.Profiles | Core, Modbus | System.IO.Ports 9.0.8 |
| FactoryIO.Modbus | Core, Modbus, Modbus.Profiles, Modbus.Server | System.IO.Ports 9.0.8 |
| AllenBradley | Core, EtherNetIP | Xem [phạm vi CIP](drivers/ethernetip.md) |
| Beckhoff | Core | Beckhoff.TwinCAT.Ads 8.0.123 và phụ thuộc. Cấu hình router ADS riêng |
| OpcUa | Core | OPCFoundation.NetStandard.Opc.Ua.Client 1.5.378.210 và phụ thuộc |
| Mqtt | Core | MQTTnet 5.2.0.1603 |
| Fanuc | Core | Phía tích hợp cấp SDK FOCAS2 Windows đúng x86/x64 cho CNC thật. Gói không chứa SDK |

Dùng các file của cùng một lần build và giữ thông báo giấy phép cùng bộ DLL. Phân biệt `runtime` được NuGet chọn cho RID với reference assembly dùng lúc biên dịch. Ví dụ Linux x64 cần `libSystem.IO.Ports.Native.so` ở các bộ sử dụng Ports. Trường hợp chọn nhiều module, chỉ dùng chung file trùng tên khi cùng phiên bản và SHA-256. Beckhoff và OPC UA dùng các phiên bản Microsoft.Extensions khác nhau. Khi dùng DLL trực tiếp, tách riêng bộ và ngữ cảnh tải hoặc tiến trình nếu có xung đột. Kiểm tra lại cây NuGet khi dùng PackageReference.

```powershell
dotnet list DBI.Drivers.slnx package --include-transitive --no-restore
dotnet list DBI.Drivers.slnx package --vulnerable --include-transitive --no-restore
```

[Phiên bản và nguồn](protocol-sources.md) nêu các thư viện được đối chiếu. SDK phục vụ mô phỏng và các thư viện test không nằm trong danh sách phân phối, trừ thành phần là dependency thực của client. Kiểm tra điều kiện áp dụng cho sản phẩm dùng EtherNet/IP trước khi phân phối. Chưa có chứng nhận thiết bị hoặc quyền sử dụng nhãn hiệu từ việc chạy test.

## Kiểm tra ứng dụng tiêu thụ

```powershell
./scripts/test-legacy-consumer.ps1
./scripts/test-dll-consumer.ps1
./scripts/test-sync.ps1
```

1. [LegacyConsumer](../samples/LegacyConsumer) cần checkout có commit `22c7bca`. Script biên dịch với bốn DLL gốc, chạy lại chính binary đó sau khi thay bằng bốn DLL Release và kiểm tra SHA-256. Xem [chuyển đổi API](compatibility.md).
2. [DllConsumer](../samples/DllConsumer/DllConsumer.csproj) cần bộ DLL cho máy kiểm thử. Project dùng `HintPath` từ `artifacts/drivers/`, không dùng ProjectReference hay PackageReference. Script kiểm hash từng DLL dùng cho ví dụ. Ứng dụng chạy luồng Factory I/O và FX5U trên loopback rồi tải từng bộ managed trong ngữ cảnh riêng để kiểm tra tham chiếu. Phép thử này không gọi native SDK hoặc COM.
3. [test-sync.ps1](../scripts/test-sync.ps1) tự tạo thư mục thử bên trong `artifacts/`. Một số thông báo lỗi là dự kiến khi thử DLL cũ và thiếu dependency. Kiểm tra exit code và dòng cuối `Sync command-line checks passed on isolated test directories.`. Thử rollback khi file bị khóa chỉ áp dụng Windows.
4. Tùy chọn trên Windows có MSVC x86/x64 và Windows SDK, chạy `./scripts/test-focas-abi.ps1` để biên dịch hai DLL giả từ mã C của bộ test. Bước này kiểm ABI và vòng đời handle, không tìm kiếm hay nạp SDK hãng.

## Quy tắc của script đồng bộ

[sync-driver-libs.ps1](../sync-driver-libs.ps1) nhận `-Destination` là danh sách thư mục đã tồn tại, tính đường dẫn tương đối từ nơi gọi. Chỉ xét DLL DBI có sẵn ngay trong mỗi thư mục. Script tự build bản Release theo `-RuntimeIdentifier` hoặc RID của SDK. Không quét tìm dự án, không tự thêm DLL hay cập nhật package bên thứ ba.

- `-Check` báo thiếu file, xung đột, DLL cũ hoặc sai hash mà không sửa thư mục đích. Các đầu ra restore/build của checkout vẫn được cập nhật.
- Khi bỏ `-Check`, toàn bộ đích phải qua kiểm tra trước khi thay DLL DBI đầu tiên. Script chuẩn bị file tạm, kiểm lại hash cũ trước khi thay, xác minh sau thay và cố khôi phục những file đã thay nếu có lỗi. Nếu không thể khôi phục, lỗi nêu vị trí bản sao dự phòng. Không cam kết thay nguyên tử trên nhiều thư mục.
- Bốn DLL cũ chấp nhận ứng dụng cung cấp Ports và Sharp7 qua NuGet như trước. Delta.PLC vẫn cần DLL Modbus. Với module mới, phải có đủ phụ thuộc dự án và file runtime đúng hash ở đích. Thư mục chứa đồng thời module cũ và mới phải đáp ứng yêu cầu của cả hai.
- Việc cài lần đầu, bổ sung giấy phép, chọn phiên bản package và cấu hình ứng dụng do bên tích hợp thực hiện. Để thử lại hành vi đồng bộ trong checkout này, chỉ dùng `test-sync.ps1` với dữ liệu giả.
