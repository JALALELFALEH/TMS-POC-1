FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src
COPY . .
RUN dotnet restore TmsPro.slnx --locked-mode \
    && dotnet publish src/TmsPro.Api/TmsPro.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7
WORKDIR /app
COPY --from=build /out .
RUN install -d -m 0700 -o "$APP_UID" /var/lib/tmspro/keys
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TmsPro.Api.dll"]
