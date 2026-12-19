# Báo cáo bài tập lớn — ChatHoTro (Đề tài 16)

> **Thông tin nhóm:** [Điền họ tên, mã sinh viên, lớp]  
> **Giảng viên hướng dẫn:** [Điền thông tin]  
> **Học phần:** [Điền học phần]  
> **Thời gian thực hiện:** [Điền thời gian]

## Tóm tắt

ChatHoTro là hệ thống hỗ trợ trực tuyến cho khách hàng đặt hàng và xử lý đơn trên sàn thương mại điện tử. Hệ thống phân tách giao diện web, API thời gian thực, cơ sở dữ liệu giao dịch và worker xử lý lịch sử bất đồng bộ. Báo cáo trình bày yêu cầu nghiệp vụ, kiến trúc, thiết kế dữ liệu, triển khai bằng Docker Compose và kết quả kiểm thử.

**Từ khóa:** hỗ trợ khách hàng, Minimal API, SignalR, RabbitMQ, EF Core, idempotency.

## Chương 1. Tổng quan đề tài và yêu cầu nghiệp vụ

### 1.1. Bối cảnh và mục tiêu

Khách hàng thương mại điện tử thường cần hỗ trợ tra cứu trạng thái đơn, thay đổi địa chỉ nhận, xử lý giao dịch thanh toán hoặc mã giảm giá. Mục tiêu của ChatHoTro là cung cấp một kênh hội thoại trực tuyến có thể tiếp nhận yêu cầu, chuyển cho nhân viên chăm sóc khách hàng và ghi nhận quá trình trao đổi.

Mục tiêu cụ thể:

1. Tạo hội thoại có thông tin khách hàng và ngữ cảnh đơn hàng.
2. Cho phép `Customer` và `Agent` trao đổi tin nhắn theo thời gian thực.
3. Quản lý vòng đời rõ ràng: `Waiting` → `Active` → `Closed`.
4. Tách xử lý lịch sử tổng hợp khỏi luồng tương tác chính bằng RabbitMQ và `HistoryWorker`.
5. Đóng gói các thành phần để chạy nhất quán bằng Docker Compose.

### 1.2. Phạm vi

Phạm vi hiện tại gồm tạo và xem hội thoại, xem transcript, tham gia bằng SignalR, gửi/nhận tin nhắn, đóng phiên và duy trì bản tổng hợp lịch sử bất đồng bộ. Các chủ đề hỗ trợ minh họa gồm trạng thái đơn hàng, địa chỉ nhận hàng, thanh toán và mã giảm giá. Tích hợp xác thực, phân quyền nhân viên và hệ thống đơn hàng thật chưa thuộc phạm vi triển khai hiện tại.

### 1.3. Tác nhân và yêu cầu nghiệp vụ

| Tác nhân | Trách nhiệm |
|---|---|
| `Customer` | Khởi tạo yêu cầu, cung cấp mã đơn/chủ đề, trao đổi với nhân viên và theo dõi phản hồi. |
| `Agent` | Xem hàng đợi, tiếp nhận hội thoại đang chờ, phản hồi và kết thúc phiên hỗ trợ. |

Hội thoại mới được tạo ở `Waiting`. Khi `Agent` gọi `JoinConversation` tham gia một hội thoại đang chờ, trạng thái chuyển sang `Active`. Đóng phiên bằng Hub hoặc REST đặt trạng thái `Closed`; phiên đã đóng chỉ đọc trong giao diện demo. Hệ thống kiểm tra vai trò enum và người tham gia đã join trước khi gửi tin nhắn SignalR.

### 1.4. Yêu cầu phi chức năng

- Tách riêng API realtime và tiến trình xử lý event.
- Tin nhắn gốc và trạng thái giao dịch được lưu vào SQL Server.
- Event RabbitMQ được xử lý theo cơ chế giao lại an toàn và chống áp dụng trùng.
- Cấu hình kết nối và cổng có thể thay đổi theo môi trường qua biến môi trường.
- CORS chỉ cho phép các origin được cấu hình.

## Chương 2. Phân tích và thiết kế kiến trúc phân tán

### 2.1. Sơ đồ thành phần

```mermaid
flowchart LR
    Browser["client-web<br/>Customer / Agent"]
    Api["ChatApi<br/>ConversationEndpoints<br/>ChatHub"]
    DB[("SQL Server<br/>giao dịch + lịch sử tổng hợp")]
    Broker[["RabbitMQ<br/>chathotro.events<br/>chathotro.history"]]
    Worker["HistoryWorker<br/>Worker<br/>HistoryEventProcessor"]

    Browser <-->|"REST / SignalR"| Api
    Api <-->|"EF Core, migration"| DB
    Api -->|"MessageSentEvent<br/>ConversationClosedEvent"| Broker
    Broker -->|"consume / ack / nack"| Worker
    Worker <-->|"EF Core, transaction"| DB
```

