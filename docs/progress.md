# Nhật ký kiểm chứng

Mọi số liệu dưới đây của chính solution này. Thứ tự số là đạt / lỗi / bỏ qua. Chưa có kiểm tra phần cứng.

## 22-12-2026 · Đường cơ sở

- Git sạch tại `22c7bca`, Windows x64, SDK 11.0.101, runtime 8.0.26. Solution ban đầu có 4 thư viện, chưa có project test. Restore từ nuget.org và build Release thành công, 0 lỗi, 0 cảnh báo. Xem [dependency và API](compatibility.md).
- Đã đọc các luồng tiêu thụ driver, test và quy tắc lập batch có sẵn ở chế độ chỉ đọc. Các yêu cầu rút ra gồm tránh đọc xuyên khoảng trống, phân biệt bit với word 16 điểm, theo dõi snapshot và hủy poll, kiểm tra route trước khi giải mã, giữ mã lỗi PLC, không dùng lại phiên sau frame thiếu. GUI và lịch polling thuộc ứng dụng.
- `dotnet test tests/DBI.Drivers.Tests -c Release` cho 5 / 0 / 0. Consumer biên dịch từ DLL nền chạy thành công. Mốc chữ trong `docs/api`, không đưa DLL gốc vào Git.
- Rủi ro còn lại là cấu hình vùng nhớ thực, biến thể lệnh và giới hạn riêng theo CPU. Bước kế tiếp là FX5U TCP 3E với peer độc lập.

### Core và chuyển đổi dữ liệu

- `DBI.Drivers.Core/Contracts.cs`, `Transport`, `Registers/RegisterCodec.cs` và `Unit/RegisterCodecTests.cs`. Phiên tuần tự, channel chẩn đoán có giới hạn, endian do từng driver chọn, không ép kiểu mất dữ liệu.
- `dotnet test tests/DBI.Drivers.Tests -c Release` đạt 8 / 0 / 0. Tiếp theo kiểm tra thời gian, phục hồi và số lượt I/O trên simulator MC.

### MC 3E binary

- `McProtocolClient.cs`, `McBinary.cs`, `Loopback/McProtocolTests.cs`. Vector 0401/1401 và 0403 từ JY997D56001K tr. 70–75, 80 cùng kiểm tra route, timer, length, nibble, lỗi có hoặc thiếu detail. CPU tích hợp yêu cầu timer 0 (tr. 27). Hạn phía client vẫn bắt buộc.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~McProtocolTests` đạt 19 / 0 / 0. Tiếp theo là vòng đời và đọc nhóm FX5U.

### FX5U tích hợp · mốc chạy đầu tiên

- `DBI.Drivers.Mitsubishi`, `samples/Fx5uLoopback`, `Contract/PlcClientContract.cs` và `Loopback/Fx5uTests.cs`. Hai request cho 5 tag D/M, ghi giả lập và đọc lại thành công trong tổng số 6 request. Kiểm tra vùng, biên, hủy, lỗi, hai caller, timeout sau ghi, reconnect và split.
- Kiểm tra solution gồm `dotnet restore DBI.Drivers.slnx`, `dotnet build DBI.Drivers.slnx -c Release --no-restore`, `dotnet test DBI.Drivers.slnx -c Release --no-build` và `git diff --check`. Chạy thêm `dotnet run --project samples/Fx5uLoopback -c Release --no-build`. Lần đầu 62 / 1 / 0 do peer đóng đúng lúc hủy. Đã cho peer đợi client đóng để tách EOF và cancellation. Kết quả 63 / 0 / 0, kiểm lại 8 vòng contract, mỗi vòng 9 / 0 / 0. Build 0 lỗi, 0 cảnh báo. Tiếp theo là 1E.

### FX3U-ENET-ADP binary 1E

- `Mc1E.cs`, `MitsubishiProfile.cs`, `Fx3uTests` và `Fx3uContract`. X/Y bát phân, relay căn 16, lệnh 00–03, lỗi 5B và kiểm tra đếm 256 điểm.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Fx3u|FullyQualifiedName~McProtocolTests"` đạt 33 / 0 / 0. Chỉ áp dụng ENET-ADP. Tiếp theo là Q/L và iQ-R.

### Q/L/iQ-R với module Ethernet

