# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy solution and project files
COPY LaboMax.sln .
COPY Directory.Build.props .
COPY src/LaboMax.Shared/*.csproj src/LaboMax.Shared/
COPY src/LaboMax.Core/*.csproj src/LaboMax.Core/
COPY src/LaboMax.SDK/*.csproj src/LaboMax.SDK/
COPY src/LaboMax.Worker/*.csproj src/LaboMax.Worker/

# Restore packages
RUN dotnet restore src/LaboMax.Worker/LaboMax.Worker.csproj

# Copy source code
COPY src/LaboMax.Shared/ src/LaboMax.Shared/
COPY src/LaboMax.Core/ src/LaboMax.Core/
COPY src/LaboMax.SDK/ src/LaboMax.SDK/
COPY src/LaboMax.Worker/ src/LaboMax.Worker/

# Build and publish
WORKDIR /src/src/LaboMax.Worker
RUN dotnet publish -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Create non-root user
RUN groupadd -r labomax && useradd -r -g labomax labomax
RUN mkdir -p /data && chown -R labomax:labomax /data

COPY --from=build /app/publish .

USER labomax

ENTRYPOINT ["dotnet", "LaboMax.Worker.dll"]
