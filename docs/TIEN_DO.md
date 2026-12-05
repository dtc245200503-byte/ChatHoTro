# Tiến độ dự án ChatHoTro (Đề tài 16)

## Mục tiêu tổng quát
Hệ thống chat hỗ trợ trực tuyến phân tán bằng C#, ASP.NET Core Minimal API, SignalR, SQL Server, RabbitMQ và Worker Service, chạy bằng Docker Compose; tập trung hỗ trợ khách hàng đặt hàng và xử lý đơn hàng trên sàn thương mại điện tử (tra cứu trạng thái đơn, đổi địa chỉ nhận hàng, lỗi thanh toán, mã giảm giá, v.v.). Hệ thống giữ hai vai trò `Customer`/`Agent` và vòng đời hội thoại `Waiting` -> `Active` -> `Closed`.

## Danh sách đầu việc (Checklist)
- [x] Giai đoạn 1: `Contracts` (`Models.cs`: ConversationStatus, ParticipantRole, DTOs Conversation/Participant/Message, MessageSentEvent, ConversationClosedEvent)
- [x] Giai đoạn 2: `ChatApi` - EF Core SQL Server + 5 Minimal API (`POST /conversations`, `GET /conversations`, `GET /conversations/{id}`, `GET /conversations/{id}/messages`, `POST /conversations/{id}/close`)
- [x] Giai đoạn 3: `ChatApi` - SignalR Hub (`/hubs/chat`) phân nhóm theo phiên, join/send/close realtime + publish RabbitMQ
- [x] Giai đoạn 4: `HistoryWorker` - Consume RabbitMQ, lưu/cập nhật lịch sử hội thoại, idempotent & ack/nack phục hồi khi dừng/bật lại
- [ ] Giai đoạn 5: `client-web` (Customer & Agent) + `Dockerfile` từng service + `docker-compose.yml` + `.env.example`
- [ ] Giai đoạn 6: `README.md`, khung báo cáo BTL và kiểm thử build/chạy tổng thể

## Nhật ký hiện tại
- Giai đoạn đang làm: Giai đoạn 5 - `client-web`, Dockerfile từng service, Docker Compose và `.env.example`
- Việc vừa hoàn thành: Hoàn thành Giai đoạn 4: `HistoryWorker` consume `message.sent`/`conversation.closed`, lưu lịch sử hội thoại và `ProcessedEvents` idempotent trong transaction; ack/nack, retry DB lúc khởi động và tự kết nối lại RabbitMQ; build toàn solution thành công (0 warning, 0 error)
- Vấn đề / lưu ý đang gặp: Chưa kiểm thử tích hợp với RabbitMQ/SQL Server đang chạy theo yêu cầu môi trường; có thể ghi đè cấu hình bằng `ConnectionStrings__DefaultConnection` và các biến `RabbitMQ__*`.