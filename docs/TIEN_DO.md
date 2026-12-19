# Tiến độ dự án ChatHoTro (Đề tài 16)

## Mục tiêu tổng quát
Hệ thống chat hỗ trợ trực tuyến phân tán bằng C#, ASP.NET Core Minimal API, SignalR, SQL Server, RabbitMQ và Worker Service, chạy bằng Docker Compose; tập trung hỗ trợ khách hàng đặt hàng và xử lý đơn hàng trên sàn thương mại điện tử (tra cứu trạng thái đơn, đổi địa chỉ nhận hàng, lỗi thanh toán, mã giảm giá, v.v.). Hệ thống giữ hai vai trò `Customer`/`Agent` và vòng đời hội thoại `Waiting` -> `Active` -> `Closed`.

## Danh sách đầu việc (Checklist)
- [x] Giai đoạn 1: `Contracts` (`Models.cs`: ConversationStatus, ParticipantRole, DTOs Conversation/Participant/Message, MessageSentEvent, ConversationClosedEvent)
- [x] Giai đoạn 2: `ChatApi` - EF Core SQL Server + 5 Minimal API (`POST /conversations`, `GET /conversations`, `GET /conversations/{id}`, `GET /conversations/{id}/messages`, `POST /conversations/{id}/close`)
- [x] Giai đoạn 3: `ChatApi` - SignalR Hub (`/hubs/chat`) phân nhóm theo phiên, join/send/close realtime + publish RabbitMQ
- [x] Giai đoạn 4: `HistoryWorker` - Consume RabbitMQ, lưu/cập nhật lịch sử hội thoại, idempotent & ack/nack phục hồi khi dừng/bật lại
- [x] Giai đoạn 5: `client-web` (Customer & Agent) + `Dockerfile` từng service + `docker-compose.yml` + `.env.example`
- [x] Giai đoạn 6: `README.md`, khung báo cáo BTL và kiểm thử build/chạy tổng thể

## Nhật ký hiện tại
- Giai đoạn đang làm: Hoàn tất Giai đoạn 6/6.
- Việc vừa hoàn thành: Viết `README.md` hướng dẫn hệ thống, kiến trúc, API/SignalR, cấu hình Compose và demo; tạo khung báo cáo BTL tại `docs/BAO_CAO_BTL.md`; đối chiếu tài liệu với mã nguồn hiện tại.
- Kết quả kiểm thử thực tế: `dotnet build ChatHoTro.slnx` thành công (0 warning, 0 error); `docker compose config --quiet` thành công (exit code 0).
- Vấn đề / lưu ý: Chưa chạy `docker compose build` hoặc kiểm thử tích hợp container vì Docker CLI không kết nối được Docker Engine (`dockerDesktopLinuxEngine` pipe không tồn tại). Chưa xác nhận runtime SQL Server/RabbitMQ. Cấu hình có thể ghi đè bằng `ConnectionStrings__DefaultConnection`, các biến `RabbitMQ__*` và `Cors__AllowedOrigins__*`.