### 2.2. Thiết kế cơ sở dữ liệu

`ChatDbContext` quản lý mô hình giao dịch:

| Bảng | Dữ liệu chính | Quan hệ/chỉ mục đáng chú ý |
|---|---|---|
| `Conversations` | ID, khách hàng, mã đơn, chủ đề, trạng thái, thời điểm tạo/đóng | Chứa nhiều participants và messages; chỉ mục trạng thái và thời điểm tạo. |
| `Participants` | ID, conversation ID, external ID, tên, vai trò, thời điểm tham gia | FK hội thoại; chỉ mục theo hội thoại và external ID. |
| `Messages` | ID, conversation ID, participant ID, nội dung, thời điểm gửi | FK hội thoại/người gửi; chỉ mục theo hội thoại và thời điểm gửi. |

`ChatDbContext` áp dụng migration `InitialCreate` khi `ChatApi` khởi động. `HistoryDbContext` tạo hai bảng phục vụ worker trong cùng database:

- `ConversationHistories`: một bản ghi cho mỗi `ConversationId`, gồm `OrderCode`, `Subject`, `Status`, `MessageCount`, `LastMessage`, các thời điểm tạo/cập nhật/đóng. Đây là bản tổng hợp, không thay thế transcript trong `Messages`.
- `ProcessedEvents`: `EventId` là khóa chính; lưu loại event và thời điểm xử lý. Khóa duy nhất khiến event cùng ID không thể được ghi nhận hai lần.

`HistoryEventProcessor` kiểm tra event đã xử lý và cập nhật projection trong transaction mức cô lập `Serializable`. Cơ chế này phối hợp với manual ack của consumer: chỉ ack sau khi lưu thành công; nếu worker dừng trước ack, RabbitMQ có thể giao lại và EventId ngăn tác dụng phụ lặp.

Trong phiên bản hiện tại, `MessageSentEvent` không mang tin nhắn mở đầu REST tạo ra, cũng không mang `OrderCode`/`Subject`; do đó `MessageCount` phản ánh message event nhận qua Hub, còn hai cột ngữ cảnh này chưa được điền bởi Worker. Đây là giới hạn của projection hiện tại, không ảnh hưởng transcript nguồn trong `Messages`.

### 2.3. REST API

Các endpoint được ánh xạ trong `ConversationEndpoints`:

| Endpoint | Mô tả | Kết quả chính |
|---|---|---|
| `POST /conversations` | Tạo phiên `Waiting`, khách hàng, ngữ cảnh đơn và tùy chọn tin nhắn mở đầu. | `201 Created`, `ConversationDto`; dữ liệu lỗi trả validation problem. |
| `GET /conversations` | Liệt kê phiên; nhận query `status` tùy chọn. | Danh sách `ConversationDto`. |
| `GET /conversations/{id}` | Truy vấn một phiên và participants. | `200` hoặc `404`. |
| `GET /conversations/{id}/messages` | Lấy các tin nhắn theo thứ tự thời gian. | Danh sách `MessageDto` hoặc `404`. |
| `POST /conversations/{id}/close` | Đặt phiên sang `Closed`; phát thông báo nếu phiên vừa được đóng. | `ConversationDto` hoặc `404`. |

`GET /` là readiness route bổ sung, không thuộc năm endpoint nghiệp vụ trên. OpenAPI được ánh xạ khi môi trường chạy là Development.

### 2.4. SignalR Hub

`ChatHub` tại `/hubs/chat` dùng group `conversation-{conversationId}`:

- `JoinConversation(conversationId, participantName, role)` thêm participant vào group và kích hoạt phiên nếu Agent nhận phiên `Waiting`.
- `SendMessage(conversationId, senderName, senderRole, content)` xác nhận thông tin participant, ghi tin nhắn qua `ChatDbContext`, phát `ReceiveMessage`, rồi publish `MessageSentEvent`.
- `CloseConversation(conversationId)` đóng phiên và phát `ConversationClosed` cùng `ConversationClosedEvent` nếu đây là lần đóng đầu tiên.

Các server event: `ParticipantJoined`, `ConversationUpdated`, `ReceiveMessage`, `ConversationClosed`. Giao diện dùng `withAutomaticReconnect` và join lại khi kết nối được khôi phục.

### 2.5. Giao thức RabbitMQ và event

Publisher trong `RabbitMqPublisher` khai báo durable topic exchange `chathotro.events`, queue `chathotro.history`, publish persistent JSON message và gắn `MessageId` bằng `EventId`. Các routing key:

