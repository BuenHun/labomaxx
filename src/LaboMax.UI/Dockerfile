# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy solution and project files
COPY LaboMax.sln .
COPY Directory.Build.props .
COPY src/LaboMax.Shared/*.csproj src/LaboMax.Shared/
COPY src/LaboMax.Core/*.csproj src/LaboMax.Core/
COPY src/LaboMax.SDK/*.csproj src/LaboMax.SDK/
COPY src/LaboMax.UI/*.csproj src/LaboMax.UI/

# Restore packages
RUN dotnet restore src/LaboMax.UI/LaboMax.UI.csproj

# Copy source code
COPY src/LaboMax.Shared/ src/LaboMax.Shared/
COPY src/LaboMax.Core/ src/LaboMax.Core/
COPY src/LaboMax.SDK/ src/LaboMax.SDK/
COPY src/LaboMax.UI/ src/LaboMax.UI/

# Build and publish
WORKDIR /src/src/LaboMax.UI
RUN dotnet publish -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Install dependencies
RUN apt-get update && apt-get install -y curl && rm -rf /var/lib/apt/lists/*

# Create non-root user
RUN groupadd -r labomax && useradd -r -g labomax labomax

COPY --from=build /app/publish .

USER labomax

# Health check
HEALTHCHECK --interval=30s --timeout=10s --start-period=5s --retries=3 \
    CMD curl -f http://localhost:7000/health || exit 1

EXPOSE 7000 7001

ENTRYPOINT ["dotnet", "LaboMax.UI.dll"]
