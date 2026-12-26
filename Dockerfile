FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["GallowsGame.csproj", "./"]
RUN dotnet restore "GallowsGame.csproj"

COPY . .
RUN dotnet publish "GallowsGame.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Npgsql may attempt PostgreSQL GSSAPI/GSS encryption negotiation.
# Include the runtime library to avoid libgssapi_krb5.so.2 load warnings.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "GallowsGame.dll"]
