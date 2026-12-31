# The site as one small image: the program, Public/ and nothing else.
#
#   docker build -t my-site .
#   docker run --env-file .env -p 8080:8080 my-site

FROM rust:1-slim-trixie AS build
# reqwest's TLS (aws-lc) is C, so it takes a compiler and cmake.
RUN apt-get update && apt-get install -y --no-install-recommends build-essential cmake && rm -rf /var/lib/apt/lists/*
WORKDIR /site
COPY Cargo.toml Cargo.lock ./
COPY src src
# The sample form and quiz are built into the program.
COPY Resources Resources
RUN cargo build --release --locked

FROM debian:trixie-slim
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates && rm -rf /var/lib/apt/lists/*
RUN useradd --system site
WORKDIR /site
COPY --from=build /site/target/release/bd-rust-starter /usr/local/bin/bd-rust-starter
COPY Public Public
# The starter's version, for BD's security alerts. A clone of the starter has none.
COPY Cargo.toml businessdash.jso[n] ./
USER site
ENV PORT=8080
EXPOSE 8080
CMD ["bd-rust-starter"]
