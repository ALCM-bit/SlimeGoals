# O contexto de build é a raiz do repositório: docker build -f src/SlimeGoals.Server/Dockerfile .
# Imagens fixadas pelo digest (o Dependabot atualiza): uma tag pode passar a apontar para outra imagem.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:1c547a334138af68cb39bc40ac7cb312d805818994691ac7bd4548340947a0fa AS build
WORKDIR /src

# Primeiro só o que a restauração precisa, para a camada de pacotes ficar em cache. O .editorconfig tem as exceções
# dos analisadores: sem ele, o build em Release reprova (avisos são erros).
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/SlimeGoals.Server/SlimeGoals.Server.csproj src/SlimeGoals.Server/
COPY src/SlimeGoals.Sync.Contracts/SlimeGoals.Sync.Contracts.csproj src/SlimeGoals.Sync.Contracts/
RUN dotnet restore src/SlimeGoals.Server/SlimeGoals.Server.csproj

COPY src/SlimeGoals.Server/ src/SlimeGoals.Server/
COPY src/SlimeGoals.Sync.Contracts/ src/SlimeGoals.Sync.Contracts/
RUN dotnet publish src/SlimeGoals.Server/SlimeGoals.Server.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine@sha256:9dd98219c969bce690111b002347724bbcb903c4604ec3bd09b452ed640b816a AS runtime
WORKDIR /app
COPY --from=build /out .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "SlimeGoals.Server.dll"]
