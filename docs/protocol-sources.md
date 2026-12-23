# Căn cứ kỹ thuật

Tra cứu ngày 22-12-2026. Số trang dưới đây là số in trên trang. Các vector kiểm thử do dự án lập từ mô tả trường và ví dụ công khai. Không phân phối tài liệu hãng hoặc dữ liệu thiết bị.

## Mitsubishi Electric

- [MELSEC Communication Protocol Reference Manual SH-080008-AB](https://dl.mitsubishielectric.com/dl/fa/document/manual/plc/sh080008/sh080008ab.pdf), §5.3 tr. 42 trở đi, §8.1–8.3. Subheader, route, length, timer, end code, mã thiết bị, 0401/1401 và 0403. Dùng bảng riêng cho từng module.
- [MELSEC iQ-F FX5 User’s Manual (SLMP) JY997D56001K](https://dl.mitsubishielectric.com/dl/fa/document/manual/plcf/jy997d56001/jy997d56001k.pdf), §2.1 tr. 12, §3.1 tr. 16–33, §4.1 tr. 57–62, §4.2 tr. 65–80. CPU tích hợp dùng binary tối đa 960 word hoặc 3584 bit cho 0401/1401, ASCII 480 word hoặc 1792 bit. Không áp mức 7168 bit của bảng E71. 0403 binary tối đa 192 vị trí word cộng double word. Bảng tr. 67 loại ZR trên FX5, binary X/Y dùng hệ 16. Dạng hiển thị X/Y trong chương trình PLC có thể khác.
- [FX5 User’s Manual (Application) JY997D55401AD](https://dl.mitsubishielectric.com/dl/fa/document/manual/plcf/jy997d55401/jy997d55401ad.pdf), §6.4 tr. 81–82. Phân bổ thiết bị điều chỉnh được. X/Y tối đa 1777 bát phân tương ứng 3FF hệ 16. Giới hạn cấu hình thực tế có thể nhỏ hơn bảng.
- [FX5 User’s Manual (Ethernet Communication) JY997D56201U](https://dl.mitsubishielectric.com/dl/fa/document/manual/plcf/jy997d56201/jy997d56201u.pdf), phần SLMP communication và cấu hình cổng Ethernet.
- [FX3U-ENET-ADP User’s Manual JY997D45801H](https://dl.mitsubishielectric.com/dl/fa/document/manual/plc_fx/jy997d45801/jy997d45801h.pdf), §7.1–7.5 tr. 53 trở đi. Frame tương thích A 1E. Không suy từ 3E của FX5U.

## Tra cứu cho các pha tiếp theo

- [KEYENCE KV Series, danh mục manual](https://www.keyence.com/support/user/controls/plc/manual/building/). Cần đối chiếu manual CPU và giao tiếp trước khi dùng ánh xạ relay hoặc MC.
- [OPC 10000-4 v1.05.07, Services](https://reference.opcfoundation.org/specs/OPC-10000-4/5.9.3), §5.9 Browse/BrowseNext và [UA-.NETStandard](https://github.com/OPCFoundation/UA-.NETStandard). Phải thu hồi continuation point khi dừng.
- [Sharp7](https://github.com/fbarresi/Sharp7/blob/master/LICENSE) 1.1.84, [System.IO.Ports](https://www.nuget.org/packages/System.IO.Ports/9.0.8) 9.0.8, MIT. Theo nuspec tại nuget.org, Microsoft.NET.Test.Sdk 17.14.1 MIT, xUnit 2.9.3 và runner VS 3.1.5 Apache-2.0 chỉ dùng cho test.


### Profile module Ethernet Q, L và iQ-R

Tra 22-12-2026, bảng Specifications của hãng, trang HTML không ghi revision. Lấy số điểm thiết bị X/Y. Giữ nguyên phân bổ mặc định và không gắn SRAM mở rộng.

- [Q03UDVCPU](https://www.mitsubishielectric.com/fa/products/faspec/detail.page?kisyu=/plcq&formNm=QnUDVCPU_Q03UDVCPU_3827&lang=2&category=ex&id=spec) và [L02CPU](https://www.mitsubishielectric.com/fa/products/faspec/detail.page?kisyu=/plcl&formNm=LnCPU_L02CPU_7&lang=2&category=ex&id=spec), Number of I/O device points, No. of device points, File register.
- [R04CPU](https://www.mitsubishielectric.com/fa/products/faspec/detail.page?kisyu=/plcr&formNm=RnCPU_R04CPU_3322&lang=2&category=ex&id=spec), Number of user device points và Number of file register points. [CPU Module User’s Manual SH-082488ENG-F](https://dl.mitsubishielectric.com/dl/fa/document/manual/plc/sh082488eng/sh082488engf.pdf), bảng Input, Output.
- SH-080008-AB tr. 21, 42–43, 48, 61, 68–69, 87–96, module QJ71E71-100, LJ71E71-100, RJ71EN71. 4E có serial little-endian và 2 byte dự phòng bằng 0. Chỉ dùng các lệnh con tương thích Q/L trên iQ-R. R decimal theo block hiện tại, ZR hex trên wire. Không dùng file register theo từng program.

## KEYENCE · tra 22-12-2026

- [KEYENCE KV-8000A Specifications](https://www.keyence.com/products/controls/plc-building-block-type/kv-8000/models/kv-8000a/) và [KV-5000/3000 Specifications](https://www.keyence.com.sg/products/controls/plc-building-block-type/kv-5000_3000/specs/), bảng bit device và word device. Trang web không ghi revision.
- [Pro-face GP-Pro EX Device/PLC Connection Manual, KEY_KETH_21, 04/2026](https://www.proface.com/data/manual/gpproex/new/device/data/key_keth.pdf), §1 tr. 3–4, §3 setting examples 8, 10, 18 và 30, §5.3, 5.4, 5.6 tr. 127, 129, 133. Dải thiết bị, phiên bản CPU và module, Host Link TCP. [MELSEC iQ-R Ethernet User’s Manual (Application), SH-081257ENG-AD](https://dl.mitsubishielectric.com/dl/fa/document/manual/plc/sh081257eng/sh081257engad.pdf) §1.14 tr. 190, 203. Quy tắc hai chữ số cuối của relay, thiết bị KV với SLMP. Bảng tên vùng chưa đủ để suy ra mã trên wire MC.
- [OSD, KV 上位リンク通信解説](https://osdes.com/keyence/app/kvhostlink.html), mục RD/RDS, WR/WRS và lỗi, [PLC memo, Host Link Ethernet, 04-09-2022](https://plc-memo.com/maketool5/), mục format và kiểu dữ liệu. Nguồn thứ cấp công khai để lập vector cho mô phỏng. [Manual KV-EP21V/8000/7500/5500/NC1EP, AS_198860](https://www.keyence.com/download/download/confirmation/?dlAssetId=AS_198860) yêu cầu đăng nhập. Chưa đọc bản này, chưa xác nhận giới hạn lệnh hoặc bảng MC mặc định. Cần manual có quyền sử dụng cho từng CPU/module trước khi mở rộng.

## OPC UA · tra 22-12-2026

- [OPC 10000-4 v1.05.07, Services](https://reference.opcfoundation.org/specs/OPC-10000-4/5.9.3), §5.5.4 GetEndpoints, §5.7 CreateSession, ActivateSession và CloseSession, §§5.9.2–3 Browse/BrowseNext, §5.11 Read/Write, §§5.13–14 monitored item và subscription.
- [UA-.NETStandard 1.5.378.210](https://github.com/OPCFoundation/UA-.NETStandard/tree/1.5.378.210), TcpTransportListener, CertificateValidator và client session. [NuGet Client](https://www.nuget.org/packages/OPCFoundation.NetStandard.Opc.Ua.Client/1.5.378.210) và Server (mô phỏng), mục Dependencies net8.0 và LICENSE.txt, MIT. Cùng phiên bản cho Configuration, Core, Security.Certificates và Types. Đồ thị có BitFaster.Caching 2.6.0, Newtonsoft.Json 13.0.4 và các gói Microsoft.Extensions / System.* 10.0.16, MIT.

## Factory I/O · tra 22-12-2026

- [Factory I/O Manual, Web API](https://docs.factoryio.com/manual/web-api/), Requirements, Tags, Tag Values, GET /api/tags, GET/PUT /api/tag/values. [Tags](https://docs.factoryio.com/manual/tags/), Data Type, Forcing Tags. Tài liệu HTML không ghi revision. Dùng ID thay tên, mỗi GET có thể trả lỗi 404 theo ID, PUT trả danh sách lỗi. Dùng Int32 và Float32 theo bảng kích thước, khác chuyển đổi tại driver Modbus. Không dùng SDK native.

## Omron · tra 22-12-2026

- [SYSMAC CS/CJ/CP Communications Commands Reference Manual, W342-E1-18](https://files.omron.eu/downloads/latest/manual/en/w342_cs_cj_cp_nsj_communications_commands_reference_manual_en.pdf?v=1790943010), §3-3 tr. 32–34, §3-4 tr. 35–36, 43 (D00010..19), §5-1-3 tr. 155–162, §5-2 tr. 163–167, §5-3 tr. 171–175. End code, cờ CPU, SID, địa chỉ, giới hạn FINS, 0101 và 0102.
- [CS1W-ETN21, CJ1W-ETN21 Operation Manual, W420-E1-06](https://files.omron.eu/downloads/latest/manual/en/w420_cj1w-etn21_cs1w-etn21_ethernet_units_-_construction_of_networks_operation_manual_en.pdf?v=1), §5-2 tr. 96–102 và bảng FINS Communications Service Specifications tr. 117. Port 9600 cấu hình được, message tối đa 2.012 byte, hạn chế ETN11-compatible.

- W342-E1-18 §2-2 tr. 9 và 13 (unit và XOR FCS), §3-5-3 tr. 46–49 (sơ đồ lệnh và phản hồi FA nối trực tiếp, giới hạn và terminator). C-mode và FINS Host Link sử dụng cấu trúc khác nhau.

## Modbus · tra 22-12-2026

- [MODBUS Application Protocol Specification V1.1b3, 26-04-2012](https://www.modbus.org/file/secure/modbusprotocolspecification.pdf), [bản ENEA đã đọc](https://www.afs.enea.it/project/protosphera/Proto-Sphera_Full_Documents/mpdocs/docs_EEI/Modbus_Application_Protocol_V1_1b3.pdf), §§4.1–4.5, 6.1–6.6 tr. 11–20, 6.11–6.12 tr. 29–31 và §7. Ví dụ độc lập cho cả 8 hàm, địa chỉ zero-based và exception.
- [MODBUS Messaging on TCP/IP Implementation Guide V1.0b, 24-10-2006](https://www.modbus.org/file/secure/messagingimplementationguide.pdf), [bản ENEA đã đọc](https://www.afs.enea.it/project/protosphera/Proto-Sphera_Full_Documents/mpdocs/docs_EEI/Modbus_Messaging_Implementation_Guide_V1_0b.pdf), §3.1.3 tr. 5–6, tr. 23–24 và 29. MBAP, transaction, unit và vai trò server. Truy cập trực tiếp trang tệp của Modbus.org trả HTTP 403 nên sử dụng các bản công khai cùng revision.

- [MODBUS over Serial Line Specification and Implementation Guide V1.02, 20-12-2006](https://www.modbus.org/file/secure/modbusoverserial.pdf), [bản lưu công khai đã đọc](https://raw.githubusercontent.com/epics-modules/modbus/master/docs/source/Modbus_over_serial_line_V1_02.pdf), §§2.1–2.2 tr. 7–8, §2.5.1 tr. 12–15, §6.2.2 tr. 39–41. Broadcast, 11 bit mỗi ký tự, t1.5/t3.5, CRC của 02 07 là 41 12 theo thứ tự truyền.

## Factory I/O Modbus · tra 22-12-2026

- [Modbus TCP/IP Server](https://docs.factoryio.com/manual/drivers/modbus-server/) và [Modbus TCP/IP Client](https://docs.factoryio.com/manual/drivers/modbus-client/), Requirements và Configuration, trang HTML không ghi revision. Chiều sensor và actuator, thiết lập table, offset, 256 digital và 64 register, cổng mặc định, ví dụ scale 100. Không giả định dấu hay quy tắc làm tròn của mọi scene.

## Siemens · tra 22-12-2026

- [S7-200 SMART System Manual V2.4, 03/2019, A5E03822230-AG](https://assets.new.siemens.com/siemens/assets/api/uuid:aa045b50-b9f4-4e46-a4c4-ca882c5f00ec/s7-200-smart-system-manual-en-us.pdf), tr. 67–68, 413, 425. Cú pháp V, timer/counter, truy cập V qua DB1. [TIA Portal V21, GET](https://docs.tia.siemens.cloud/r/en-us/v21/s7-communication-s7-1200-s7-1500-s7-1200-g2/get-read-data-from-a-remote-cpu-s7-1200-s7-1500-s7-1200-g2), Requirements và ví dụ DB với truy cập tuyệt đối.
- [Sharp7 Reference manual](https://snap7.sourceforge.net/sharp7.html) ConnectTo, SetConnectionParams, ReadArea, WriteArea. [Sharp7 trên NuGet](https://www.nuget.org/packages/Sharp7/1.1.84) dùng netstandard2.0. NUSPEC tham chiếu [MIT của fbarresi/Sharp7](https://github.com/fbarresi/Sharp7/blob/master/LICENSE). Phân biệt bản NuGet này với thư viện gốc trên trang Snap7. Đối chiếu [S7Client.cs](https://github.com/fbarresi/Sharp7/blob/master/Sharp7/S7Client.cs), MsgSocket và kiểm chứng trên DLL 1.1.84. Các mã SMART 1Eh/1Fh là hành vi tương thích cũ đã test, chưa có xác nhận wire chính thức cho từng CPU.

## Delta và master serial · tra 22-12-2026

- Modbus Serial Line V1.02 (liên kết ở mục Modbus) §2.5.2 tr. 16–18, §6.2.1. Định dạng ASCII và LRC.
- Delta Electronics [DVP Series PLC Communication Protocol V1.0](https://www.mat.transtechnik.fr/DELTA/documentation/PLC/Communication/DVP_Protocol_V1.0-English.pdf), tr. 6–8, 12–13, bảng tr. 15–17 (C-PLC-A003). FC01/02/03/05/06/15/16, số điểm, địa chỉ theo cột model, X/Y bát phân, D và M có nhiều cửa sổ. Đối chiếu ký hiệu X/Y với [DVP-ES2/EX2/SS2/SA2/SX2/SE Operation Manual, Programming, 01-07-2012](https://www.kalatec.com.br/wp-content/uploads/2019/07/Delta_DVP-ES2_EX2_SS2_SA2_SX2_SE-Program_O_EN_20120701.pdf), trang PDF 47. Dùng bảng đúng dòng cho offset. Một số ví dụ LRC và cột số thập phân của V1.0 không nhất quán, kiểm tra lại với quy tắc LRC và cột hex.
- [AS Series Hardware and Operation Manual AS-0249420-12, 30-05-2022](https://files.deltaacdrives.com/Delta-AS-Series-Users-Manual.pdf) §5.1.1 và B.1, PDF tr. 254 và 648. [AH500 Hardware and Operation Manual AH-0109420-08, 12-04-2023](https://inno-motion.files.svdcdn.com/production/downloads/04.%20Programmable%20Logic%20Controller/02.%20Manual/03.%20AH%20Serie/Manual_Hardware_Operation_AH500.pdf?dm=1741134999) §5.1.1.1 tr. 5-2, B.1 tr. B-2. Các bản manual Delta trên máy chủ phân phối công khai. Cột hex PDU phân theo bảng Modbus, giới hạn thêm theo CPU. Không coi số thứ tự một-based ở cột decimal là địa chỉ trên dây.

- [DVP-PLC Application Manual, Programming](https://cdn.novusautomation.com/downloads/manual%20-%20plc%20application%20-%20english.pdf), bản công khai không xác định revision, tr. 2-4, 2-28, 2-78 và 2-80. Vùng EH, D/M đặc biệt, low word, ASCII/RTU. [DVP-EH Instruction Sheet 5011621601-EHE1, 06-07-2006](https://www.es.co.th/Documents/DVP-EH.PDF), §2.2 COM1/COM2. AS §2.2.1, §5.2.12 và §9.3.1 (PDF 44, 272, 406), AH §2.2.1 và §5.2.12 (tr. 2-4, 2-5 và 5-10) về Ethernet và thứ tự word của D. Đối chiếu ngày 23-12-2026.

## Omron FINS/TCP · tra 23-12-2026

- [CS1W-ETN21, CJ1W-ETN21 Operation Manual, Construction of Applications W421-E1-04](https://files.omron.eu/downloads/latest/manual/en/w421_cj1w-etn21_cs1w-etn21_ethernet_units_-_construction_of_applications_operation_manual_en.pdf?v=1), §7-4-2 tr. 177–179. Node request 0, response 1..254, mã 24h khi trùng node, Frame Send tối đa 2.020 byte tính từ command. Lệnh bộ nhớ và đơn vị theo W342 ở trên.

## EtherNet/IP và CIP · tra 23-12-2026

- ODVA [PUB00123R1 The Common Industrial Protocol and the Family of CIP Networks, 02/2016](https://www.odva.org/wp-content/uploads/2020/06/PUB00123R1_Common-Industrial_Protocol_and_Family_of_CIP_Networks.pdf), §§3.3.11.2–3.3.12.1 tr. 71–72, hình 36–38, context và common packet format. [PUB00213R0 Quick Start for Vendors Handbook, 2008](https://www.odva.org/wp-content/uploads/2020/05/PUB00213R0_EtherNetIP_Developers_Guide.pdf) tr. 23 port. Đối chiếu [bảng encapsulation của SCADA Protocols](https://scadaprotocols.com/ethernet-ip-encapsulation-protocol-explained/) và [tài liệu peer Modbus Logic](https://modbuslogic.com/docs/ethernet-ip-simulator/), mục Encapsulation và CIP services, HTML không ghi revision, cho mã 65h, 66h, 6Fh, version, status 64h và UCMM.
- Omron [W465-E1-14 EtherNet/IP Units Operation Manual](https://files.omron.eu/downloads/latest/manual/en/w465_cs_cj-series_ethernet_ip_units_operation_manual_en.pdf?v=2) §9-1 tr. 272–275 và 280–282, Phụ lục D tr. 580–585. Unconnected Send 52h, 20 06 24 01, tick, padding, EPATH, status và 1Eh. Chỉ dùng phần CIP chung, không gửi wrapper FINS. Rockwell Automation [ENET-UM001E-EN-P, 01/2006](https://www.slac.stanford.edu/grp/lcls/controls/global/hw/users_guides/plc/enet-um001_-en-p.pdf), tr. 5-16 ví dụ backplane, port 1, slot. Giới hạn slot 16 là trần phần mềm, cần đối chiếu số khe thực.
- Rockwell [Logix5000 Data Access 1756-PM020D-EN-P, 06/2016](https://support.rockwellautomation.com/cc/okcsFattachCustom/get/1057724_5), tr. 8, 13–16 và 32. Mẫu logical segment, ANSI, request/response. URL [ấn bản chính](https://literature.rockwellautomation.com/idc/groups/literature/documents/pm/1756-pm020_-en-p.pdf) trả 403, dùng bản Rockwell Support ghi trên.
- [ODVA Getting Started](https://www.odva.org/technology-standards/getting-started/) và [Terms and Order Form](https://www.odva.org/spec-vid-ctsoftware-order-form/), các mục Licensed Vendor, specifications và Vendor ID. Chỉ dùng các tài liệu công khai và vector tự xây dựng. Chưa xác nhận thỏa thuận hay quyền sử dụng công nghệ cho sản phẩm cụ thể. Không tuyên bố đã được cấp phép, certified hay cho phép phân phối sản phẩm. MIT của mã nguồn không thay thế các điều kiện đó.

## Allen-Bradley Logix · tra 23-12-2026

- Rockwell Automation 1756-PM020D-EN-P (link mục EtherNet/IP) tr. 12–17 kiểu, scope, path và thứ tự byte, tr. 18–27 4C/4D/52/53 và ví dụ TotalCount, CartonSize, tr. 31–32 Multiple Service Packet, tr. 35–36, 39–40, 51 template, BOOL và giới hạn cấu trúc. Ưu tiên byte của ví dụ khi chú thích tên không nhất quán.
- [Kepware Allen-Bradley ControlLogix Ethernet Driver Help, 2011](https://ftp.softwaretoolbox.com/demodnld/prod_docs/topserver_help_pdf/v5_6/controllogix_ethernet.pdf), tr. 53 và 55. Program prefix, DATA và LEN của STRING. Đối chiếu [libplctag Tag String Attributes](https://github.com/libplctag/libplctag/wiki/Tag-String-Attributes), mục name, path, use_connected_msg và [gologix](https://pkg.go.dev/github.com/danomagnum/gologix), PathBuilder và STRING 88 byte, tài liệu HTML tham khảo liên thông. Các nguồn này không phải phụ thuộc, không dùng code hay fixture từ các thư viện đó. Chưa xác minh quyền external access từng phiên bản, chỉ bật program scope khi caller xác nhận.

## LS ELECTRIC

Tra cứu 23-12-2026. Chưa biết firmware. [XGT Ethernet Module XGL-EFMTB v3.2 (2020.11)](https://sol.ls-electric.com/uploads/document/16411765512530/XGL-EFMTB_T8_Manual_V3.2_202011_EN.pdf), §7.1.1 tr. 7-1–7-6 cho server XGT, §9.3.1 tr. 9-28 cho NAK và A.1 tr. A-1–A-2 cho XGK/XGI. [XGT FEnet I/F Module v2.21 (2017.09)](https://www.ls-electric.com/upload/customer/download/dbc9c02d-a85b-4708-8fd7-400d81f040c7/User%20Manual_XGT%20FEnet_V2.21.pdf), §8.1–8.2.4 tr. 8-2–8-14 cho block, lệnh ghi, lỗi 1 byte, quy đổi %MX2764 và biến liên tục. [XGB XBL-EMTA v1.2 (2010.09)](https://www.ls-electric.com/upload/customer/download/1376/XGB%20FEnet_English_Manual_V1.2.pdf), §5.2 tr. 5-2–5-7 và A.1 tr. A-1 cho XBC/XEC H.

- Ưu tiên bảng CPU ở tr. 7-2. Ví dụ tr. 7-5/6 ghi XGI nhưng mang A0, BCC 4E ở ví dụ đầu khác tổng 3C của 19 byte. Kiểm tra độc lập tr. 7-6 cho %MB0 với BCC 3F và header trả về từ XGB tr. 5-7 (PLC Info 02 08 cho BCC 26). Cho phép cấu hình byte 19 theo tài liệu module. Chỉ dùng byte thấp của mã NAK theo tr. 7-4, nhận cả cấu trúc lỗi dài 1 và 2 byte. Không suy diễn checksum từ tên model.
- Theo tr. A-1 chọn giới hạn địa chỉ ghi rõ, bao gồm %WW10239 của XEC. Cột dung lượng 10 KB không khớp dải word. Cần FAT biên thực trước khi dùng. Chặn ghi toàn bộ cờ F để giữ quyền bảo thủ.

[XGT Cnet I/F Module XGL-C22B/C42B v3.2 (tệp 2021.11)](https://ssq.ls-electric.com/uploads/document/16411965796160/XGL-C22B_T6_Manual_V3.2_202111_EN.pdf), §7.1–7.2.6 tr. 7-1–7-14, §7.2.8 tr. 7-18 và tr. 7-26. [XGB Cnet I/F v2.0 (2020.12)](https://sol.ls-electric.com/uploads/document/16411757089260/XBL-C21A_T9_Manual_V2.0_202012_EN.pdf), §7.1.1–7.2.4 tr. 7-2–7-15, bảng H ở tr. 7-4. Tra cứu 23-12-2026. Bảng XGT tr. 7-11 có 02 word nhưng hàng hex ghi 04. Chọn số phần tử theo phần giải thích và ví dụ tr. 7-12, đếm byte ở phản hồi đọc. Hai dạng ACK SB tr. 7-13/14 được tách theo cấu hình, không tự suy diễn. Cần kiểm tra địa chỉ bit XGK/XBC trên Cnet vì ví dụ FEnet về bit tuyến tính không xác nhận Cnet.

## Panasonic

Tra cứu 23-12-2026. [MEWTOCOL Communication User’s Manual WUME-MEWCP-03, 2024.4](https://industry.panasonic.eu/storage/custom-upload/Factory%20%26%20Automation/PLC/Manuals/mn_all_plcs_mewtocol_user_pid_en.pdf), §1.1–1.3.8 tr. 1-2–1-14, §3.1 tr. 3-2–3-5. Dùng vector X0, BCC 1D tr. 1-4, trường dữ liệu little endian và cấu trúc RC/WC/RD/WD. Dùng dải station trong tài liệu CPU cho chế độ thường, khác bảng tổng quát 01..32.

- [FP0R ACGM0475V3EN](https://mediap.industry.panasonic.eu/assets/download-files/import/mn_63489_0010_en_fp0r_hardware_europe.pdf), tr. 103, 109–111 và §11.4 tr. 244–246. C14 dùng đầu cuối DT12312 theo cột địa chỉ do số điểm in trong bảng khác với dải. [FP-X ACGM0409V3.1EN](https://mediap.industry.panasonic.eu/assets/download-files/import/mn_fpx_hardware_eu_en.pdf), §6.7.2–3 tr. 193–195 và §11.5 tr. 370–372.
- [FP7 CPU Hardware WUME-FP7CPUH-15, 2024.4](https://industry.panasonic.eu/storage/download-files/import/mn_fp7_cpu_hardware_pid_en.pdf), §8.1 tr. 8-4–8-9 và [FP7 LAN WUME-FP7LAN-09, 2025.1](https://industry.panasonic.eu/storage/download-files/import/mn_fp7_cpu_lan_user_pid_en.pdf), §1.3.2, ch. 3, §5.2.2 tr. 5-3, tr. 5-8–9, 5-19, 5-24. [FP7 COM WUME-FP7COM-01, 2013.3](https://industry.panasonic.eu/storage/download-files/import/mn_fp7_cpu_com_port_communication_japan_en.pdf), tr. 5-2–3 và PDF 99–101. CPS4RE lấy ngưỡng thấp nhất 65536 word theo cấu hình bộ nhớ. CPS3RE giới hạn dưới DT90000 để tránh vùng dùng đặc biệt ở một số biến thể. Cần xác minh phiên bản cổng COM trên CPU và dung lượng thực.

## Inovance

Tra cứu 23-12-2026. Chỉ dùng Modbus chuẩn. Các manual lập trình tiếng Anh của Inovance dưới đây được lưu ở trang nhà phân phối.

- [H3U Series PLC Programming Manual 19010575 A01](https://idea-tech.in/wp-content/uploads/2020/04/INOVANCE-H3U-PLC-MANUAL-ENGLISH-20-4-20.pdf) §3.1 tr. 33–34, §3.7 tr. 42, §9.4.3 tr. 604–610, §9.8.3 tr. 654–655. Tách bit với word, offset bộ đếm C205, X/Y bát phân và hệ thống. Bảng ghi FC16 nêu 120 và ghi chú 123 nên chọn trần nhỏ hơn. [H3U Series User Guide 19010494 A04](https://htg-group.com.vn/wp-content/uploads/2021/05/H3U_User-Guide_EN_A04_19010494.pdf) §1 tr. 5 cho cổng RS485 và Ethernet.
- [H5U and Easy Series Programming and Application Guide A11, 05/2023](https://idea-tech.in/wp-content/uploads/2024/01/INOVANCE-AutoShop-H5U-and-Easy-Series-Programming-and-Application-Guide-ENGLISH-09-01-23.pdf) tr. 59 về D100/D101, §6.5 tr. 242–244 và §7.5 tr. 256. [H5U Series User Guide 19011517 A02](https://portal-file.inovance.com/owfile/ProdDoc/SC/19011517-SC/A02/19011517-SC_A02%E3%80%8AH5U%20Series%20Programmable%20Logic%20Controller%20User%20Guide%E3%80%8B-EN.pdf?response-content-disposition=attachment) §1 PDF tr. 6–8. Chỉ chọn ánh xạ nêu cho H5U.
- [Medium-Sized PLC Programming Software 19010980 A00](https://idea-tech.in/wp-content/uploads/2020/04/INOVANCE-AM400AM600AC800-PLC-SOFTWARE-MANUAL-ENGLISH-20-4-20.pdf) bảng 1-2 tr. 9–10, §§3.4.4–3.4.8 tr. 137–143, §§3.6.3–3.6.6 tr. 152–157. 8192 coil Q, 65536 MW, FC31h..40h là lệnh HMI riêng. [AM600 Hardware Manual 19010853 A00](https://idea-tech.in/wp-content/uploads/2020/04/INOVANCE-AM600-PLC-HARDWARE-MANUAL-ENGLISH-20-4-20.pdf) §2.1.1 bảng tổng quan PDF tr. 14 có dấu x ở AM600-CPU1608TP nhưng bảng interface tr. 28 nêu Modbus trên CN1/CN3 và manual phần mềm bảng 1-2 ghi TCP và serial. Yêu cầu xác nhận firmware và cấu hình slave trên chính thiết bị trước FAT. AM610-CPU1608TP có cả hai trong các bảng.

## Samkoon

Tra cứu 23-12-2026. [Instruction Manual of Samkoon PLC, Shenzhen Samkoon, V1.0.0, 2020](https://www.samkoon.store/wp-content/uploads/2024/01/Samkoon-PLC-Manual.pdf), bảng 1.1.1 tr. 1 cho X/Y bát phân và ngoại lệ FGs-16MR/MT, bảng 2.1.2 tr. 19 cho thanh ghi, bảng 14.1.1–2 tr. 147–148 cho FC, offset thập phân và thứ tự word CV200, phụ lục từ tr. 252 cho thanh ghi hệ thống và số trạm COM. Bảng 14.1.1 không liệt kê X trong nhóm ghi nên chỉ đọc X bằng FC02. Giới hạn M và D theo bảng Modbus, hẹp hơn dải lập trình. Profile bảo vệ cả vùng từ 8000, kể cả địa chỉ chưa rõ quyền.

Tham khảo cấu hình cổng từ nhà phân phối [FGs-32MT-AC](https://thdtech.com.vn/samkoon/plc-samkoon-fgs-32mt-ac) và [FAs-32MT-AC-E](https://factonation.com/products/plc/FAs-32MT-AC-E). Bảng địa chỉ lấy từ manual chung. Cần đối chiếu phiên bản firmware, vai trò slave/server, Unit ID TCP và thứ tự word D trên thiết bị.

## Xinje

Tra cứu 23-12-2026. Hai tài liệu của Wuxi Xinje lưu trên trang nhà phân phối.

- [XD/XL series PLC User manual – Instruction, PD05 20190410 3.5](https://xinje.pl/wp-content/uploads/2021/05/XDXL-instruction-manual.pdf), PDF tr. 49 cho D1/D0, §6-2-3 và §6-2-4 tr. PDF 219–226 cho bảng địa chỉ XD3, XD5, XD5E, số bát phân, RTU, ASCII, khoảng nghỉ ≥10 ms và mẫu FC06 ghi D2. Bảng ghi FC02 không hỗ trợ trên PLC Xinje. X đọc bằng FC01.
- [TCP/IP communication based on Ethernet, PD07 20240223EN 1.4.3](https://xinje.com.my/wp-content/uploads/2025/05/XD-XL-series-PLC-TCPIP-communication-manual.pdf), §3-2-1 đến §3-2-3 tr. 16–24, 33–34 cho server TCP, bảng XD3E và XD5E, module mở rộng và giới hạn lệnh. Dùng bảng địa chỉ và quy tắc bát phân cho X30, tức 0x5000 + 24. Ví dụ 16384 + 24 ở chú thích 7 không khớp bảng. Dùng giới hạn chung của adapter khi thấp hơn giới hạn hãng.

## Schneider Electric

Tra cứu 23-12-2026. [Magelis XBT G/XBT GT Modbus TCP/IP driver 35007091 03](https://download.se.com/doc/35007091K01000/35007091_K01_000_03.pdf), tr. 16 cho 00001+i và 40001+i. [FAQ FA308725](https://www.se.com/us/en/faqs/FA308725/) ngày 05-07-2024 phân biệt bảng bit. [FAQ000209286](https://www.se.com/vn/en/faqs/FAQ000209286/) cập nhật 21-07-2026 cho M221 Unit ID 255, cú pháp IEC và thứ tự word.

| Programming Guide Modicon | Mục và trang dùng cho CPU, vùng, cổng Modbus, Unit ID và offset |
|---|---|
| [M221 EIO0000003297.04, 09/2025](https://download.se.com/files?p_Doc_Ref=EIO0000003297&p_enDocType=User+guide) | tr. 18, 31–33, 100, 103, 126–127, 136–137. 128 bit là trần IOScanner được chọn làm giới hạn ứng dụng |
| [M241 EIO0000003059.11, 10/2026](https://download.se.com/files?p_Doc_Ref=EIO0000003059&p_enDocType=User+guide) | tr. 15, 24–25, 103, 151, 160–162, 168 |
| [M251 EIO0000003089.11, 10/2026](https://download.se.com/files?p_Doc_Ref=EIO0000003089&p_enDocType=User+guide) | tr. 14, 21–22, 85, 133, 142–144, 150 |
| [M262 EIO0000003651.15, 10/2026](https://download.se.com/files?p_Doc_Ref=EIO0000003651&p_enDocType=User+guide) | tr. 17, 43, 130, 188, 200–202, 208 |

Dùng ví dụ offset 2, length 3 đọc %MW2..4. Giới hạn profile ở server thường. Không suy diễn mapping động theo tên model.

## Beckhoff TwinCAT ADS

Tra cứu 23-12-2026. Các mục InfoSys dạng HTML không đánh số trang, phiên bản TwinCAT theo tiêu đề trang.

- [TwinCAT 3, ADS device identification](https://infosys.beckhoff.com/content/1033/tc3_ads_intro/116159883.html) và [Structure AMS/TCP Packet](https://infosys.beckhoff.com/content/1033/tc3_grundlagen/115845259.html). [AMS Header](https://infosys.beckhoff.com/content/1033/tcadscommon/12440283915.html) và [ADS Read Write](https://infosys.beckhoff.com/content/1033/tcadscommon/12440300683.html) cho bố cục peer độc lập.
- [Index-Group/Offset, TwinCAT ADS system services](https://infosys.beckhoff.com/content/1033/tcadscommon/12495372427.html) và [ADS sum command, đọc nhiều biến](https://infosys.beckhoff.com/content/1033/tcadsnetref/12466717579.html). Đối chiếu F003, F005, F006, F008, F009 và F080. [Add Device Notification](https://infosys.beckhoff.com/content/1033/tcadscommon/12440296075.html) và [Device Notification](https://infosys.beckhoff.com/content/1033/tcadscommon/12440299147.html) cho thời gian, mode và bản ghi mẫu. Simulator cũng xử lý F081/F086 mà SDK gửi khi thu hồi tài nguyên.
- [Beckhoff.TwinCAT.Ads 8.0.123](https://www.nuget.org/packages/Beckhoff.TwinCAT.Ads/8.0.123) net8.0, XML của AdsClient, AmsPort.PlcRuntime_851, AdsReservedIndexGroup và NotificationSettings. Đã đọc License.md MIT trong các gói Ads, Ads.Abstractions, Ads.ConfigurationProviders và Ads.Server cùng phiên bản. Có yêu cầu chấp nhận giấy phép NuGet. Không đóng gói phần mềm TwinCAT hay router riêng.
- `dotnet list DBI.Drivers.Beckhoff package --include-transitive` còn có System.Reactive 7.0.0, System.ComponentModel.Composition 8.0.0, System.Diagnostics.EventLog và System.ServiceProcess.ServiceController 8.0.1, Microsoft.Extensions.Configuration cùng Abstractions và Primitives 8.0.0, DependencyInjection.Abstractions 8.0.2, Logging.Abstractions 8.0.3, MIT.

## FATEK FBs

Tra cứu 23-12-2026 trên Resource Hub của FATEK, bản HTML cập nhật 18-11-2026.

- [Hardware Manual, Chapter 1](https://resource.fatek.com/index.php/2026/11/17/fbs-hw-en-001/) bảng FBs-20MC, 12 DI và 8 DO. [Chapter 12](https://resource.fatek.com/index.php/2026/11/17/fbs-hw-en-012/) §12.1, 12.4, 12.6 và 12.8, FATEK chuẩn, FBs-CBE ở chế độ server, cùng nội dung thông điệp serial và TCP.
- [Appendix 1 FATEK Communication Protocol](https://resource.fatek.com/index.php/2026/11/17/fbs-hw-en-101/) §1.2–1.4.2, hình tr. 10–13 cho lệnh 44, 45, 46, 47. Vector độc lập X50..55, Y0..3, R12..14, WY8/WY24. Phản hồi mẫu lệnh 47 ghi FF nhưng LRC theo §1.2 là (02h + 30h + 31h + 34h + 37h + 30h) mod 256 = FEh. Chọn công thức chung, giữ test hồi quy và cần FAT. Lệnh 44/45 dùng 00 cho 256, 46/47 dùng tối đa 40h word.
- [Instruction Manual, Chapter 2](https://resource.fatek.com/index.php/2026/11/17/fbs-ins-en-002/) §2.1 phân vùng, ROR và vùng đặc biệt. [Chapter 5](https://resource.fatek.com/index.php/2026/11/17/fbs-ins-en-005/) §5.1 và 5.3, cặp R1-R0, 32 bit và IEEE 754. Trần địa chỉ ở phụ lục chỉ mô tả định dạng chung, không thay bảng cấp phát FBs.

## Fuji MICREX-SX SPH

Tra cứu 23-12-2026. [Fuji Electric FAQ 1470](https://faq.fujielectric.com/faq/show/1470?site_domain=english) và [danh mục NP1L-ET1](https://www.fujielectric.com/products/drives_inverters/plc/product_series/sph_product_information_computercom_manual.html) xác nhận thiết bị, giao thức, chương trình Expert và Standard. [Hãng liệt kê FEH321d, 10/2026](https://felib.fujielectric.co.jp/M10007/M20024/document_detail/f22f024e-9307-4727-9ac6-2af09431313c?region=en-glb) yêu cầu tài khoản để tải, không suy ra thông số sửa đổi.

- Căn cứ triển khai là [User’s Manual MODBUS_TCP FB for SX-Programmer Expert FEH321b, 09/2018](https://www.fujifactoryautomation.com/datasheet/fujifactoryautomation/FE_8685A4F8.pdf) qua nhà phân phối. §1-1, 1-2-2, 2-1 xác nhận SPH300/2000/3000, NP1L-ET1 V2037+, CPU Ethernet hậu tố E, Expert V3.5.3+. §2-2-5 tr. 2-9..2-14 cho trần request. §2-3-1, 2-3-4 và 2-3-5 tr. 2-19..2-30 cho FB slave _C_emods2, cổng, ID, FC01..06/15/16, địa chỉ do chương trình xử lý.
- Vector độc lập từ sơ đồ trường tr. 2-25..2-30 với trạm 7, offset 100, 2 word 4148h và 0000h, coil 33 và offset cuối 65535. Mã lỗi 83 02 theo Modbus Application Protocol V1.1b3 §7. Các số cụ thể là dữ liệu giả lập của ứng dụng, không phải vùng nhà máy của PLC.

## BACnet/IP

Tra cứu 23-12-2026.

- [ASHRAE 135-1995 Addendum a](https://bacnet.org/wp-content/uploads/sites/4/2022/08/Add-1995-135a.pdf) J.2.11, Original-Unicast-NPDU, 81 0A và độ dài toàn bản tin. [Sample BACnet Messages, 27-10-1998](https://bacnet.org/wp-content/uploads/sites/4/2022/08/Encoding.pdf) tr. 9–14, 20–24, 29–32, 38–40, ReadProperty, RPM, WriteProperty, Error, Reject và Abort. Tái lập các trường APDU trong test Analog Input 1, REAL 46.4, status, units và Binary Output 1 ưu tiên 7. Đổi lớp liên kết thành B/IP và không bật segmented-response-accepted.
- [ASHRAE 135-2008 Addendum h](https://bacnet.org/wp-content/uploads/sites/4/2022/08/Add-135-2008h.pdf) 135-2008h-6, §13.14.2 quy tắc bỏ hai trường khi hủy. [BTL Implementation Guidelines v0.50, 25-04-2022](https://btl.org/wp-content/uploads/sites/3/2022/08/btl_implementation_guideline-1.pdf) §§5.7, 7.1, 7.20, 7.24–25, 8.5–6 về APDU, phản hồi từng thuộc tính, lifetime và priority 6. [Chipkin SubscribeCOV](https://docs.chipkin.com/protocols/bacnet/services/subscribe-cov/) và [UnconfirmedCOVNotification](https://docs.chipkin.com/protocols/bacnet/services/unconfirmed-cov-notification/), các mục How It Works, bản web không đánh trang.
- Codec đối chiếu độc lập [BACnet 4.0.0](https://www.nuget.org/packages/BACnet/4.0.0), net8.0 MIT. Simulator dùng APDU và Services của thư viện cho request, ACK, error và COV qua UDP loopback riêng. Phụ thuộc bắc cầu Microsoft.Extensions.Logging.Abstractions 8.0.3 và DependencyInjection.Abstractions 8.0.2 MIT. Không thêm ba package này vào client BACnet.

## MQTT 3.1.1 và 5

Tra cứu 23-12-2026.

- OASIS [MQTT 3.1.1, 29-10-2014](https://docs.oasis-open.org/mqtt/mqtt/v3.1.1/os/mqtt-v3.1.1-os.html) và [MQTT 5.0, 07-03-2019](https://docs.oasis-open.org/mqtt/mqtt/v5.0/os/mqtt-v5.0-os.html), §§1.5, 2.1–2.2, 3.1–3.9, 3.14, 4.1–4.4 và 4.7. Vector TCP cho ClientId A, topic s, packet ID 1/42, DUP, PUBREL, CONNACK, SUBACK, PUBREC lỗi và PUBCOMP 0x92. Phiên mới không phát lại lệnh cũ, xem giới hạn lưu phiên trong hướng dẫn.
- [MQTTnet](https://www.nuget.org/packages/MQTTnet/5.2.0.1603) và [MQTTnet.Server](https://www.nuget.org/packages/MQTTnet.Server/5.2.0.1603) 5.2.0.1603, net8.0, MIT. Client không kéo thêm package. Server chỉ phụ thuộc MQTTnet cùng phiên bản ở test và sample. Đối chiếu [PublishExactlyOnce](https://github.com/dotnet/MQTTnet/blob/14463d1ef9f1f119514185c1832905b91bff827d/Source/MQTTnet/MqttClient.cs#L762-L773) và [thứ tự xử lý subscription](https://github.com/dotnet/MQTTnet/blob/14463d1ef9f1f119514185c1832905b91bff827d/Source/MQTTnet.Server/Internal/MqttClientSubscriptionsManager.cs#L174-L182). Chặn PUBREL sau PUBREC ≥ 0x80, gửi filter theo QoS giảm dần và kiểm tra từng SUBACK. [TLS trust tùy client trên .NET 8](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.x509chainpolicy.customtruststore?view=net-8.0).

## FANUC 0i-D và 0i-F

Tra cứu 23-12-2026. [FOCAS2 Library, FANUC America](https://www.fanucamerica.com/products/software/cnc/focas2-library), mục Overview xác định Windows và Ethernet. Tài liệu web dưới đây do Inventcom cung cấp, không có số trang hoặc revision riêng từng hàm. Chưa đối chiếu bản SDK được cấp phép tại máy đích.

- [FANUC FOCAS 1/2 Library CD A02B-0207-K737, 4.15 (2018)](https://www.inventcom.net/support/fanuc/focas-library-cd), các mục Contents, CNC/PMC Data window library 32/64 bit, Installation và Redistributable software. Cần điều khoản đi cùng bản SDK thực tế. Không phân phối lại thành phần FANUC. [Windows Data Types](https://learn.microsoft.com/en-us/windows/win32/winprog/windows-data-types) cho WINAPI và LONG, [NativeLibrary.Load](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.nativelibrary.load?view=net-8.0) cho nạp thư viện.
- [Library handle](https://www.inventcom.net/fanuc-focas-library/general/handle), [cnc_allclibhndl3](https://www.inventcom.net/fanuc-focas-library/handle/cnc_allclibhndl3), [cnc_freelibhndl](https://www.inventcom.net/fanuc-focas-library/handle/cnc_freelibhndl) và [Return status](https://www.inventcom.net/fanuc-focas-library/general/errcode). Một thread sở hữu handle, timeout nguyên giây, lỗi Ethernet và thu hồi sau mất kết nối.
- [cnc_sysinfo](https://www.inventcom.net/fanuc-focas-library/misc/cnc_sysinfo), [cnc_statinfo](https://www.inventcom.net/fanuc-focas-library/misc/cnc_statinfo), [cnc_actf](https://www.inventcom.net/fanuc-focas-library/position/cnc_actf) và [cnc_acts](https://www.inventcom.net/fanuc-focas-library/position/cnc_acts), các mục Declaration, Arguments, Available CNC và Example. Chọn ODBSYS 18 byte, ODBST 9 short cho 0i-D/F, ODBACT 8 byte với long Windows tại offset 4. Không sử dụng layout Series 15. Vector mô phỏng M/T và F=1200, S=2470. Kiểm tra native bổ sung dùng runtime pack .NET 8.0.34 MIT x86/x64 chỉ trong thư mục test.


## Đóng gói .NET 8

Tra cứu 23-12-2026. [Danh mục RID](https://learn.microsoft.com/en-us/dotnet/core/rid-catalog), [giải dependency của NuGet](https://learn.microsoft.com/en-us/nuget/concepts/dependency-resolution) và [dotnet pack](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-pack). Chọn assets từ target net8.0/RID của project.assets.json thay vì quét thư mục bin. Đọc metadata, license và notice trong từng nupkg đã restore. Với khai báo [MIT](https://licenses.nuget.org/MIT) không có file license, sinh thông báo từ copyright của package. Với [Sharp7 1.1.84](https://www.nuget.org/packages/Sharp7/1.1.84) dùng [licenseUrl trong nuspec](https://raw.githubusercontent.com/fbarresi/Sharp7/master/LICENSE) và thông báo năm 2018. Các file license của Beckhoff, OPC Foundation, BitFaster và MQTTnet được giữ nguyên và đối chiếu SHA-256 tại bước đóng gói.