- `ModularMcTests`, `McBinary.cs` và `MitsubishiProfile.cs`. Kiểm tra địa chỉ từng model, serial 4E, reserved, xác nhận ghi và từ chối cặp frame sai.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~ModularMcTests` ban đầu 10 / 3 / 0. Sửa byte order của subcommand 0001H ở vector test thành 01 00 theo §8.2, sau đó 13 / 0 / 0. Chưa xác minh cổng tích hợp. Tiếp theo là UDP và ASCII.

### FX5U UDP và ASCII · kiểm tra pha 1

- `DatagramStream.cs`, `McAscii.cs`, `Fx5uAsciiContract`, `McTransportTests`. Căn cứ JY997D56201U ch. 5 tr. 40, JY997D56001K tr. 12, 19, 57, 66–67, 70–75. Chỉ bật binary 3E UDP và 3E ASCII OCT TCP cho profile FX5U.
- Đã sửa thiếu import khi build, kiểm tra solution đạt 109 / 0 / 0, 0 cảnh báo. Cổng nguồn thay đổi cần được peer chấp nhận. Tiếp theo là phân biệt MC và Host Link của KV, rồi OPC UA.

### Hủy giữa frame trên Windows

- Khi mở rộng contract đã tái hiện reset lúc peer kiểm tra EOF, rồi lỗi bị phân loại Transport thay cho Cancelled. `PlcClientContract` chờ sự kiện RX đầu tiên trước khi hủy. `WireSession` kiểm tra token và deadline cả khi hệ điều hành trả lỗi socket hoặc I/O.
- Chạy 24 vòng `dotnet test tests/DBI.Drivers.Tests -c Release --no-build --filter "FullyQualifiedName~Cancel_after_send|FullyQualifiedName~Dispose_aborts"` với 5 client, mỗi vòng 15 / 0 / 0. Không tăng timeout hoặc bỏ kiểm tra lỗi. Tiếp tục kiểm tra khi thêm các client khác.

### KEYENCE KV

- `KeyenceAddress.cs`, `KeyenceHostLinkClient.cs`, `HostLinkCodec.cs`, `KeyenceMcClient.cs`, `samples/KeyenceLoopback`. Kiểm tra ghép relay và step 15/16, quyền, giới hạn model, phản hồi lỗi, RDS/WRS và cửa sổ MC khai báo tường minh. Không tự chọn mapping khi thiếu manual.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Keyence` ban đầu 38 / 1 / 0 do race ở test hủy, sau sửa 39 / 0 / 0. Kiểm tra solution 148 / 0 / 0. `dotnet run --project samples/KeyenceLoopback -c Release --no-build` trả 3 và 4. Bảng MC của hãng chờ manual hợp lệ, tiếp theo là OPC UA.

### Đóng simulator FX5U khi đang nhận kết nối

- Lần kiểm tra solution khi thêm OPC UA đạt 155 / 1 / 0. Gọi lặp `Fx5uTests.Batch_keeps_order_duplicates_overlap_and_holes_and_maps_device_error` trên 5 luồng trong chương trình tạm tại artifacts tái hiện 150 lỗi trên 2.000 lượt do Stop đua với Accept. Chờ worker kết thúc sau CancelAsync còn 2 lỗi OperationAborted trên 2.000 lượt ở Windows.
- `samples/Fx5uLoopback/Fx5uSimulator.cs` xử lý đúng lỗi OperationAborted trong lúc hủy và dừng listener sau khi thoát Accept. Bổ sung test đóng 32 lần ở `Fx5uTests`. `dotnet run --project artifacts/soak -c Release -- 2500` trên máy kiểm thử đạt 2.500 / 0 / 0. Chương trình tạm chỉ gọi test trên, không phải dependency. Tiếp theo chạy lại solution.

### OPC UA · kiểm tra pha 2

- `OpcUaClient`, `OpcUaWatch`, `samples/OpcUaLoopback` và `OpcUaTests`. Discovery theo policy, kiểm tra trust, ba loại identity, browse phân trang và trả continuation point, status từng node, chống tự chia ghi, timestamp và theo dõi sau khi index namespace thay đổi. SDK trả ServiceResultException khi hủy ở một số đường chạy, đã chuẩn hóa hủy và timeout. Khi server giữ phản hồi sau khi áp dụng ghi, cả hai trả Unknown và chỉ một Write đến server.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~OpcUaTests` đạt 8 / 0 / 0. Sau sửa vòng đời simulator FX5U, kiểm tra solution đủ bốn bước đạt 157 / 0 / 0, build 0 cảnh báo. `dotnet run --project samples/OpcUaLoopback -c Release --no-build` duyệt 5 node và đọc lại 42 từ 17. Chưa thử server ngoài SDK. Bước tiếp theo là Web API của Factory I/O theo yêu cầu bổ sung và pha 3.

### Factory I/O Web API

- `FactoryIOClient`, `FactoryIOJson`, `FactoryIOTests` và `samples/FactoryIOLoopback`. Peer HTTP kiểm tra đúng đường dẫn, body và số lần ghi. Sửa đọc body độ dài 0 trong peer sau khi GET danh mục bị chờ. `dotnet run --project samples/FactoryIOLoopback -c Release --no-build` ghi một lần và đọc lại true, tổng 4 request.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FactoryIOTests` ban đầu 10 / 0 / 0. Thêm 8 ca vòng đời và lỗi, kiểm tra solution 175 / 0 / 0, build 0 cảnh báo. Cần Ultimate Edition cho Web API. Tiếp theo là FINS/UDP và Host Link, sau đó hai vai trò Modbus TCP của Factory I/O cùng phần Modbus ở pha 3.

### Omron FINS/UDP

