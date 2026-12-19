# ChatHoTro — Đề tài 16

ChatHoTro là hệ thống chat hỗ trợ khách hàng đặt hàng và xử lý đơn trên sàn thương mại điện tử. Khách hàng có thể hỏi về trạng thái đơn, đổi địa chỉ nhận hàng, lỗi thanh toán, mã giảm giá hoặc vấn đề khác; nhân viên chăm sóc khách hàng tiếp nhận và trao đổi trực tuyến.

Hai vai trò của hệ thống là `Customer` và `Agent`. Một hội thoại bắt đầu ở `Waiting`, chuyển sang `Active` khi `Agent` tham gia, rồi kết thúc ở `Closed`. Bản demo web có thể hiển thị đồng thời hai góc nhìn để trình diễn luồng này.

## Kiến trúc

```mermaid
flowchart LR
    Web["client-web<br/>HTML/CSS/JavaScript"]
    Api["ChatApi<br/>ASP.NET Core Minimal API<br/>SignalR Hub"]
    Sql[("SQL Server<br/>Conversations, Participants,<br/>Messages + history projection")]
    Rmq[["RabbitMQ<br/>topic exchange / durable queue"]]
    Worker["HistoryWorker<br/>RabbitMQ consumer"]

    Web <-->|"REST + SignalR realtime"| Api
    Api <-->|"EF Core"| Sql
    Api -->|"MessageSentEvent / ConversationClosedEvent"| Rmq
    Rmq -->|"manual ack/nack"| Worker
    Worker <-->|"EF Core + idempotent transaction"| Sql
```

`ChatApi` lưu phiên, người tham gia và transcript trong SQL Server. Tín hiệu nghiệp vụ được gửi qua RabbitMQ để `HistoryWorker` cập nhật bảng tổng hợp lịch sử độc lập. `ConversationHistories` là bản tổng hợp (trạng thái, số tin nhắn, tin nhắn cuối và thời điểm); transcript đầy đủ nằm trong `Messages` và được đọc qua API. Tin nhắn mở đầu do REST tạo được lưu vào `Messages`; sự kiện RabbitMQ được phát cho tin nhắn gửi qua SignalR và khi phiên đóng. Vì event hiện tại không mang nội dung tin nhắn mở đầu, `MessageCount` của Worker chỉ đếm message event nhận qua Hub; các cột `OrderCode` và `Subject` trong projection hiện chưa được điền từ event.

## Cấu trúc dự án và công nghệ

```text
ChatHoTro.slnx
src/
  Contracts/                 DTO, enum và event dùng chung
  ChatApi/
    Data/                    EF Core DbContext, entity, migration
    Endpoints/               ConversationEndpoints (Minimal API)
    Hubs/                    ChatHub (SignalR)
    Services/                ConversationService, RabbitMqPublisher
    Dockerfile
  HistoryWorker/
    Data/                    HistoryDbContext, ConversationHistory,
                              ProcessedEvent
    Services/                HistoryEventProcessor, RabbitMqOptions
    Worker.cs                RabbitMQ consumer và ack/nack
    Dockerfile
client-web/                   Giao diện Customer/Agent, Nginx, Dockerfile
docs/
  BAO_CAO_BTL.md
  TIEN_DO.md
docker-compose.yml
.env.example
```

- .NET `net11.0`; solution gồm `Contracts`, `ChatApi` và `HistoryWorker`.
- ASP.NET Core Minimal API, SignalR, EF Core SQL Server provider và SQL Server 2022.
- RabbitMQ 4 với RabbitMQ.Client; `HistoryWorker` là .NET Worker Service.
- Frontend HTML/CSS/JavaScript tĩnh, phục vụ bởi Nginx; SignalR browser client được tải từ jsDelivr.
- Docker Compose điều phối SQL Server, RabbitMQ, API, Worker và frontend. Dockerfile của API và Worker dùng multi-stage build; frontend dùng image Nginx.

## Chạy nhanh bằng Docker Compose

Yêu cầu: Docker Desktop (Linux containers) hoặc Docker Engine với Docker Compose v2.

1. Tạo file `.env` từ mẫu:

   ```powershell
   Copy-Item .env.example .env
   ```

   Trên Linux/macOS có thể dùng `cp .env.example .env`.
2. Sửa các mật khẩu `SQL_SA_PASSWORD` và `RABBITMQ_PASSWORD` trong `.env` trước khi chạy. Các giá trị mẫu chỉ dành cho phát triển cục bộ.
3. Build và khởi động toàn bộ dịch vụ:

   ```sh
   docker compose up -d --build
   ```
