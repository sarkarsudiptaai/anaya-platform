# Build context is the anaya-service-template root (the folder containing src/).
# No HEALTHCHECK here: the aspnet image has no curl, and health is checked by
# the orchestrator against the API's /health endpoint instead.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /build
COPY src/ ./src/
RUN dotnet restore "src/Services/Exceptions/Anaya.Exceptions.Api/Anaya.Exceptions.Api.csproj"
RUN dotnet publish "src/Services/Exceptions/Anaya.Exceptions.Api/Anaya.Exceptions.Api.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
USER app
COPY --from=build /app/publish .
EXPOSE 5015
ENV ASPNETCORE_URLS=http://+:5015
ENTRYPOINT ["dotnet", "Anaya.Exceptions.Api.dll"]
