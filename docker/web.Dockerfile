# syntax=docker/dockerfile:1
# Frontend image: the Angular app built for production and served by nginx, which also proxies /api to the backend.

FROM node:22-alpine AS build
WORKDIR /app
COPY frontend/gemini-coding-agent-ui/package.json frontend/gemini-coding-agent-ui/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/gemini-coding-agent-ui/ ./
RUN npx ng build --configuration production

FROM nginx:1.27-alpine
COPY docker/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist/gemini-coding-agent-ui/browser /usr/share/nginx/html
EXPOSE 80
HEALTHCHECK --interval=10s --timeout=3s --retries=5 CMD wget -q -O /dev/null http://127.0.0.1/ || exit 1