4. Kiểm tra trạng thái và log:

   ```sh
   docker compose ps
   docker compose logs -f chat-api history-worker
   ```

   API readiness: <http://localhost:8081/> (trả JSON `{"service":"ChatApi","status":"ready"}` khi API sẵn sàng). Trang demo: <http://localhost:8080/>. RabbitMQ Management UI: <http://localhost:15672/>; đăng nhập bằng `RABBITMQ_USER` và `RABBITMQ_PASSWORD` trong `.env`.
5. Dừng các dịch vụ:

   ```sh
   docker compose down
   ```

   Lệnh này giữ dữ liệu trong named volumes. Chỉ dùng `docker compose down -v` khi chủ động muốn xóa dữ liệu SQL Server và RabbitMQ.

Các cổng host mặc định: `client-web` 8080, `ChatApi` 8081, SQL Server 1433, RabbitMQ AMQP 5672 và Management UI 15672. Có thể đổi các cổng host và URL frontend trong `.env`; cổng nội bộ giữa các container được cấu hình trong Compose.

## REST API

Năm endpoint nghiệp vụ được ánh xạ trong `ConversationEndpoints`:

| Phương thức và đường dẫn | Ý nghĩa |
|---|---|
| `POST /conversations` | Tạo hội thoại `Waiting`, thêm khách hàng và tùy chọn mã đơn, chủ đề, tin nhắn mở đầu. Trả `201 Created` cùng `ConversationDto`. |
| `GET /conversations` | Liệt kê hội thoại; có thể lọc bằng `?status=Waiting`, `?status=Active` hoặc `?status=Closed`. |
| `GET /conversations/{id}` | Lấy hội thoại và danh sách người tham gia; `404` nếu không tồn tại. |
| `GET /conversations/{id}/messages` | Lấy transcript theo thứ tự thời gian; `404` nếu hội thoại không tồn tại. |
| `POST /conversations/{id}/close` | Đóng hội thoại; phát `ConversationClosed` qua Hub và `ConversationClosedEvent` qua RabbitMQ khi trạng thái vừa chuyển sang `Closed`. |

Ví dụ tạo phiên:

```sh
curl -X POST http://localhost:8081/conversations \
  -H "Content-Type: application/json" \
  -d '{
    "customerExternalId": "customer-104",
    "customerName": "Nguyen Minh Anh",
    "orderCode": "DH-2026-1048",
    "subject": "Lỗi thanh toán",
    "initialMessage": "Tôi đã bị trừ tiền nhưng đơn chưa xác nhận."
  }'
```

Các trường `CustomerExternalId` và `CustomerName` là bắt buộc. Giới hạn độ dài: mã khách 128, tên 200, mã đơn 64, chủ đề 200 và nội dung tin nhắn 4000 ký tự. Enum trong JSON được biểu diễn bằng chuỗi.

Ngoài năm route nghiệp vụ, `GET /` là readiness endpoint. OpenAPI được bật trong môi trường Development.

## SignalR

Hub được ánh xạ tại `http://localhost:8081/hubs/chat`. Client tham gia group `conversation-{conversationId}`.

**Client gọi các method thực tế trong `ChatHub`:**

- `JoinConversation(conversationId, participantName, role)` — thêm/cập nhật participant, đưa kết nối vào group; khi `role` là `Agent` và trạng thái `Waiting`, hội thoại được chuyển sang `Active`. `role` là `Customer` hoặc `Agent`.
- `SendMessage(conversationId, senderName, senderRole, content)` — kiểm tra participant đã join, lưu tin nhắn vào SQL Server, phát cho group và publish `MessageSentEvent`.
- `CloseConversation(conversationId)` — đóng phiên đã tham gia, phát sự kiện tới group và publish `ConversationClosedEvent`. Ngoài ra có thể đóng bằng endpoint REST ở trên.

**Server phát các event tới client:**

- `ParticipantJoined(ParticipantDto)`
- `ConversationUpdated(ConversationDto)`
- `ReceiveMessage(MessageDto)`
- `ConversationClosed(ConversationDto)`

## RabbitMQ và tính bền vững lịch sử

Mặc định publisher khai báo durable topic exchange `chathotro.events` và durable queue `chathotro.history`. Các routing key được dùng là `message.sent` cho `MessageSentEvent` và `conversation.closed` cho `ConversationClosedEvent`. Message được publish ở chế độ persistent. `HistoryWorker` nhận message với manual acknowledgement:

- Sau khi xử lý thành công, Worker `ack`; lỗi dữ liệu/JSON không hợp lệ bị `nack` không requeue; lỗi xử lý khác được `nack` requeue.
- Khi Worker tạm dừng nhưng RabbitMQ còn hoạt động, queue durable giữ message để xử lý sau khi Worker chạy lại.
- `ProcessedEvents.EventId` là khóa chính. `HistoryEventProcessor` kiểm tra EventId và cập nhật `ConversationHistories` cùng transaction `Serializable`; giao lại cùng event sẽ không tăng số tin nhắn hay áp dụng cập nhật lần nữa.
- EF Core SQL Server bật retry khi lỗi tạm thời. Worker tự kết nối lại RabbitMQ sau khi mất kết nối.

