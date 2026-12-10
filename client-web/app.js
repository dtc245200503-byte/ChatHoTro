(() => {
  const roles = { Customer: 0, Agent: 1 };
  const statusLabels = {
    Waiting: "Chờ hỗ trợ",
    Active: "Đang tư vấn",
    Closed: "Đã kết thúc"
  };
  const panels = {
    customer: createPanel("customer", "Customer", roles.Customer),
    agent: createPanel("agent", "Agent", roles.Agent)
  };
  const elements = {
    workspace: document.querySelector("#workspace"),
    mode: document.querySelector("#view-mode"),
    settingsPanel: document.querySelector("#settings-panel"),
    apiBaseUrl: document.querySelector("#api-base-url"),
    hubUrl: document.querySelector("#hub-url"),
    eventLog: document.querySelector("#event-log")
  };

  function createPanel(key, roleName, roleValue) {
    return {
      key,
      roleName,
      roleValue,
      conversation: null,
      participantName: "",
      participantId: null,
      connection: null,
      connected: false,
      messageIds: new Set(),
      conversations: []
    };
  }

  function log(message, kind = "muted") {
    const entry = document.createElement("p");
    const time = document.createElement("span");
    time.className = "log-time";
    time.textContent = `${new Date().toLocaleTimeString("vi-VN")} `;
    entry.className = `log-entry log-${kind}`;
    entry.append(time, document.createTextNode(message));

    if (elements.eventLog.querySelector(".log-muted")) {
      elements.eventLog.replaceChildren();
    }
    elements.eventLog.append(entry);
    while (elements.eventLog.children.length > 150) {
      elements.eventLog.firstElementChild.remove();
    }
    elements.eventLog.scrollTop = elements.eventLog.scrollHeight;
  }

  function apiBaseUrl() {
    return elements.apiBaseUrl.value.trim().replace(/\/+$/, "");
  }

  function signalRUrl() {
    return elements.hubUrl.value.trim();
  }

  function describeApiError(payload, status) {
    if (payload && typeof payload === "object") {
      const validationErrors = payload.errors && Object.values(payload.errors)
        .flat()
        .filter(Boolean);
      if (validationErrors && validationErrors.length) {
        return validationErrors.join(" ");
      }
      if (payload.detail) return payload.detail;
      if (payload.title) return payload.title;
    }
    if (typeof payload === "string" && payload.trim()) return payload.trim();
    return `HTTP ${status}`;
  }

  async function apiRequest(path, options = {}) {
    const method = options.method || "GET";
    const headers = { Accept: "application/json", ...options.headers };
    if (options.body) headers["Content-Type"] = "application/json";
    log(`${method} ${path}`, "api");

    let response;
    try {
      response = await fetch(`${apiBaseUrl()}${path}`, {
        ...options,
        headers
      });
    } catch (error) {
      log(`API không thể kết nối: ${error.message}`, "error");
      throw error;
    }

    const responseText = await response.text();
    let payload = null;
    if (responseText) {
      try {
        payload = JSON.parse(responseText);
      } catch {
        payload = responseText;
      }
    }

    if (!response.ok) {
      const message = describeApiError(payload, response.status);
      log(`${method} ${path} thất bại: ${message}`, "error");
      throw new Error(message);
    }

    log(`${method} ${path} → ${response.status}`, "api");
    return payload;
  }

  function normalizeStatus(value) {
    if (typeof value === "number") {
      return ["Waiting", "Active", "Closed"][value] || "Waiting";
    }
    const normalized = String(value || "").toLowerCase();
    return ({ waiting: "Waiting", active: "Active", closed: "Closed" })[normalized] || "Waiting";
  }

  function normalizeRole(value) {
    if (typeof value === "number") return value === roles.Agent ? "Agent" : "Customer";
    return String(value || "").toLowerCase() === "agent" ? "Agent" : "Customer";
  }

  function formatDate(value) {
    if (!value) return "";
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? "" : date.toLocaleString("vi-VN");
  }

  function statusClass(status) {
    return `status-${normalizeStatus(status).toLowerCase()}`;
  }

  function updatePanel(panel) {
    const prefix = panel.key;
    const conversation = panel.conversation;
    const title = document.querySelector(`#${prefix}-conversation-title`);
    const status = document.querySelector(`#${prefix}-status`);
    const meta = document.querySelector(`#${prefix}-meta`);
    const messageForm = document.querySelector(`#${prefix}-message-form`);
    const messageInput = document.querySelector(`#${prefix}-message-input`);
    const closeButton = document.querySelector(`#${prefix}-close`);
    const refreshButton = document.querySelector(`#${prefix}-refresh${prefix === "agent" ? "-messages" : ""}`);
    const open = Boolean(conversation);
    const currentStatus = open ? normalizeStatus(conversation.status) : null;
    const canChat = open && currentStatus !== "Closed" && panel.connected;

    title.textContent = open
      ? (conversation.orderCode || conversation.subject || `Phiên ${conversation.id.slice(0, 8)}`)
      : "Chưa có phiên được chọn";
    status.textContent = open ? statusLabels[currentStatus] : "Chưa kết nối";
    status.className = `status-pill ${open ? statusClass(currentStatus) : "status-empty"}`;

    if (open) {
      const participants = Array.isArray(conversation.participants) ? conversation.participants : [];
      const customer = participants.find(participant => normalizeRole(participant.role) === "Customer");
      const details = [];
      if (conversation.orderCode) details.push(`Mã đơn: ${conversation.orderCode}`);
      if (conversation.subject) details.push(`Chủ đề: ${conversation.subject}`);
      if (customer && customer.name) details.push(`Khách: ${customer.name}`);
      details.push(`Mã phiên: ${conversation.id}`);
      details.push(`Tạo lúc: ${formatDate(conversation.createdAt)}`);
      if (conversation.closedAt) details.push(`Đóng lúc: ${formatDate(conversation.closedAt)}`);
      meta.textContent = details.join(" · ");
    } else {
      meta.textContent = "";
    }

    messageInput.disabled = !canChat;
    messageForm.querySelector("button").disabled = !canChat;
    closeButton.disabled = !open || currentStatus === "Closed";
    refreshButton.disabled = !open;
  }

  function renderMessagesEmpty(panel) {
    const list = document.querySelector(`#${panel.key}-messages`);
    if (list.childElementCount === 0) {
      const empty = document.createElement("p");
      empty.className = "message-empty";
      empty.textContent = "Chưa có tin nhắn trong phiên này.";
      list.append(empty);
    }
  }

  function appendMessage(panel, message) {
    if (!message || message.conversationId !== panel.conversation?.id || panel.messageIds.has(message.id)) {
      return;
    }

    panel.messageIds.add(message.id);
    const list = document.querySelector(`#${panel.key}-messages`);
    const empty = list.querySelector(".message-empty");
    if (empty) empty.remove();

    const article = document.createElement("article");
    const author = document.createElement("span");
    const body = document.createElement("p");
    const time = document.createElement("time");
    const senderRole = normalizeRole(message.participantRole);
    const isOwn = senderRole === panel.roleName;
    article.className = `message${isOwn ? " is-own" : ""}`;
    author.className = "message-author";
    author.textContent = `${message.participantName || "Người tham gia"} · ${senderRole === "Agent" ? "CSKH" : "Khách hàng"}`;
    body.className = "message-body";
    body.textContent = message.content || "";
    time.className = "message-time";
    time.dateTime = message.sentAt || "";
    time.textContent = formatDate(message.sentAt);
    article.append(author, body, time);
    list.append(article);
    list.scrollTop = list.scrollHeight;
  }

  async function loadMessages(panel) {
    if (!panel.conversation) return;
    const conversationId = panel.conversation.id;
    const messages = await apiRequest(`/conversations/${encodeURIComponent(conversationId)}/messages`);
    const list = document.querySelector(`#${panel.key}-messages`);
    list.replaceChildren();
    panel.messageIds.clear();
    for (const message of messages || []) {
      appendMessage(panel, message);
    }
    renderMessagesEmpty(panel);
    log(`Đã tải ${messages?.length || 0} tin nhắn của phiên ${conversationId.slice(0, 8)}.`, "api");
  }

  async function stopConnection(panel) {
    const connection = panel.connection;
    panel.connection = null;
    panel.connected = false;
    panel.participantId = null;
    if (connection) {
      try {
        await connection.stop();
      } catch (error) {
        log(`${panel.roleName}: ngắt SignalR không thành công: ${error.message}`, "error");
      }
    }
    updatePanel(panel);
  }

  async function connectPanel(panel) {
    if (!panel.conversation || normalizeStatus(panel.conversation.status) === "Closed") {
      updatePanel(panel);
      return;
    }
    if (!window.signalR) {
      throw new Error("Không tải được SignalR JS client. Kiểm tra kết nối tới CDN.");
    }
    if (!signalRUrl()) {
      throw new Error("Cần cấu hình SignalR hub URL.");
    }

    const conversationId = panel.conversation.id;
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(signalRUrl())
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build();
    panel.connection = connection;

    connection.on("ReceiveMessage", message => {
      appendMessage(panel, message);
      log(`${panel.roleName} nhận tin nhắn trong phiên ${conversationId.slice(0, 8)}.`, "signalr");
    });
    connection.on("ConversationUpdated", updated => {
      if (updated.id !== panel.conversation?.id) return;
      panel.conversation = updated;
      updatePanel(panel);
      log(`Phiên ${conversationId.slice(0, 8)} chuyển sang ${statusLabels[normalizeStatus(updated.status)]}.`, "signalr");
    });
    connection.on("ConversationClosed", closed => {
      if (closed.id !== panel.conversation?.id) return;
      panel.conversation = closed;
      updatePanel(panel);
      log(`Phiên ${conversationId.slice(0, 8)} đã đóng.`, "signalr");
    });
    connection.on("ParticipantJoined", participant => {
      log(`${participant.name} (${normalizeRole(participant.role)}) đã tham gia phiên ${conversationId.slice(0, 8)}.`, "signalr");
    });
    connection.onreconnecting(error => {
      panel.connected = false;
      updatePanel(panel);
      log(`${panel.roleName}: SignalR đang kết nối lại${error ? ` (${error.message})` : ""}.`, "signalr");
    });
    connection.onreconnected(async () => {
      log(`${panel.roleName}: SignalR đã kết nối lại.`, "signalr");
      try {
        const participant = await connection.invoke(
          "JoinConversation",
          conversationId,
          panel.participantName,
          panel.roleValue
        );
        panel.participantId = participant.id;
        panel.connected = true;
        updatePanel(panel);
        await loadMessages(panel);
      } catch (error) {
        panel.connected = false;
        updatePanel(panel);
        log(`${panel.roleName}: tham gia lại phiên thất bại: ${error.message}`, "error");
      }
    });
    connection.onclose(error => {
      if (panel.connection !== connection) return;
      panel.connected = false;
      updatePanel(panel);
      if (error) log(`${panel.roleName}: SignalR đã ngắt: ${error.message}`, "error");
      else log(`${panel.roleName}: SignalR đã ngắt.`, "signalr");
    });

    try {
      await connection.start();
      const participant = await connection.invoke(
        "JoinConversation",
        conversationId,
        panel.participantName,
        panel.roleValue
      );
      panel.participantId = participant.id;
      panel.connected = true;
      updatePanel(panel);
      log(`${panel.roleName} đã tham gia phiên ${conversationId.slice(0, 8)} qua SignalR.`, "signalr");
    } catch (error) {
      panel.connection = null;
      panel.connected = false;
      updatePanel(panel);
      await connection.stop();
      log(`${panel.roleName}: kết nối/tham gia phiên thất bại: ${error.message}`, "error");
      throw error;
    }
  }

  async function openConversation(panel, conversationId, participantName) {
    const normalizedId = conversationId.trim();
    if (!normalizedId) throw new Error("Vui lòng nhập mã phiên.");

    await stopConnection(panel);
    panel.conversation = null;
    panel.participantName = "";
    document.querySelector(`#${panel.key}-messages`).replaceChildren();
    updatePanel(panel);
    const conversation = await apiRequest(`/conversations/${encodeURIComponent(normalizedId)}`);
    panel.conversation = conversation;
    panel.participantName = participantName.trim();
    panel.messageIds.clear();
    document.querySelector(`#${panel.key}-messages`).replaceChildren();
    updatePanel(panel);
    await loadMessages(panel);

    if (normalizeStatus(conversation.status) === "Closed") {
      log(`Phiên ${conversation.id.slice(0, 8)} đã đóng; chỉ có thể xem lịch sử.`, "muted");
      return;
    }
    await connectPanel(panel);
  }

  async function closeConversation(panel) {
    if (!panel.conversation || normalizeStatus(panel.conversation.status) === "Closed") return;
    const conversationId = panel.conversation.id;
    const closed = await apiRequest(`/conversations/${encodeURIComponent(conversationId)}/close`, {
      method: "POST"
    });
    panel.conversation = closed;
    updatePanel(panel);
    log(`Đã gửi yêu cầu đóng phiên ${conversationId.slice(0, 8)}.`, "api");
    if (panel.key === "agent") await refreshConversationList();
  }

  async function sendMessage(panel, input) {
    if (!panel.conversation || !panel.connected) {
      throw new Error("Hãy tham gia phiên trước khi gửi tin nhắn.");
    }
    const content = input.value.trim();
    if (!content) return;
    if (content.length > 4000) throw new Error("Tin nhắn không được vượt quá 4000 ký tự.");

    await panel.connection.invoke(
      "SendMessage",
      panel.conversation.id,
      panel.participantName,
      panel.roleValue,
      content
    );
    input.value = "";
    log(`${panel.roleName} đã gửi tin nhắn trong phiên ${panel.conversation.id.slice(0, 8)}.`, "signalr");
  }

  async function refreshConversationList() {
    const filter = document.querySelector("#agent-status-filter").value;
    const query = filter ? `?status=${encodeURIComponent(filter)}` : "";
    const conversations = await apiRequest(`/conversations${query}`);
    const list = document.querySelector("#agent-conversation-list");
    list.replaceChildren();
    panels.agent.conversations = conversations || [];

    if (!panels.agent.conversations.length) {
      const empty = document.createElement("p");
      empty.className = "empty-state";
      empty.textContent = "Không có phiên phù hợp với bộ lọc.";
      list.append(empty);
      log("Danh sách phiên đã được làm mới (0 phiên).", "api");
      return;
    }

    for (const conversation of panels.agent.conversations) {
      const button = document.createElement("button");
      const top = document.createElement("div");
      const title = document.createElement("span");
      const badge = document.createElement("span");
      const subtitle = document.createElement("p");
      const bottom = document.createElement("div");
      const code = document.createElement("span");
      const created = document.createElement("span");
      const customer = (conversation.participants || []).find(
        participant => normalizeRole(participant.role) === "Customer"
      );

      button.type = "button";
      button.className = `conversation-card${panels.agent.conversation?.id === conversation.id ? " selected" : ""}`;
      top.className = "card-top";
      title.className = "card-title";
      title.textContent = customer?.name || conversation.subject || "Yêu cầu hỗ trợ";
      badge.className = `status-pill ${statusClass(conversation.status)}`;
      badge.textContent = statusLabels[normalizeStatus(conversation.status)];
      top.append(title, badge);
      subtitle.className = "card-subtitle";
      subtitle.textContent = [conversation.orderCode || "Chưa có mã đơn", conversation.subject || "Chưa có chủ đề"].join(" · ");
      bottom.className = "card-bottom";
      code.className = "card-code";
      code.textContent = `#${conversation.id.slice(0, 8)}`;
      created.className = "card-date";
      created.textContent = formatDate(conversation.createdAt);
      bottom.append(code, created);
      button.append(top, subtitle, bottom);
      button.addEventListener("click", async () => {
        try {
          await openConversation(panels.agent, conversation.id, getAgentName());
          await refreshConversationList();
        } catch (error) {
          log(`Không thể mở phiên: ${error.message}`, "error");
        }
      });
      list.append(button);
    }
    log(`Danh sách phiên đã được làm mới (${conversations.length} phiên).`, "api");
  }

  function getAgentName() {
    const input = document.querySelector("#agent-name");
    return input.value.trim() || "Nhân viên CSKH";
  }

  function createCustomerExternalId() {
    const key = "chatHoTroCustomerExternalId";
    let id = localStorage.getItem(key);
    if (!id) {
      id = `web-${window.crypto?.randomUUID?.() || `${Date.now()}-${Math.random().toString(16).slice(2)}`}`;
      localStorage.setItem(key, id);
    }
    return id;
  }

  function showMode(mode) {
    elements.workspace.dataset.mode = mode;
    document.querySelector("#customer-panel").hidden = mode === "agent";
    document.querySelector("#agent-panel").hidden = mode === "customer";
  }

  function loadSettings() {
    const config = window.chatHoTroConfig || {};
    const savedApiUrl = localStorage.getItem("chatHoTroApiBaseUrl");
    const savedHubUrl = localStorage.getItem("chatHoTroHubUrl");
    elements.apiBaseUrl.value = savedApiUrl || config.apiBaseUrl || window.location.origin;
    elements.hubUrl.value = savedHubUrl || config.hubUrl || `${elements.apiBaseUrl.value.replace(/\/+$/, "")}/hubs/chat`;
  }

  document.querySelector("#toggle-settings").addEventListener("click", event => {
    const isOpen = !elements.settingsPanel.hidden;
    elements.settingsPanel.hidden = isOpen;
    event.currentTarget.setAttribute("aria-expanded", String(!isOpen));
  });

  document.querySelector("#save-settings").addEventListener("click", () => {
    if (!apiBaseUrl() || !signalRUrl()) {
      log("Cần nhập cả API base URL và SignalR hub URL.", "error");
      return;
    }
    localStorage.setItem("chatHoTroApiBaseUrl", apiBaseUrl());
    localStorage.setItem("chatHoTroHubUrl", signalRUrl());
    log(`Đã lưu API ${apiBaseUrl()} và Hub ${signalRUrl()}.`, "api");
  });

  elements.mode.addEventListener("change", () => showMode(elements.mode.value));

  document.querySelector("#customer-create-form").addEventListener("submit", async event => {
    event.preventDefault();
    const name = document.querySelector("#customer-name").value.trim();
    const initialMessage = document.querySelector("#customer-opening-message").value.trim();
    if (!name || !initialMessage) {
      log("Nhập tên khách hàng và tin nhắn mở đầu để tạo phiên.", "error");
      return;
    }

    let conversation;
    try {
      conversation = await apiRequest("/conversations", {
        method: "POST",
        body: JSON.stringify({
          customerExternalId: createCustomerExternalId(),
          customerName: name,
          orderCode: document.querySelector("#customer-order-code").value.trim() || null,
          subject: document.querySelector("#customer-subject").value,
          initialMessage
        })
      });
      document.querySelector("#customer-existing-id").value = conversation.id;
      await openConversation(panels.customer, conversation.id, name);
    } catch (error) {
      log(`Không thể tạo hoặc mở phiên hỗ trợ: ${error.message}`, "error");
      return;
    }

    try {
      await refreshConversationList();
    } catch (error) {
      log(`Phiên ${conversation.id.slice(0, 8)} đã tạo nhưng không tải được hàng đợi nhân viên: ${error.message}`, "error");
    }
  });

  document.querySelector("#customer-join-existing").addEventListener("click", async () => {
    try {
      const name = document.querySelector("#customer-name").value.trim() || "Khách hàng";
      await openConversation(
        panels.customer,
        document.querySelector("#customer-existing-id").value,
        name
      );
    } catch (error) {
      log(`Không thể mở phiên: ${error.message}`, "error");
    }
  });

  document.querySelector("#agent-refresh-list").addEventListener("click", async () => {
    try {
      await refreshConversationList();
    } catch (error) {
      log(`Không thể tải danh sách phiên: ${error.message}`, "error");
    }
  });
  document.querySelector("#agent-status-filter").addEventListener("change", async () => {
    try {
      await refreshConversationList();
    } catch (error) {
      log(`Không thể lọc danh sách phiên: ${error.message}`, "error");
    }
  });

  for (const panel of Object.values(panels)) {
    document.querySelector(`#${panel.key}-message-form`).addEventListener("submit", async event => {
      event.preventDefault();
      const input = document.querySelector(`#${panel.key}-message-input`);
      try {
        await sendMessage(panel, input);
      } catch (error) {
        log(`${panel.roleName}: không gửi được tin nhắn: ${error.message}`, "error");
      }
    });
    document.querySelector(`#${panel.key}-close`).addEventListener("click", async () => {
      try {
        await closeConversation(panel);
      } catch (error) {
        log(`${panel.roleName}: không đóng được phiên: ${error.message}`, "error");
      }
    });
    const refreshId = panel.key === "agent" ? "agent-refresh-messages" : "customer-refresh";
    document.querySelector(`#${refreshId}`).addEventListener("click", async () => {
      try {
        await loadMessages(panel);
      } catch (error) {
        log(`${panel.roleName}: không tải được lịch sử: ${error.message}`, "error");
      }
    });
    renderMessagesEmpty(panel);
    updatePanel(panel);
  }

  document.querySelector("#clear-log").addEventListener("click", () => {
    elements.eventLog.replaceChildren();
    log("Đã xóa nhật ký.");
  });

  loadSettings();
  showMode(elements.mode.value);
})();