- `FinsMemoryClient.cs`, `FinsUdpClient.cs`, `samples/OmronLoopback`. Không thay đổi DLL Omron hoặc ép thêm dependency. Các enum UDP, Hostlink hiện chưa có implementation trong lớp cũ. Dùng profile local unicast, tách lệnh đọc qua biên 999 word và kiểm tra SID cả khi wrap.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FinsUdpTests` đạt 26 / 0 / 0. `dotnet run --project samples/OmronLoopback -c Release` trả WR5..6 bằng 0x12345678. Cần xác minh chế độ học cổng nguồn trên ETN21. Tiếp theo là Host Link trực tiếp.

### Core cho transport stream

- `PlcStreamOptions`, `WireSession`, `StreamSessionTests`. Tách cấu hình stream khỏi endpoint IP. Hủy hoặc timeout đóng stream sở hữu khi driver bỏ qua token. Mở lại bằng factory mới.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~StreamSessionTests|FullyQualifiedName~Contract|FullyQualifiedName~FinsUdpTests"` đạt 74 / 0 / 0. Chưa dùng COM thật. Tiếp theo là FINS Host Link.

### Omron Host Link FA

- `OmronHostLinkClient`, `OmronHostLinkContract`, `OmronHostLinkTests`. Kiểm tra FCS và frame theo hình tr. 46 và 48, tách C-mode khỏi FINS kết nối trực tiếp. Sửa lỗi biên dịch về overload AsSpan.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~OmronHostLink` đạt 18 / 0 / 0. Cần FAT serial. Tiếp theo là store chung, server TCP và RTU slave.

### Modbus TCP server

- `ModbusStore`, `ModbusRequestProcessor`, `ModbusTcpServer`. Các bảng dữ liệu, giới hạn PDU, MBAP, nhiều client, stop/restart và snapshot khi ghi đồng thời. Chỉ bind khi gọi Start.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~ModbusServerTests|FullyQualifiedName~ModbusProcessorTests"` đạt 27 / 0 / 0. `dotnet run --project samples/ModbusLoopback -c Release` dùng master cũ đọc lại coil 5 true và HR1..2 bằng 10, 258. Cần test timing RTU riêng ở phần tiếp theo.

### Modbus RTU slave

- `ModbusRtuSlave.cs`, `ModbusRtuSlaveTests.cs`. Receiver nhận thời gian khoảng lặng tường minh và vòng đọc stream có thể hủy. Tái sử dụng CRC của Modbus cũ. Ví dụ tại `samples/ModbusLoopback` kiểm tra broadcast thật sự cập nhật HR1 và không có phản hồi.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~ModbusRtuSlaveTests` đạt 11 / 0 / 0, chạy thêm 5 vòng cùng ModbusServerTests, mỗi vòng 19 / 0 / 0. Giới hạn độ chính xác của stream khi gom byte, cần FAT. Tiếp theo là adapter Modbus bất đồng bộ cho các profile.

### Modbus TCP adapter

- `ModbusTcpClient`, `IModbusProfile` và `ModbusPduProfile` tái sử dụng ModbusTCPMessage và Core. Contract test có thể đối chiếu sequence theo yêu cầu từng giao thức. Kiểm tra cả sai echo, sai transaction và lớn hơn 125 word. Không thay đổi master đồng bộ.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~ModbusProfile|FullyQualifiedName~Contract"` đạt 75 / 0 / 0. `dotnet run --project samples/ModbusProfileLoopback -c Release` trả HR10 = 4148h, số thực 12.5. Thứ tự word cần cấu hình. Tiếp theo là mapping Factory I/O.

### Factory I/O Modbus

- `FactoryIOModbusProfile` và `FactoryIOProcessImage` kiểm tra offset, giới hạn, quyền, cửa sổ chồng và scale. Giá trị input chưa nhận biểu diễn bằng null. Cả hai chế độ dùng chung bộ truyền Modbus.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~FactoryIOModbusTests|FullyQualifiedName~FactoryIOTests"` đạt 26 / 0 / 0. `dotnet run --project samples/FactoryIOModbusLoopback -c Release` trả 3.14 và 2.5 theo hai chiều. Cần FAT với cấu hình scene. Tiếp theo là kiểm tra Siemens và Delta.

### Siemens, Sharp7 1.1.84

- Peer Sharp7 đầu tiên thiếu kết nối thăm dò TCP nên 5 ca lỗi. Sau khi thêm kết nối đúng như MsgSocket, 4 / 1 / 0. Tái hiện độc lập lỗi nhận thiếu dữ liệu vẫn trả kết quả trên SMART C/T và DB. Sửa `Sharp7S7200SmartCompat` và `SiemensS7Client` kiểm tra từng phản hồi trước khi gộp, đóng phiên lỗi. Giữ fallback cho lỗi địa chỉ PLC hợp lệ. Không thay API công khai.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Siemens|FullyQualifiedName~LegacyTests"` đạt 26 / 0 / 0, gồm PDU 240 byte tách 224 thành 222 + 2. `dotnet run --project samples/SiemensBlocks -c Release` trả REAL 12.5 và WORD 42. Cần giữ Sharp7 đúng phiên bản do truy cập trường nội bộ. Tiếp theo là Delta và mapping AH.

### Tương thích Delta và Modbus master

- `Loopback/LegacyDeltaTests.cs` chạy DeltaClient qua TCP giả lập DVP và AS. Kiểm tra lệnh ASCII typed, RTU builder và raw ADU/PDU, ngoại lệ, CRC/LRC và địa chỉ D/M/C/T/X/Y. Đối chiếu X10 cũ là index 10 thập phân, D4096 cũ là 2000h. Giữ API và hành vi.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~LegacyDelta|FullyQualifiedName~LegacyTests"` đạt 13 / 0 / 0. Adapter serial chỉ giả lập, chưa xác minh UART. Tiếp theo là mapping tách DVP-EH, AS và AH thay cho suy diễn từ enum.

