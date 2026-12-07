# syntax=docker/dockerfile:1
# Builds one of the *-ui single-page apps and serves it with nginx (demo / local only;
# production serves the same dist/ from S3 + CloudFront, see terraform/).
#
#   docker build -f demo/ui.Dockerfile lottery-ui
#
# The build context is the UI's folder; demo/ui.Dockerfile.dockerignore keeps
# node_modules and build output out of it. The nginx config (API proxy rules) is
# mounted by docker-compose.yml from demo/nginx/<ui>.conf.

FROM node:24-bookworm-slim AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npm run build

FROM nginx:1.27-alpine AS runtime
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
