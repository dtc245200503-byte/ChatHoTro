FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["src/Contracts/Contracts.csproj", "src/Contracts/"]
COPY ["src/HistoryWorker/HistoryWorker.csproj", "src/HistoryWorker/"]
RUN dotnet restore "src/HistoryWorker/HistoryWorker.csproj"

COPY src/Contracts/ src/Contracts/
COPY src/HistoryWorker/ src/HistoryWorker/
RUN dotnet publish "src/HistoryWorker/HistoryWorker.csproj" \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "HistoryWorker.dll"]
