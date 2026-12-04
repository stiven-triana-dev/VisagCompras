FROM mcr.microsoft.com/dotnet/sdk:10.0 AS compilar
WORKDIR /fuente
COPY src/VisagCompras.Api/VisagCompras.Api.csproj src/VisagCompras.Api/
RUN dotnet restore src/VisagCompras.Api/VisagCompras.Api.csproj
COPY src/ src/
RUN dotnet publish src/VisagCompras.Api/VisagCompras.Api.csproj -c Release -o /publicado --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=compilar /publicado .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "VisagCompras.Api.dll"]