Nếu RabbitMQ ngừng hoạt động đúng lúc `ChatApi` publish, publisher thử tối đa ba lần; nếu vẫn thất bại, lỗi được ghi log nhưng thao tác API/chat vẫn tiếp tục. Vì vậy, cơ chế hàng đợi bù cho thời gian Worker ngừng không đồng nghĩa với bảo đảm publish khi broker không khả dụng tại thời điểm gửi.

## Kịch bản kiểm thử/demo

1. Mở <http://localhost:8080/> ở chế độ **Demo song song**. Tạo phiên từ phía `Customer`, nhập tên, mã đơn, chọn ví dụ “Thay đổi địa chỉ nhận hàng” hoặc “Lỗi thanh toán”, rồi gửi nội dung mở đầu. Ghi lại UUID phiên và xác nhận trạng thái `Waiting`.
2. Từ hàng đợi Agent, làm mới danh sách và mở phiên vừa tạo. `Agent` join bằng `JoinConversation`; xác nhận trạng thái chuyển `Waiting` → `Active`.
3. Gửi một tin nhắn từ mỗi vai trò. Xác nhận `ReceiveMessage` hiển thị ở cả hai phía. Lấy lịch sử transcript bằng `GET /conversations/{id}/messages`.
4. Để kiểm tra hàng đợi khi Worker dừng: chạy `docker compose stop history-worker`, gửi thêm tin nhắn và đóng phiên khi RabbitMQ vẫn hoạt động. Trong RabbitMQ Management UI, quan sát message chờ trong queue `chathotro.history`; chạy `docker compose start history-worker` và xác nhận queue được tiêu thụ, các EventId xuất hiện trong `ProcessedEvents` và bản ghi tương ứng được cập nhật trong `ConversationHistories`. Worker chỉ log lúc bắt đầu consume, lỗi và trường hợp duplicate; thành công thông thường không có log riêng.
5. Kiểm tra idempotency: trong RabbitMQ Management UI, mở exchange `chathotro.events`, chọn **Publish message**, gửi lại nguyên payload của một event đã xử lý với routing key tương ứng (`message.sent` hoặc `conversation.closed`). Xem log `Acknowledged duplicate RabbitMQ event`; xác nhận `MessageCount` và `LastMessage` trong `ConversationHistories` không bị áp dụng lần thứ hai. `EventId` phải được giữ nguyên từ payload gốc.
6. Gọi `GET /conversations/{id}` để kiểm tra trạng thái `Closed`; gọi `GET /conversations/{id}/messages` để kiểm tra transcript. Worker chỉ lưu bản tổng hợp hội thoại, không lưu bản sao từng message.

Có thể kiểm tra log dịch vụ bằng `docker compose logs -f chat-api history-worker rabbitmq`. Để xác nhận dữ liệu tổng hợp, truy vấn bảng `ConversationHistories` và `ProcessedEvents` trong database `${SQL_DATABASE}` bằng công cụ SQL Server; Compose không cung cấp REST endpoint đọc hai bảng này.

## Cấu hình

`docker-compose.yml` đọc biến môi trường từ `.env`. Các biến chính gồm:

| Biến | Mặc định | Chức năng |
|---|---|---|
| `SQL_SA_PASSWORD`, `SQL_DATABASE`, `SQL_SERVER_PORT` | `ChangeMe_Strong123!`, `ChatHoTro`, `1433` | Tài khoản và database SQL Server |
| `RABBITMQ_USER`, `RABBITMQ_PASSWORD` | `chathotro`, `ChangeMe_Rabbit123!` | Tài khoản RabbitMQ |
| `RABBITMQ_PORT`, `RABBITMQ_MANAGEMENT_PORT` | `5672`, `15672` | Cổng AMQP và giao diện quản trị |
| `RABBITMQ_EXCHANGE`, `RABBITMQ_QUEUE` | `chathotro.events`, `chathotro.history` | Exchange và queue |
| `CHAT_API_PORT`, `CLIENT_WEB_PORT` | `8081`, `8080` | Cổng host cho API và frontend |
| `CLIENT_WEB_ORIGIN` | `http://localhost:8080` | Origin được phép qua CORS |
| `CHAT_API_BASE_URL`, `CHAT_HUB_URL` | `http://localhost:8081`, `http://localhost:8081/hubs/chat` | URL mà frontend sử dụng |

Danh sách routing key cũng được cấu hình trong `.env.example`. Khi chạy frontend tại origin khác, cập nhật `CLIENT_WEB_ORIGIN` và đặt các URL API/Hub tương ứng.

