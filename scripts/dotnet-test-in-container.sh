#!/usr/bin/env bash
# Runs `dotnet test` for one service inside the .NET 10 SDK container.
# Useful when the host blocks freshly built assemblies (e.g. Windows Smart App Control)
# or has no .NET SDK. Integration tests that need Docker (Testcontainers) are excluded
# unless INCLUDE_INTEGRATION=1, which mounts the host Docker socket.
#
# usage: scripts/dotnet-test-in-container.sh <service-folder> [extra dotnet test args]
set -euo pipefail
cd "$(dirname "$0")/.."
service="${1:?service folder, e.g. accounts-service}"; shift || true
filter='--filter FullyQualifiedName!~Integration'
docker_args=()
if [[ "${INCLUDE_INTEGRATION:-0}" == "1" ]]; then
  filter=''
  docker_args+=(-v /var/run/docker.sock:/var/run/docker.sock -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal)
fi
tar --exclude=node_modules --exclude=bin --exclude=obj --exclude=graphify-out --exclude=.git -cf - "$service" shared \
  | MSYS_NO_PATHCONV=1 docker run --rm -i "${docker_args[@]}" -v cog-nuget:/root/.nuget/packages \
      mcr.microsoft.com/dotnet/sdk:10.0 \
      sh -c "mkdir -p /work && tar -xf - -C /work && cd /work/$service && dotnet test $filter $* 2>&1"