### 23-12-2026 · Modbus serial bất đồng bộ

- `ModbusProfileClient` lập kế hoạch theo giới hạn profile. `ModbusSerialClient` dùng PDU cũ, kiểm CRC/LRC và unit trên stream riêng mỗi phiên. `ModbusSerialContract.cs` chạy đủ contract cho ASCII và RTU.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Modbus|FullyQualifiedName~LegacyTests"` đạt 97 / 0 / 0. Chưa đo khoảng cách ký tự vật lý. Bước tiếp theo là dùng profile Delta với 3 transport.

### Delta DVP-EH, AS228T-A, AHCPU500/510/520/530-EN

- `DeltaModbusProfile.cs` dùng chung adapter Modbus. Test ASCII, RTU có CRC/LRC độc lập, MBAP từng CPU, vùng đặc biệt, cắt đọc theo trần 18 word và 255 bit, từ chối ghi 17 word trên EH. `dotnet run --project samples/DeltaLoopback -c Release` đọc lại D2 = 12345678h, Y1.0 = true, AH D32000 = -42.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Delta|FullyQualifiedName~ModbusSerial"` đạt 84 / 0 / 0. Chưa xác minh timing, gateway thật hoặc counter 32 bit. Tiếp theo kiểm tra FINS/TCP và migration.

### Omron FINS/TCP và kiểm tra pha 3

- `Loopback/OmronTcpTests.cs` ban đầu 1 / 14 / 0. Thêm kiểm tra node, route, chiều dài, giá trị bit, dùng một hạn cho giao dịch và đóng session hỏng trong `FinsEthernetAdapter`, `FinsMessage`, `FinsTcpMaster`. Lần sau 64 / 1 / 0 do tham chiếu System.Memory mới. Đã bỏ phụ thuộc và dùng kiểm tra byte trực tiếp.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Omron|FullyQualifiedName~Fins|FullyQualifiedName~LegacyTests"` đạt 65 / 0 / 0. Kiểm tra solution đủ 4 bước đạt 426 / 0 / 0, build 0 lỗi và 0 cảnh báo. Chạy lại DeltaLoopback và OmronTcpLoopback với Release --no-build thành công. `dotnet artifacts/compat-phase3/LegacyConsumer.dll` cùng binary đã build với mốc 22c7bca, thay đúng 4 DLL Release, trả Legacy consumer OK. Chưa FAT. Tiếp theo là migration và EtherNet/IP.

### Kiểm tra consumer cũ tái lập được

- `scripts/test-legacy-consumer.ps1`, `samples/LegacyConsumer` và `docs/compatibility.md`. Lần đầu Git qua file batch không giữ ký tự mũ trong tên đối tượng. Đã dùng trực tiếp SHA đầy đủ.
- Chạy lại bằng PowerShell, build gốc và build mới thành công. Hai lần chạy cùng một binary đạt 2 / 0 / 0, xác nhận không cần thêm DLL cho bộ cũ. Kiểm tra cần checkout có commit gốc. Tiếp theo là EtherNet/IP Explicit.

### Core cho phiên cần thương lượng

- `WireSessionProtocol` chạy bắt tay trong hạn kết nối và đóng phiên trong hạn giao dịch. Kiểm tra retry trên kết nối mới, dispose lặp và quá hạn. Driver tự xác định nội dung handshake.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~NegotiatedSession|FullyQualifiedName~StreamSession|FullyQualifiedName~Contract"` đạt 87 / 0 / 0. Callback phải tuân thủ hủy. Tiếp theo dùng RegisterSession của EtherNet/IP.

### EtherNet/IP Explicit

- `EtherNetIpClient`, `CipPath`, `CipMessage`, `Encapsulation` và peer độc lập. Kiểm tra register, CPF, route slot 0, context, lỗi mở rộng, mất phiên, retry đọc và rủi ro ghi.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~EtherNetIpTests` đạt 27 / 0 / 0. `dotnet run --project samples/EtherNetIpLoopback -c Release` trả Identity 47 và xác nhận kết thúc phiên. Chưa kiểm chứng quyền ODVA và phần cứng. Tiếp theo là Logix.

### Allen-Bradley Logix

- `LogixAddress`, `LogixTag`, `LogixPackets`, `LogixClient` trên EtherNetIP. Vector 1756-PM020D cho DINT, MSP và SINT[1750], lỗi từng service, STRING theo handle, ghi phân đoạn có số byte đã xác nhận. Đã kiểm tra đọc sau reconnect và từ chối replay ghi.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~LogixTests|FullyQualifiedName~EtherNetIpTests"` đạt 60 / 0 / 0. `dotnet run --project samples/LogixLoopback -c Release` trả CartonSize = 14. Program scope tùy chọn cần FAT. Tiếp theo LS XGT FEnet TCP và Cnet serial.

### LS XGT FEnet TCP

