FROM public.ecr.aws/docker/library/node:22.24.0-alpine3.24@sha256:c61d3350ca158f233d0089b94230c2225bbad04cf25d7c7b9f7dd1a113ff8a75 AS deps
RUN apk add --no-cache zlib=1.4-r0 busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 && awk 'BEGIN { RS=""; FS="\n"; split("zlib=1.4-r0 busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 libcrypto3=3.5.10-r0 libssl3=3.5.10-r0", pairs, " "); for (k in pairs) { split(pairs[k], kv, "="); expected[kv[1]]=kv[2] } } { name=""; version=""; for(i=1;i<=NF;i++) { if($i~/^P:/) name=substr($i,3); if($i~/^V:/) version=substr($i,3) } if(name in expected && version==expected[name]) found[name]++ } END { for (k in expected) if(found[k]!=1) exit 1 }' /lib/apk/db/installed
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund

FROM public.ecr.aws/docker/library/node:22.24.0-alpine3.24@sha256:c61d3350ca158f233d0089b94230c2225bbad04cf25d7c7b9f7dd1a113ff8a75 AS build
RUN apk add --no-cache zlib=1.4-r0 busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 && awk 'BEGIN { RS=""; FS="\n"; split("zlib=1.4-r0 busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 libcrypto3=3.5.10-r0 libssl3=3.5.10-r0", pairs, " "); for (k in pairs) { split(pairs[k], kv, "="); expected[kv[1]]=kv[2] } } { name=""; version=""; for(i=1;i<=NF;i++) { if($i~/^P:/) name=substr($i,3); if($i~/^V:/) version=substr($i,3) } if(name in expected && version==expected[name]) found[name]++ } END { for (k in expected) if(found[k]!=1) exit 1 }' /lib/apk/db/installed
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1
COPY --from=deps /app/node_modules ./node_modules
COPY . .
RUN npm run build

FROM public.ecr.aws/docker/library/node:22.24.0-alpine3.24@sha256:c61d3350ca158f233d0089b94230c2225bbad04cf25d7c7b9f7dd1a113ff8a75 AS runtime
RUN apk add --no-cache zlib=1.4-r0 busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 libcrypto3=3.5.10-r0 libssl3=3.5.10-r0 && awk 'BEGIN { RS=""; FS="\n"; split("zlib=1.4-r0 busybox=1.37.0-r35 busybox-binsh=1.37.0-r35 ssl_client=1.37.0-r35 libcrypto3=3.5.10-r0 libssl3=3.5.10-r0", pairs, " "); for (k in pairs) { split(pairs[k], kv, "="); expected[kv[1]]=kv[2] } } { name=""; version=""; for(i=1;i<=NF;i++) { if($i~/^P:/) name=substr($i,3); if($i~/^V:/) version=substr($i,3) } if(name in expected && version==expected[name]) found[name]++ } END { for (k in expected) if(found[k]!=1) exit 1 }' /lib/apk/db/installed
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
