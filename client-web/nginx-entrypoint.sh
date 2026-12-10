#!/bin/sh
set -eu

envsubst '${CHAT_API_BASE_URL} ${CHAT_HUB_URL}' \
  < /usr/share/nginx/html/config.js.template \
  > /usr/share/nginx/html/config.js