- `LsAddress`, `FEnetClient`, `FEnetFrame`, `FEnetCommand` và `samples/LsLoopback`. Kiểm tra từng CPU, biến tuyến tính, body byte/word, lỗi, BCC, invoke qua 65535 và cắt đọc XGB. Sửa ép kiểu mã CPU sau lỗi biên dịch.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~FEnet` đạt 46 / 0 / 0. `dotnet run --project samples/LsLoopback -c Release` đọc D100..101 = 12345678h và D101 = 1234h. Cần FAT byte CPU, BCC và giới hạn vùng theo module. Tiếp theo là Cnet.

### LS Cnet và kiểm tra pha 4

- `CnetCommand`, `CnetClient`, `CnetContract`, `CnetTests`. SS, SB, hai cấu trúc phản hồi, trạm, BCC và kiểm tra ranh giới. `dotnet run --project samples/CnetLoopback -c Release` trả M230 = 255.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Cnet` đạt 27 / 0 / 0. Đã khôi phục, build Release --no-restore, test solution --no-build và `git diff --check`. Đạt 562 / 0 / 0, 0 cảnh báo. LsLoopback chạy lại thành công. Cần xác minh bit cao trên Cnet XGK và XBC, chưa FAT serial. Tiếp theo là Panasonic.

### Panasonic MEWTOCOL-COM

- `PanasonicAddress`, `MewtocolFrame`, `MewtocolClient` và `samples/PanasonicLoopback`. Sáu profile CPU, hai header, tham chiếu trực tiếp X0 và giới hạn 507/509. RC/WC kiểm tra RF sang R10 và ranh giới 8 điểm.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Mewtocol` đạt 47 / 0 / 0. `dotnet run --project samples/PanasonicLoopback -c Release` trả 12345678h, true và false. Chưa xác minh địa chỉ đặc biệt và COM thật. Tiếp theo là profile Modbus Inovance.

### Inovance H3U, H5U và AM

- `InovanceModbusProfile`, kiểm tra mode của adapter, `InovanceTests` và `samples/InovanceLoopback`. Đã kiểm tra %QX theo byte, khoảng trống M, C205..208, trần, quyền và thứ tự word. Không tạo thêm master.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Inovance|FullyQualifiedName~ModbusSerial|FullyQualifiedName~ModbusProfile"` ban đầu 71 / 1 / 0 do peer chờ D7999 trước nhóm D8000 mà caller yêu cầu trước. Đã chỉnh peer và thêm ca Y1777, đạt 73 / 0 / 0. `dotnet run --project samples/InovanceLoopback -c Release` đọc lại -123456 và true trên bốn profile. AM600 cần so firmware với tài liệu. Tiếp theo Schneider.

### Schneider Modicon

- `SchneiderModbusProfile`, `SchneiderTests`, `samples/SchneiderLoopback`. M221 %M và %MW, ba dòng khác chỉ word, vùng chẩn đoán chỉ đọc. Tách Unit ID thường với bảng thiết bị và phân biệt offset IEC, tham chiếu 5/6 chữ số.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~Schneider|FullyQualifiedName~Inovance|FullyQualifiedName~ModbusProfile"` đạt 87 / 0 / 0. `dotnet run --project samples/SchneiderLoopback -c Release` trả 5678h, 1234h, true. Thiếu phân bổ I/O cụ thể trên M241/M251/M262. Tiếp theo là ADS.

### Core cho SDK bất đồng bộ

- `SessionGate` quản lý truy cập tuần tự cho SDK có transport riêng, cho phép đóng phiên, giới hạn chờ, hủy toàn bộ khi dispose và giữ trạng thái hợp lệ nếu callback thu hồi lỗi. Không đổi hợp đồng driver cũ.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~SessionGateTests|FullyQualifiedName~Contract"` đạt 121 / 0 / 0. Cần xác minh đường hủy trong SDK từng hãng. Tiếp theo tích hợp Beckhoff ADS.

### Beckhoff TwinCAT ADS

- `BeckhoffClient`, `AdsTag`, `AdsWatch`, `samples/BeckhoffLoopback` và `BeckhoffTests`. Router loopback tự kiểm tra AMS và handle khác nhau từng phiên. Lượt đầu 16 / 6 / 0 do peer chưa xử lý Sum Delete và Sum Write khi SDK thu hồi tài nguyên, SDK ném lỗi Dispose sau khi socket đã đứt. Đã sửa, giới hạn thời gian thu hồi và kiểm tra đổi phiên bản symbol.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Beckhoff` sau bổ sung hủy ghi và tràn hàng đợi đạt 24 / 0 / 0 mỗi lượt, 4 lượt liên tiếp. Kiểm tra cây package, build 0 cảnh báo. `dotnet run --project samples/BeckhoffLoopback -c Release` nhận 43 sau hai phiên, báo một khoảng gián đoạn. Cần kiểm chứng router thật và thời gian đóng của SDK. Tiếp theo Fatek FBs.

### FATEK FBs-20MC

- `FbsClient`, `FbsAddress`, `FbsFrame`, hai contract và `samples/FatekLoopback`. Vector từ phụ lục 1, giới hạn I/O theo cấu hình, kiểm tra lỗi LRC FF/FE lệnh 47 và chia đọc 257 bit, 65 word. `dotnet run --project samples/FatekLoopback -c Release` trả R13:R12 = 7FC410A5h và R14 = 1.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Fbs` đạt 50 / 0 / 0. Cần FAT LRC và kích thước I/O thực tế. Tiếp theo xác định module MICREX của Fuji.

