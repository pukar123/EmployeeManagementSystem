# EMS Web — Next.js production image (standalone output)
# node:20-alpine, pinned to its digest (resolved 2026-12-02, B15); Dependabot refreshes the digest.
FROM node:20-alpine@sha256:fb4cd12c85ee03686f6af5362a0b0d56d50c58a04632e6c0fb8363f609372293 AS base
RUN apk add --no-cache libc6-compat
WORKDIR /app

FROM base AS deps
COPY package.json package-lock.json ./
RUN npm ci

FROM base AS builder
WORKDIR /app
COPY --from=deps /app/node_modules ./node_modules
COPY . .

# Fixed at build time (B14). With an empty NEXT_PUBLIC_EMS_API_BASE_URL the browser calls this web app's own origin
# and Next.js forwards /api/* and /attachments/* to EMS_API_INTERNAL_URL (the API inside the compose network).
# Setting NEXT_PUBLIC_EMS_API_BASE_URL instead makes the browser call the API directly (no forwarding; the API's
# CORS settings must then allow the web origin).
ARG EMS_API_INTERNAL_URL=http://ems-api:8080
ARG NEXT_PUBLIC_EMS_API_BASE_URL=
ENV EMS_API_INTERNAL_URL=$EMS_API_INTERNAL_URL
ENV NEXT_PUBLIC_EMS_API_BASE_URL=$NEXT_PUBLIC_EMS_API_BASE_URL

RUN npm run build

FROM base AS runner
ENV NODE_ENV=production
ENV PORT=3000
ENV HOSTNAME=0.0.0.0

RUN addgroup --system --gid 1001 nodejs && adduser --system --uid 1001 nextjs

COPY --from=builder /app/public ./public
COPY --from=builder --chown=nextjs:nodejs /app/.next/standalone ./
COPY --from=builder --chown=nextjs:nodejs /app/.next/static ./.next/static

USER nextjs
EXPOSE 3000
CMD ["node", "server.js"]
