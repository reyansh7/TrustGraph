# The images of the services. Build from the repository root, or through deploy/compose/compose.yml.
# The SDK is the development container's, so a library built here is built by the same tools as in the tests.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build

RUN apt-get update \
 && apt-get install -y --no-install-recommends cmake g++ ninja-build \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /src
COPY engine engine
COPY contracts/proto contracts/proto
COPY contracts/sql contracts/sql
COPY backend backend

RUN cd engine && cmake --preset gcc -DBUILD_TESTING=OFF && cmake --build --preset gcc

# The lock files decide every package; the library must end up beside the worker or the build fails.
RUN cd backend \
 && for service in Api GraphWorker Cli; do \
      dotnet restore --locked-mode "src/TrustGraph.$service" \
      && dotnet publish "src/TrustGraph.$service" -c Release --no-restore -o "/out/$service" || exit 1; \
    done \
 && test -f /out/GraphWorker/libtrustgraph.so

# A worker whose native statistics always fail, for the failure tests only. It is built from the same test double
# as the .NET tests use and is never part of a deployment (compose.faults.yml).
FROM build AS faulty-build
RUN cd engine && cmake --preset gcc -DBUILD_TESTING=ON && cmake --build --preset gcc --target trustgraph_faulty

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS runtime
# Each service states the addresses it listens on; the image's default port would only be overridden.
ENV ASPNETCORE_HTTP_PORTS= \
    DOTNET_EnableDiagnostics=0
WORKDIR /app
LABEL org.opencontainers.image.licenses="LicenseRef-Proprietary"
USER $APP_UID

FROM runtime AS api
COPY --from=build /out/Api ./
ENTRYPOINT ["dotnet", "TrustGraph.Api.dll"]

FROM runtime AS graph
COPY --from=build /out/GraphWorker ./
ENTRYPOINT ["dotnet", "TrustGraph.GraphWorker.dll"]

FROM graph AS graph-faulty
COPY --from=faulty-build /src/engine/build/gcc/faulty/libtrustgraph.so ./libtrustgraph.so

FROM runtime AS migrate
COPY --from=build /out/Cli ./
ENTRYPOINT ["dotnet", "TrustGraph.Cli.dll", "migrate"]
