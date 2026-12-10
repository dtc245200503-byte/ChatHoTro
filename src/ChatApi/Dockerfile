FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["src/Contracts/Contracts.csproj", "src/Contracts/"]
COPY ["src/ChatApi/ChatApi.csproj", "src/ChatApi/"]
RUN dotnet restore "src/ChatApi/ChatApi.csproj"

COPY src/Contracts/ src/Contracts/
COPY src/ChatApi/ src/ChatApi/
RUN dotnet publish "src/ChatApi/ChatApi.csproj" \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
USER root
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "ChatApi.dll"]
