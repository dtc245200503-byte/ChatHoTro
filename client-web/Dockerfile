FROM nginx:alpine

COPY client-web/index.html /usr/share/nginx/html/
COPY client-web/styles.css /usr/share/nginx/html/
COPY client-web/app.js /usr/share/nginx/html/
COPY client-web/config.js /usr/share/nginx/html/
COPY client-web/config.js.template /usr/share/nginx/html/
COPY client-web/nginx-entrypoint.sh /docker-entrypoint.d/40-chat-config.sh
RUN chmod +x /docker-entrypoint.d/40-chat-config.sh

EXPOSE 80
