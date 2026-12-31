# The production image: Linux, with OpenSSL 3 for calls to Business Dash.
#
#   docker build -t my-site .
#   docker run -p 8080:8080 --env-file .env my-site
#
# It speaks plain HTTP. Put a proxy that handles HTTPS in front of it.

FROM debian:trixie-slim AS build
RUN apt-get update \
  && apt-get install -y --no-install-recommends ca-certificates clang curl git libc6-dev libssl-dev lld tzdata \
  && rm -rf /var/lib/apt/lists/*

# The compiler, pinned by checksum. Blood is young: a newer one may refuse this
# code, so change the version here and in workspace.blood together.
ARG BLOOD_VERSION=0.0.27
RUN set -eu; \
  case "$(uname -m)" in \
    x86_64) host=linux-x86_64; sum=cf8ed8424b7a6bf28425c3464ba9f4d4c005bd0a3c424a14df612ece0e28878a ;; \
    aarch64) host=linux-arm64; sum=ad4bcbe4fe12e65ca046b0d20f3ee0da6071c7149c9a466cf1626da9133971a8 ;; \
    *) echo "No Blood release for $(uname -m)" >&2; exit 1 ;; \
  esac; \
  curl -fsSL -o /tmp/blood.tar.gz "https://github.com/anomalyco/blood/releases/download/v${BLOOD_VERSION}/blood-${BLOOD_VERSION}-${host}.tar.gz"; \
  echo "$sum  /tmp/blood.tar.gz" | sha256sum -c -; \
  mkdir -p /opt/blood; \
  tar -xzf /tmp/blood.tar.gz -C /opt/blood; \
  rm /tmp/blood.tar.gz
ENV PATH="/opt/blood:/opt/blood/bin:${PATH}"

WORKDIR /src
COPY . .
# `generic` keeps the program off instructions the build machine happens to
# have and the server may not.
ENV BLOOD_CPU=generic
RUN blood check && blood build bdserver.main -o /out/site

FROM debian:trixie-slim
RUN apt-get update \
  && apt-get install -y --no-install-recommends ca-certificates libssl3t64 tzdata \
  && rm -rf /var/lib/apt/lists/* \
  && useradd --system --no-create-home site
WORKDIR /app
COPY --from=build /out/site ./site
COPY Public ./Public
COPY Resources ./Resources
USER site
ENV PORT=8080
EXPOSE 8080
CMD ["./site"]
