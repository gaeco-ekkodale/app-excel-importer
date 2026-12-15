# Built with the repository root as context (see _docker/docker-compose.override.yml): the package
# versions live in the root Directory.Packages.props (Central Package Management), so a context of
# Server/ alone could not restore. Server/Api/Dockerfile.dockerignore keeps the client, the docs and
# local data out of the context.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:80
# Memory (see docs/developer/06-memory.md): one workstation GC heap instead of one per core; the
# GC compacts sooner when the heap fragments; the heap is capped at 1 GiB, several times what the
# largest import measured needs, so a runaway fails its request instead of pressing the host; and
# glibc keeps two malloc arenas instead of eight per core for the native threads.
ENV DOTNET_gcServer=0 \
    DOTNET_GCConserveMemory=5 \
    DOTNET_GCHeapHardLimit=0x40000000 \
    MALLOC_ARENA_MAX=2
EXPOSE 80

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["global.json", "Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Server/Api/Api.csproj", "Server/Api/"]
COPY ["Server/Domain/Domain.csproj", "Server/Domain/"]
COPY ["Server/Infrastructure/Infrastructure.csproj", "Server/Infrastructure/"]

RUN --mount=type=secret,id=nugetconfig \
    dotnet restore "Server/Api/Api.csproj" --configfile /run/secrets/nugetconfig

COPY Server/ Server/

# Only publish: a separate `dotnet build` layer would compile the project a second time without its
# output ever being copied into the final image.
WORKDIR "/src/Server/Api"
RUN dotnet publish "Api.csproj" -c Release --no-restore -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Gaeco.ExcelImporter.Api.dll"]