### Fuji MICREX-SX SPH

- `FujiSphModbusProfile`, `FujiSphTests`, `FujiSphContract`, `samples/FujiLoopback`. Chọn NP1L-ET1 hoặc CPU có Ethernet tích hợp và _C_emods2 trước khi định nghĩa các vùng cho phép. Tách đúng FC, vùng quyền khác nhau và trần 125/123. `dotnet run --project samples/FujiLoopback -c Release` trả 12.5 và True.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~FujiSph|FullyQualifiedName~ModbusProfile"` đạt 44 / 0 / 0. Chưa kiểm tra FB thật, không suy diễn bảng địa chỉ native hay cập nhật sau FEH321b. Tiếp theo BACnet/IP unicast.

### Lỗi thiết bị nhiều thành phần

- `Core/Contracts.cs` cho phép mở rộng record PlcError để giữ thông tin như lớp lỗi và nguyên nhân Abort/Reject của BACnet. Không thay đổi chữ ký khởi tạo hoặc 4 DLL nền.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter "FullyQualifiedName~ProtocolErrorTests|FullyQualifiedName~Contract"` đạt 146 / 0 / 0. Bổ sung kiểm tra từ kết quả đọc đến exception. Bước tới là kiểm chứng BACnet/IP với stack độc lập.

### BACnet/IP unicast

- `BacnetIpClient`, `BacnetReader`, `BacnetWriter`, `BacnetCovSubscription`. Vector từ tài liệu, lỗi theo thuộc tính, tách từng nhóm, priority, gia hạn, sai địa chỉ UDP và hủy sau gửi. `samples/BacnetLoopback` dùng stack độc lập qua cổng động, `dotnet run --project samples/BacnetLoopback -c Release` trả 17.5 → 21.5 ưu tiên 8. Kiểm tra cây package sample không có thư viện native.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Bacnet` đạt 56 / 0 / 0 mỗi lượt, 3 lượt. Chưa kiểm thử thiết bị, không có segmentation hoặc COV có xác nhận. Tiếp theo MQTT.

### MQTT 3.1.1 và 5

- `MqttTopicClient`, `MqttTransport`, `MqttConfiguration`, `MqttTests` và `samples/MqttLoopback`. Lượt đầu 21 / 3 / 0 do broker xếp SUBACK theo QoS giảm dần và test đóng trước PUBCOMP. Sắp xếp yêu cầu, giữ kiểm tra từng kết quả, đồng bộ với peer rồi mới ngắt. Kiểm tra ID, từ chối QoS 2, phiên lưu lâu dài và kết nối lại có giới hạn.
- `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Mqtt` đạt 40 / 0 / 0, lặp thêm 3 lượt cùng kết quả. `dotnet list DBI.Drivers.Mqtt package --include-transitive` và lệnh tương ứng cho sample khớp. `dotnet run --project samples/MqttLoopback -c Release` trả 21.5 qua TLS, giữ phiên và một đăng ký. Chưa FAT với broker đích, chưa lưu bền giao dịch sau khi dừng tiến trình. Tiếp theo FANUC FOCAS.

### FANUC FOCAS2 và kiểm tra pha 5

- `FocasClient`, `FocasWorker`, `FocasNativeSdk`, `FocasTests` và `samples/FanucLoopback`. Đọc thông tin CNC để xác nhận 0i-D/F M/T trước các lệnh trạng thái và S/F. `dotnet test tests/DBI.Drivers.Tests -c Release --filter FullyQualifiedName~Focas` đạt 34 / 0 / 0 và 4 lượt lặp lại, sau đó thêm 1 ca hủy trong hàng đợi vào bộ test toàn solution. `dotnet run --project samples/FanucLoopback -c Release` trả run 3, S 2470, F 1200.
- `./scripts/test-focas-abi.ps1` biên dịch DLL giả từ C và chạy thành công trên x86 và x64 (.NET 8.0.34). Không có SDK hãng. Native call không hỗ trợ hủy trực tiếp, sẽ thu hồi handle trên cùng luồng sau khi SDK trả về. Cần giấy phép, phần mềm và thiết bị thật để FAT.
- Kiểm tra solution đủ 4 lệnh có giới hạn MSBuild -m:4 đạt 909 / 0 / 0, 0 lỗi và 0 cảnh báo build. `dotnet list DBI.Drivers.Fanuc package --include-transitive` không có package ngoài. Tiếp theo đóng gói, đồng bộ giả lập và kiểm tra consumer.


### Kiểm tra giao diện native độc lập

- `tests/FocasInterop` và `scripts/test-focas-abi.ps1` tách khỏi test mặc định để không yêu cầu MSVC khi build solution. Chạy lại `./scripts/test-focas-abi.ps1` trên mã cuối, cả x64 lẫn x86 đều đạt, 0 cảnh báo. `dotnet test tests/DBI.Drivers.Tests -c Release --no-build --filter FullyQualifiedName~Focas` đạt 35 / 0 / 0. Chưa kiểm tra SDK chính hãng. Tiếp theo kiểm kê license và runtime theo module.


