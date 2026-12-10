# Tiến độ dự án ChatHoTro (Đề tài 16)

## Mục tiêu tổng quát
Hệ thống chat hỗ trợ trực tuyến phân tán bằng C#, ASP.NET Core Minimal API, SignalR, SQL Server, RabbitMQ và Worker Service, chạy bằng Docker Compose; tập trung hỗ trợ khách hàng đặt hàng và xử lý đơn hàng trên sàn thương mại điện tử (tra cứu trạng thái đơn, đổi địa chỉ nhận hàng, lỗi thanh toán, mã giảm giá, v.v.). Hệ thống giữ hai vai trò `Customer`/`Agent` và vòng đời hội thoại `Waiting` -> `Active` -> `Closed`.

## Danh sách đầu việc (Checklist)
- [x] Giai đoạn 1: `Contracts` (`Models.cs`: ConversationStatus, ParticipantRole, DTOs Conversation/Participant/Message, MessageSentEvent, ConversationClosedEvent)
- [x] Giai đoạn 2: `ChatApi` - EF Core SQL Server + 5 Minimal API (`POST /conversations`, `GET /conversations`, `GET /conversations/{id}`, `GET /conversations/{id}/messages`, `POST /conversations/{id}/close`)
- [x] Giai đoạn 3: `ChatApi` - SignalR Hub (`/hubs/chat`) phân nhóm theo phiên, join/send/close realtime + publish RabbitMQ
- [x] Giai đoạn 4: `HistoryWorker` - Consume RabbitMQ, lưu/cập nhật lịch sử hội thoại, idempotent & ack/nack phục hồi khi dừng/bật lại
- [x] Giai đoạn 5: `client-web` (Customer & Agent) + `Dockerfile` từng service + `docker-compose.yml` + `.env.example`
- [ ] Giai đoạn 6: `README.md`, khung báo cáo BTL và kiểm thử build/chạy tổng thể

## Nhật ký hiện tại
- Giai đoạn đang làm: Giai đoạn 6 - `README.md`, khung báo cáo BTL và kiểm thử build/chạy tổng thể
- Việc vừa hoàn thành: Hoàn thành Giai đoạn 5: giao diện `client-web` cho Customer/Agent và demo song song, chat SignalR realtime, trạng thái Waiting/Active/Closed và tải lịch sử; cấu hình CORS theo origin; Dockerfile cho ba service, Compose có healthcheck/dependency/volume và `.env.example`; `dotnet build ChatHoTro.slnx` thành công (0 warning, 0 error)
- Vấn đề / lưu ý đang gặp: Chưa build/chạy Docker Compose hoặc kiểm thử tích hợp SQL Server/RabbitMQ; theo giới hạn Smart App Control, chỉ build solution trên host Windows và để kiểm thử container cho môi trường Linux. Có thể ghi đè cấu hình bằng `ConnectionStrings__DefaultConnection`, các biến `RabbitMQ__*` và `Cors__AllowedOrigins__*`.