| Routing key | Contract | Nội dung |
|---|---|---|
| `message.sent` | `MessageSentEvent` | Event ID, message/conversation/sender IDs, tên/vai trò người gửi, nội dung và thời điểm gửi. |
| `conversation.closed` | `ConversationClosedEvent` | Event ID, conversation ID, trạng thái `Closed`, người đóng (nếu có) và thời điểm đóng. |

`HistoryWorker.Worker` consume với `autoAck: false`, prefetch một message. Event hợp lệ và lưu thành công được `ack`; payload lỗi bị `nack` không requeue; lỗi xử lý khác được requeue. Worker reconnect khi broker/channel ngắt. `HistoryEventProcessor` dùng EF Core execution strategy cho lỗi tạm thời và transaction idempotent cho cập nhật lịch sử.

## Chương 3. Triển khai và đóng gói

### 3.1. Tổ chức solution

Solution `ChatHoTro.slnx` gồm ba project:

- `src/Contracts`: enum, request/response DTO và event contract dùng chung.
- `src/ChatApi`: Minimal API, `ConversationService`, `ChatDbContext`, `ChatHub` và RabbitMQ publisher.
- `src/HistoryWorker`: Worker Service, `HistoryDbContext`, `HistoryEventProcessor` và consumer.

Giao diện nằm trong `client-web`: HTML, CSS và JavaScript tĩnh; Nginx cung cấp nội dung và cấu hình URL chạy ở container.

### 3.2. Kỹ thuật và lựa chọn triển khai

- **EF Core và SQL Server:** `ChatApi` bật `EnableRetryOnFailure`; migration được áp dụng khi API khởi động với retry kết nối. `HistoryWorker` cũng bật retry cho thao tác SQL và khởi tạo các bảng lịch sử.
- **SignalR groups:** phân phối event tới các kết nối thuộc đúng phiên, đồng thời chuyển trạng thái khi Agent join.
- **RabbitMQ publisher/consumer:** `RabbitMqPublisher` retry tối đa ba lần khi publish lỗi; Worker dùng `ack` sau khi xử lý, `nack` tùy loại lỗi và tự reconnect.
- **Idempotency:** `ProcessedEvents` có khóa chính `EventId`; kiểm tra event và cập nhật `ConversationHistories` trong cùng transaction.
- **Frontend:** `client-web` thể hiện cả Customer và Agent, chế độ demo song song, trạng thái kết nối và log hoạt động. SignalR JavaScript client được tải từ CDN.
- **Đóng gói:** Dockerfile của `ChatApi` và `HistoryWorker` có stage SDK để restore/publish và stage runtime riêng. Frontend dùng image Nginx. `docker-compose.yml` khai báo healthcheck, dependency theo trạng thái healthy và named volumes cho SQL Server/RabbitMQ.

### 3.3. Cấu hình và khởi chạy

Sao chép `.env.example` thành `.env`, đổi mật khẩu mẫu, sau đó chạy:

```sh
docker compose up -d --build
docker compose ps
docker compose logs -f chat-api history-worker
```

Mặc định web ở `http://localhost:8080`, API ở `http://localhost:8081`, RabbitMQ Management UI ở `http://localhost:15672`. Dừng bằng `docker compose down`; named volumes được giữ lại. Hướng dẫn chi tiết ở [README.md](../README.md).

## Chương 4. Kiểm thử, kịch bản demo và đánh giá

### 4.1. Kết quả kiểm thử build/cấu hình

| Hạng mục | Lệnh/phương pháp | Kết quả |
|---|---|---|
| Build solution | `dotnet build ChatHoTro.slnx` | Build thành công; 0 warning, 0 error. |
| Cấu hình Compose | `docker compose config --quiet` | Thành công, exit code 0. |
| Build image/chạy tích hợp | `docker compose build` và chạy các container | Chưa thực hiện được: Docker CLI không kết nối được Docker Engine tại `dockerDesktopLinuxEngine` (pipe không tồn tại). Không suy diễn kết quả chạy container. |

### 4.2. Bảng test case nghiệp vụ