### README của bốn gói cũ

- Thay ví dụ địa chỉ mạng và cổng thật trong README cũ bằng cổng loopback động hoặc DB mô phỏng. Sửa tên API, kiểu trả về, lưu ý phiên bản và phạm vi đối chiếu. Không đổi code trong bước này.
- `dotnet pack DBI.Drivers.slnx -c Release --no-build` với thư mục tạm riêng tạo 23 nupkg. `dotnet test tests/DBI.Drivers.Tests -c Release --no-build --filter FullyQualifiedName~LegacyTests` đạt 5 / 0 / 0. `dotnet run --project samples/<tên> -c Release --no-build` cho ModbusLoopback, DeltaLoopback, OmronTcpLoopback và SiemensBlocks đều thành công. Cần kiểm tra nội dung phân phối và DLL phụ thuộc theo RID.


### Đóng gói theo runtime

- `scripts/package-drivers.ps1`, `scripts/DriverBuild.ps1` và `scripts/DriverBundle`. Thử nghiệm `-RuntimeIdentifier win-x64` và RID mặc định. Build 0 lỗi và cảnh báo, tạo 23 bộ DLL với 177 file và 23 manifest riêng, 23 nupkg và 4 snupkg. Kiểm tra phiên bản, commit, phụ thuộc, license, notice, tên file, nội dung NuGet và mã SHA-256.
- `./scripts/package-drivers.ps1 -Check` đạt, `./scripts/package-drivers.ps1 -Test` kiểm tra 15 / 0 / 0 trường hợp lỗi trên bản sao tạm. Tách phiên bản phụ thuộc Beckhoff và OPC UA, không tự ghép. Chưa phát hành, không chứa FOCAS hoặc DLL test. Tiếp theo consumer chỉ dùng DLL và kiểm tra đồng bộ.


### Consumer chỉ dùng DLL

- `samples/DllConsumer`, `scripts/test-dll-consumer.ps1`. Dùng HintPath cho các DLL từ Mitsubishi, FactoryIO và FactoryIO.Modbus, không có ProjectReference hoặc PackageReference. Kiểm tra SHA-256 từng DLL copy ra thư mục riêng. Luồng mô phỏng cảm biến qua Web API, FX5U M101, băng tải và AO0 Modbus 2.5 đã chạy thành công.
- `./scripts/test-dll-consumer.ps1` build 0 lỗi, 0 cảnh báo, kiểm hash và assembly reference trong 23 / 0 / 0 thư mục độc lập. Chưa thử cài ứng dụng bên ngoài. Tiếp theo thử đồng bộ nhiều thư mục giả.


### Kiểm tra trước khi đồng bộ

- `sync-driver-libs.ps1` vẫn nhận Destination và Check. `scripts/DriverBundle/Sync.cs` kiểm tất cả đích trước khi thay DLL, không tự thêm file hay thay dependency ngoài. Bốn DLL gốc giữ lựa chọn lấy Sharp7 và Ports qua NuGet. Driver mới kiểm tra đầy đủ runtime. Chặn khi hash, dependency hoặc phiên bản không phù hợp.
- `./scripts/test-sync.ps1` chạy dưới artifacts, đạt 11 / 0 / 0 ca lỗi, gồm rollback khi file thứ hai bị khóa trên Windows. Cập nhật và kiểm lại 10 DLL, gọi trực tiếp PowerShell qua đường dẫn tương đối có khoảng trắng, xác nhận Check không ghi và thiếu dependency ở đích sau không thay đổi đích trước. Không đồng bộ lên dự án thật. Kế tiếp rà soát trước bàn giao.


### Hạn giao dịch khi xếp hàng và retry

- `WireDeadlineTests` tái hiện 0 / 5 / 0 ca đầu, gồm chờ mở, chờ retry, mở lại, đọc trễ và ghi trả lời quá hạn. Đổi `WireSession` sang một hạn từ khi xếp hàng cho mỗi giao dịch. Chia phần còn lại cho các lần đọc có retry. Ghi không chia hạn, không xác nhận muộn và không gửi nếu đã hết hạn trong hàng đợi. Mỗi block trong batch vẫn là một giao dịch riêng.
- `dotnet test tests/DBI.Drivers.Tests -c Release --no-build --filter "FullyQualifiedName~WireDeadlineTests|FullyQualifiedName~Contract|FullyQualifiedName~Bacnet|FullyQualifiedName~FinsUdp|FullyQualifiedName~EtherNetIp|FullyQualifiedName~Logix|FullyQualifiedName~SessionTests"` đạt 298 / 0 / 0 sau bổ sung ca ghi khi xếp hàng. Tiếp theo kiểm tra lại consumer và toàn solution.


### Consumer tương thích ở lần rà soát cuối

- Giới hạn số tiến trình build đồng thời trong `scripts/test-legacy-consumer.ps1` khi solution đã có 48 project. Chạy lại với PowerShell, hai lần Legacy consumer OK, SHA-256 của consumer giữ nguyên, build 0 lỗi và 0 cảnh báo. Kiểm tra `dotnet list DBI.Drivers.slnx package --vulnerable --include-transitive --no-restore` trên 48 project không trả package có cảnh báo tại thời điểm chạy. Đã chạy 24 / 0 / 0 sample trong solution. Còn kiểm tra lại Release và tài liệu bàn giao.

