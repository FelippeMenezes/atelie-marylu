# Imagem da loja. O build roda na arquitetura da máquina que compila e gera a imagem para a
# arquitetura de destino (ex.: compilar num PC x64 para um servidor ARM):
#   docker buildx build --platform linux/arm64 -t atelie-marylu .
# No próprio servidor, o docker compose de produção já faz o build: docker compose -f docker-compose.prod.yml up -d --build

# ---- Build ----
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Copia só os .csproj primeiro: o restore fica em cache enquanto as dependências não mudarem
COPY Directory.Build.props Directory.Packages.props ./
COPY src/AtelieMarylu.Domain/AtelieMarylu.Domain.csproj src/AtelieMarylu.Domain/
COPY src/AtelieMarylu.Infrastructure/AtelieMarylu.Infrastructure.csproj src/AtelieMarylu.Infrastructure/
COPY src/AtelieMarylu.Web/AtelieMarylu.Web.csproj src/AtelieMarylu.Web/
RUN dotnet restore src/AtelieMarylu.Web/AtelieMarylu.Web.csproj -a $TARGETARCH

COPY src/ src/
# Sem --no-restore: com ele, os arquivos do framework (_framework/blazor.web.js) ficavam fora da
# publicação e o site perdia a interatividade. O restore aqui é rápido, pois reaproveita o de cima.
RUN dotnet publish src/AtelieMarylu.Web/AtelieMarylu.Web.csproj -c Release -a $TARGETARCH -o /app

# ---- Execução ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# Pasta das fotos dos produtos (vira volume no compose). Criada aqui para pertencer ao usuário "app",
# que não é root: se alguém explorar uma falha na aplicação, não ganha controle do container.
# O uid 1654 fica escrito aqui (e não a variável APP_UID da imagem) porque o servidor depende dele: o certificado do
# Data Protection pertence a esse uid (AML-0051). Mudar exige mudar também o KeyProtectionCertificate.ContainerUserId
# e o dono dos arquivos no servidor; o DeploySafetyTests confere.
RUN mkdir -p /app/wwwroot/uploads && chown -R 1654 /app/wwwroot/uploads
USER 1654

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080

ENTRYPOINT ["dotnet", "AtelieMarylu.Web.dll"]