| Mã | Luồng kiểm thử | Các bước | Kết quả mong đợi / nơi lưu minh chứng |
|---|---|---|---|
| TC-01 | Tạo phiên Customer | Tạo phiên với tên khách, mã đơn, chủ đề và tin nhắn mở đầu. | API trả `201`; phiên `Waiting`; participants có Customer; lưu ảnh biểu mẫu và kết quả response. |
| TC-02 | Agent tiếp nhận | Agent làm mới hàng đợi và mở phiên `Waiting`. | Agent tham gia; trạng thái đổi sang `Active`; lưu ảnh hai góc nhìn hoặc event log. |
| TC-03 | Chat realtime | Customer và Agent gửi tin qua Hub. | Cả hai nhận `ReceiveMessage`; transcript truy vấn được qua `GET /conversations/{id}/messages`. |
| TC-04 | Đóng phiên | Đóng phiên qua UI hoặc Hub/REST. | Trạng thái `Closed`, thời điểm đóng được ghi nhận; các client nhận `ConversationClosed`; lưu response và ảnh UI. |
| TC-05 | Worker tạm dừng | Dừng `history-worker`, phát event khi RabbitMQ vẫn chạy, rồi khởi động Worker lại. | Event được giữ trong queue và xử lý sau khi Worker hoạt động; xác nhận số message chờ giảm, EventId xuất hiện trong `ProcessedEvents` và projection thay đổi. Worker không log riêng cho mỗi ack thành công; chụp queue, truy vấn dữ liệu và log khởi động consumer. |
| TC-06 | Giao event lặp | Publish lại payload event đã xử lý, giữ nguyên EventId. | Log xác nhận duplicate; `MessageCount`/bản ghi projection không tăng lần nữa; lưu log và kết quả truy vấn hai bảng lịch sử. |
| TC-07 | Validation và not found | Gửi status không hợp lệ hoặc UUID không tồn tại. | Status không hợp lệ trả validation problem; resource không tồn tại trả `404`. Lưu request/response. |

### 4.3. Hướng dẫn thu thập minh chứng

1. Chụp màn hình frontend có Customer, Agent, UUID phiên và trạng thái `Waiting` → `Active` → `Closed`.
2. Chụp phản hồi API hoặc lưu request/response của từng endpoint bằng công cụ HTTP.
3. Chụp log `docker compose logs history-worker` khi worker khởi động lại và xác nhận event trùng; với event xử lý bình thường, đối chiếu queue và các bảng lịch sử vì Worker không log riêng từng ack thành công.
4. Chụp kết quả truy vấn `ConversationHistories` và `ProcessedEvents`, che thông tin cá nhân nếu có.
5. Đặt tên ảnh theo test case (ví dụ `TC-02-agent-active.png`) và bổ sung vào phụ lục báo cáo sau khi chạy thực nghiệm. Không dùng ảnh minh họa thay cho kết quả chạy thực tế.

### 4.4. Xử lý sự cố RabbitMQ/Worker

- Nếu chỉ `HistoryWorker` dừng còn RabbitMQ hoạt động, queue bền vững giữ event; khởi động lại Worker bằng `docker compose start history-worker`, sau đó theo dõi log consumer.
- Nếu Worker không kết nối RabbitMQ, kiểm tra trạng thái dịch vụ, thông tin `RabbitMQ__*`/`.env` và log; Worker thử kết nối lại.
- Nếu RabbitMQ không khả dụng tại thời điểm publisher gửi, `RabbitMqPublisher` thử ba lần rồi ghi lỗi; thao tác API/chat vẫn tiếp tục. Queue bền vững không thể giữ event chưa được publish thành công, do đó cần kiểm tra log và khả năng phục hồi theo yêu cầu vận hành.
- Nếu SQL Server tạm thời lỗi, EF Core retry; kiểm tra healthcheck, kết nối và log của API/Worker trước khi chạy lại luồng.

## Chương 5. Kết luận và hướng phát triển

ChatHoTro hiện thực luồng hỗ trợ đơn hàng cơ bản với hai vai trò, hội thoại realtime và xử lý lịch sử bất đồng bộ. Việc phân tách `ChatApi` và `HistoryWorker` giúp luồng tương tác không phải tự tổng hợp lịch sử trong cùng tác vụ; `ProcessedEvents` bảo vệ dữ liệu khi RabbitMQ giao lại event.

Hạn chế và hướng phát triển:

1. Bổ sung xác thực JWT, phân quyền theo vai trò và kiểm tra quyền truy cập từng hội thoại; hiện tại chưa có lớp xác thực người dùng.
2. Mở rộng nhiều instance `ChatApi` bằng Redis backplane cho SignalR và chiến lược triển khai phù hợp.
3. Bổ sung retry/outbox cho publisher để tăng độ tin cậy giữa giao dịch SQL và publish RabbitMQ; theo dõi dead-letter queue và cảnh báo.
4. Phát triển lưu trữ transcript/lịch sử dài hạn, tìm kiếm nâng cao theo đơn hàng, trạng thái và nội dung.
5. Tích hợp dịch vụ đơn hàng thật, thêm kiểm thử tự động và kiểm thử tải/tính sẵn sàng.

## Tài liệu tham khảo

1. Tài liệu ASP.NET Core Minimal APIs và SignalR của Microsoft.
2. Tài liệu Entity Framework Core và SQL Server provider của Microsoft.
3. Tài liệu RabbitMQ Tutorials và RabbitMQ.Client.
4. Tài liệu Docker Compose.