### Hướng dẫn đóng gói và chọn dependency

- Thêm `docs/packaging.md` mô tả file, phiên bản, cách kiểm hash, test tương thích và quy tắc đồng bộ. Chạy `./scripts/package-drivers.ps1 -RuntimeIdentifier linux-x64` và lặp lại với `-Check`. Hai lần đạt kiểm tra 23 module, 191 file và các gói NuGet, gồm thư viện native của Ports. Đây là kiểm tra đóng gói trên Windows, chưa thực thi trên Linux. Bước tiếp theo là kiểm tra nguồn sạch và bảng tổng hợp.

### Bảng tổng hợp và kiểm tra từ bản nguồn sạch

- `README.md` liên kết 26 hướng dẫn driver và 24 ví dụ. Đã kiểm UTF-8 và đích của 176 liên kết nội bộ trong 36 tài liệu, 0 lỗi. Chạy đủ bốn lệnh kiểm tra solution trên checkout, build 0 lỗi, 0 cảnh báo và test 915 / 0 / 0. `dotnet run --project samples/<tên> -c Release --no-build` đạt 24 / 0 / 0.
- Xuất mã nguồn `8f35159` bằng `git archive` vào thư mục thử mới, chạy restore chỉ định duy nhất nguồn nuget.org, build Release và test toàn solution đạt 915 / 0 / 0, 0 cảnh báo. Hai ví dụ FactoryIOLoopback và Fx5uLoopback chạy lại thành công với 4 và 6 yêu cầu. Chưa kết nối thiết bị. Bước cuối là xác minh các file phân phối Windows từ cây Git sạch.

### Bàn giao ngày 23-12-2026

- Kiểm tra từ cây Git sạch sau khi hoàn thành tài liệu. Chạy `./scripts/package-drivers.ps1 -RuntimeIdentifier win-x64`, lặp lại với `-Test`, rồi `./scripts/test-dll-consumer.ps1`. Có 23 bộ DLL Release net8.0 trong `artifacts/drivers/`, 177 file ngoài 23 manifest, 23 nupkg và 4 snupkg trong `artifacts/packages/`. Kiểm tra từ chối gói lỗi đạt 15 / 0 / 0. Đối chiếu độc lập commit, cờ cây sạch, SHA-256, kích thước và DLL trong nupkg. Ứng dụng chỉ dùng DLL chạy thành công và kiểm đủ tham chiếu managed ở 23 bộ.
- Dựng thêm ứng dụng tạm khai báo 23 PackageReference tại phiên bản chính xác. Dùng thư mục package mới và ánh xạ các gói DBI về nguồn cục bộ. Restore, build Release với `-warnaserror` và chạy thành công. Kiểm tra 23 hash nupkg từ cache và 23 DLL đầu ra. Cả hai cách dùng đều chạy luồng cảm biến Factory I/O → FX5U M101 → băng tải và AO0 bằng 2,5 trên simulator.
- Chạy lại `./scripts/test-sync.ps1` đạt 11 / 0 / 0 ca lỗi, kiểm cập nhật và kiểm lại thành công trên các đích giả. `git diff --check 22c7bca HEAD` không phát hiện lỗi. Rà soát 389 file Git, không có DLL, tài liệu hãng tải xuống, chứng chỉ, khóa hoặc cấu hình máy cá nhân. Dọn file thử trong `artifacts/`, giữ gói ra và các file có sẵn. Không push, publish hay thay DLL ứng dụng.
- [Mức nghiệm thu](driver-roadmap.md) dừng ở mô phỏng. Còn thiếu bảng mã MC của KV theo module và SDK FOCAS được cấp phép cho môi trường đích. Chưa xác minh firmware, kết nối thật, COM, scene trong ứng dụng Factory I/O hoặc điều kiện phân phối sản phẩm EtherNet/IP. Bước tiếp theo khi có căn cứ và được phép là xác nhận các cấu hình đó theo checklist FAT.

### Samkoon và Xinje · 23-12-2026

- Bổ sung [Samkoon](drivers/samkoon.md) và [Xinje](drivers/xinje.md) trong Modbus.Profiles. Dùng chung kiểm tra vùng với Delta. Khoảng nghỉ RTU của Xinje tối thiểu 10 ms. Xem [nguồn](protocol-sources.md#samkoon).
- Build Release toàn solution đạt 0 lỗi, 0 cảnh báo. Test đạt 980 / 0 / 0, gồm 65 ca mới với bảng địa chỉ, giới hạn, quyền, khung TCP, RTU và ASCII trên peer giả. Ví dụ [SamkoonXinjeLoopback](../samples/SamkoonXinjeLoopback) kiểm tra D100 và M10 trong store cục bộ.
- Đóng gói win-x64 và chạy lại với `-Check` đạt 23 module, 177 file. Chạy ví dụ từ các DLL trong bundle thành công. Chưa kiểm thử PLC hoặc đường truyền serial thật.
