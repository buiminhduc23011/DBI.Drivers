# Lộ trình và tiêu chí nghiệm thu

Mỗi dòng chỉ áp dụng cho CPU, module, giao thức và lệnh có bằng chứng. Firmware chưa xác nhận nếu không ghi riêng. [Nguồn](protocol-sources.md) và [nhật ký](progress.md) ghi căn cứ, kết quả chạy và hạn chế. Không tự suy từ enum, tên dòng máy hay ví dụ của giao thức khác.

| Pha | Phạm vi cần xác minh | Trạng thái hiện tại |
| --- | --- | --- |
| 1 | [Core](drivers/core.md), [FX5U](drivers/mitsubishi.md) Ethernet tích hợp 3E TCP binary 0401/1401 bit và word, [0403 cấp thấp](drivers/mcprotocol.md) | Đã kiểm thử mô phỏng |
| 1 | [FX3U-ENET-ADP 1E, FX5U ASCII TCP và binary UDP, Q03UDVCPU, L02CPU và R04CPU với module rời 3E/4E binary TCP](drivers/mitsubishi.md) | Đã kiểm thử mô phỏng |
| 2 | [KV-3000 + LE20V, KV-5000, KV-7500, KV-8000 Host Link TCP và MC theo bảng do caller cấp](drivers/keyence.md) | Đã kiểm thử mô phỏng |
| 2 | KV, bản đồ MC mặc định từng model | Bị chặn, thiếu bảng mã tương ứng module |
| 2 | [OPC UA Binary](drivers/opcua.md) Browse, Read/Write, subscription và phục hồi | Đã kiểm thử mô phỏng |
| Bổ sung | [Factory I/O Web API](drivers/factoryio.md) danh mục, đọc và ghi tag | Đã kiểm thử mô phỏng |
| Bổ sung | [Factory I/O Modbus TCP cả hai vai trò](drivers/factoryio.modbus.md) | Đã kiểm thử mô phỏng |
| 3 | [Omron FINS/TCP](drivers/omron.md) | Đã kiểm thử mô phỏng |
| 3 | [Modbus TCP/RTU/ASCII master](drivers/modbus.md) và DeltaClient DVP/AS (RTU ở mức raw) | Đã kiểm thử mô phỏng |
| 3 | [Siemens Sharp7](drivers/siemens.md) TSAP, rack/slot, DB, V và C/T SMART | Đã kiểm thử mô phỏng |
| 3 | [CS1W-ETN21, CJ1W-ETN21 FINS/UDP 0101 và 0102](drivers/omron.fins.md) | Đã kiểm thử mô phỏng |
| 3 | [Omron FINS Host Link trực tiếp FA](drivers/omron.fins.md) | Đã kiểm thử mô phỏng |
| 3 | [Modbus TCP, RTU và ASCII adapter](drivers/modbus.profiles.md) ánh xạ PDU và batch | Đã kiểm thử mô phỏng |
| 3 | [Modbus TCP Server và store](drivers/modbus.server.md) FC01–06, 15, 16 | Đã kiểm thử mô phỏng |
| 3 | [Modbus RTU Slave](drivers/modbus.server.md) và broadcast | Đã kiểm thử mô phỏng |
| 3 | [Delta EH, AS228T-A và AHCPU500/510/520/530-EN](drivers/delta.plc.md) | Đã kiểm thử mô phỏng |
| 4 | [EtherNet/IP Explicit Messaging UCMM](drivers/ethernetip.md) | Đã kiểm thử mô phỏng |
| 4 | [CompactLogix 5069 và ControlLogix 1756](drivers/allenbradley.md) tag, MSP và phân đoạn | Đã kiểm thử mô phỏng |
| 4 | [XGT FEnet TCP XGK, XGI, XGB](drivers/ls.md) | Đã kiểm thử mô phỏng |
| 4 | [XGT Cnet XGK, XGI, XGB](drivers/ls.md#cnet-serial) | Đã kiểm thử mô phỏng |
| 5 | [Panasonic FP0R, FP-X, FP7 MEWTOCOL-COM](drivers/panasonic.md) | Đã kiểm thử mô phỏng |
| 5 | [Inovance H3U, H5U, AM600 và AM610](drivers/inovance.md) qua Modbus | Đã kiểm thử mô phỏng |
| Bổ sung | [Samkoon FGs-16MR, FGs-16MT, FGs-32MT và FAs-32MT-AC-E](drivers/samkoon.md) qua Modbus | Đã kiểm thử mô phỏng |
| Bổ sung | [Xinje XD3, XD5, XD3E và XD5E](drivers/xinje.md) qua Modbus | Đã kiểm thử mô phỏng |
| 5 | [Schneider Modicon M221, M241, M251, M262](drivers/schneider.md) qua Modbus | Đã kiểm thử mô phỏng |
| 5 | [Beckhoff TwinCAT 3 ADS](drivers/beckhoff.md) | Đã kiểm thử mô phỏng |
| 5 | [FATEK FBs-20MC, FBs-CBE và serial](drivers/fatek.md) | Đã kiểm thử mô phỏng |
| 5 | [Fuji MICREX-SX SPH, NP1L-ET1 và CPU E](drivers/fuji.md) qua Modbus TCP | Đã kiểm thử mô phỏng |
| 5 | [BACnet/IP trực tiếp, RPM, COV và priority](drivers/bacnet.md) | Đã kiểm thử mô phỏng |
| 5 | [MQTT 3.1.1 và 5, TLS, QoS 0..2 và phiên](drivers/mqtt.md) | Đã kiểm thử mô phỏng |
| 5 | [FANUC 0i-D/F FOCAS2 M/T một path, chỉ đọc](drivers/fanuc.md) | Đã kiểm thử mô phỏng, cả ABI x86/x64 |
| 5 | FANUC, chạy SDK chính hãng | Bị chặn, cần SDK được cấp phép và môi trường CNC được duyệt |

## Mức bằng chứng

- **Chưa triển khai** khi chưa có đường chạy.
- **Đã có code** khi có chức năng chạy được nhưng thiếu kiểm thử tương ứng.
- **Đã kiểm thử mô phỏng** khi có kiểm thử bằng vector độc lập hoặc peer giả. Xem giới hạn theo từng chức năng.
- **Đã xác minh phần cứng** cần biên bản FAT cho đúng phiên bản CPU, module, firmware và cấu hình.
- **Bị chặn** ghi cụ thể tài liệu, SDK, quyền hoặc điều kiện cần bổ sung.

## Checklist FAT chỉ thực hiện khi được phép

1. Dùng mạng thử tách biệt, sao lưu cấu hình, xác nhận model, firmware, chế độ, quyền ghi, địa chỉ thử và đường truyền.
2. So sánh mẫu đọc với phần mềm hãng cho từng radix, mép vùng, từng byte, dấu, số thực và chuỗi. Ghi lại giới hạn PDU, độ trễ và tốc độ polling.
3. Chỉ ghi vùng thử đã cô lập. Kiểm tra đọc lại và vùng bên cạnh, đối soát thủ công khi mất xác nhận. Không kích đầu ra sản xuất.
4. Kiểm tra từ chối quyền, ngắt đường truyền, khôi phục, dữ liệu cũ và đóng phiên khi có lệnh đang chờ.
5. Khôi phục dữ liệu thử, lưu kết quả đã ẩn thông tin nhạy cảm và xác nhận của người phụ trách. Không chạy FAT trong bộ test mặc định.
