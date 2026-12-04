# Build context is the anaya-service-template root (the folder containing src/).
# No HEALTHCHECK here: the aspnet image has no curl, and health is checked by
# the orchestrator against the API's /health endpoint instead.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /build
COPY src/ ./src/
RUN dotnet restore "src/Services/Inventory/Anaya.Inventory.Api/Anaya.Inventory.Api.csproj"
RUN dotnet publish "src/Services/Inventory/Anaya.Inventory.Api/Anaya.Inventory.Api.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
USER app
COPY --from=build /app/publish .
EXPOSE 5006
ENV ASPNETCORE_URLS=http://+:5006
ENTRYPOINT ["dotnet", "Anaya.Inventory.Api.dll"]
