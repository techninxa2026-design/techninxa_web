FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY techninxa/techninxa.csproj techninxa/
RUN dotnet restore techninxa/techninxa.csproj
COPY techninxa/ techninxa/
RUN dotnet publish techninxa/techninxa.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
USER root
RUN set -eux; \
    find /etc/apt -type f \( -name '*.sources' -o -name '*.list' \) -exec sed -i \
        -e 's|http://archive.ubuntu.com/ubuntu|https://archive.ubuntu.com/ubuntu|g' \
        -e 's|http://security.ubuntu.com/ubuntu|https://security.ubuntu.com/ubuntu|g' {} +; \
    apt-get -o Acquire::Retries=5 -o Acquire::https::Timeout=45 update; \
    apt-get -o Acquire::Retries=5 -o Acquire::https::Timeout=45 install -y --no-install-recommends \
        tesseract-ocr tesseract-ocr-eng imagemagick; \
    rm -rf /var/lib/apt/lists/*
COPY --from=build /out/ .
RUN mkdir -p /app/wwwroot/uploads /app/App_Data/Manpower/Permits /var/lib/techninxa/keys && chown -R app:app /app/wwwroot/uploads /app/App_Data /var/lib/techninxa
USER app
ENV ASPNETCORE_HTTP_PORTS=8080 ASPNETCORE_ENVIRONMENT=Production TZ=Asia/Dhaka
EXPOSE 8080
ENTRYPOINT ["dotnet", "techninxa.dll"]
