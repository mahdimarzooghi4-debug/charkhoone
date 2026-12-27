FROM public.ecr.aws/docker/library/node:22.23.4-alpine3.24@sha256:0e1754758c2df4cfa3e68d59e2e1b7374bb7fd9ea6328eaaacf15cc934af8202 AS deps
RUN apk add --no-cache zlib=1.4-r0 && awk 'BEGIN { RS=""; FS="\n" } { name=0; version=0; for(i=1;i<=NF;i++) { if($i=="P:zlib") name=1; if($i=="V:1.4-r0") version=1 } if(name&&version) found++ } END { exit (found!=1) }' /lib/apk/db/installed
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund

FROM public.ecr.aws/docker/library/node:22.23.4-alpine3.24@sha256:0e1754758c2df4cfa3e68d59e2e1b7374bb7fd9ea6328eaaacf15cc934af8202 AS build
RUN apk add --no-cache zlib=1.4-r0 && awk 'BEGIN { RS=""; FS="\n" } { name=0; version=0; for(i=1;i<=NF;i++) { if($i=="P:zlib") name=1; if($i=="V:1.4-r0") version=1 } if(name&&version) found++ } END { exit (found!=1) }' /lib/apk/db/installed
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1
COPY --from=deps /app/node_modules ./node_modules
COPY . .
RUN npm run build

FROM public.ecr.aws/docker/library/node:22.23.4-alpine3.24@sha256:0e1754758c2df4cfa3e68d59e2e1b7374bb7fd9ea6328eaaacf15cc934af8202 AS runtime
RUN apk add --no-cache zlib=1.4-r0 && awk 'BEGIN { RS=""; FS="\n" } { name=0; version=0; for(i=1;i<=NF;i++) { if($i=="P:zlib") name=1; if($i=="V:1.4-r0") version=1 } if(name&&version) found++ } END { exit (found!=1) }' /lib/apk/db/installed
ARG VCS_REF=unknown
LABEL org.opencontainers.image.source="https://github.com/mahdimarzooghi4-debug/charkhoone" \
      org.opencontainers.image.revision="$VCS_REF" \
      org.opencontainers.image.title="Charkhoone Web"

WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    PORT=3000 \
    HOSTNAME=0.0.0.0

# Standalone server uses node directly. Package managers are build-time only.
RUN rm -rf /usr/local/lib/node_modules /opt/yarn* \
    /usr/local/bin/npm /usr/local/bin/npx /usr/local/bin/corepack \
    /usr/local/bin/yarn /usr/local/bin/yarnpkg

COPY --from=build --chown=1000:1000 /app/.next/standalone ./
COPY --from=build --chown=1000:1000 /app/.next/static ./.next/static
COPY --from=build --chown=1000:1000 /app/public ./public

USER 1000:1000
EXPOSE 3000
CMD ["node", "server.js"]
