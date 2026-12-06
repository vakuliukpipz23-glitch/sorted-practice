
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build

WORKDIR /src

COPY . .

RUN dotnet restore src/TsvExternalSort.Cli/TsvExternalSort.Cli.csproj

RUN dotnet publish src/TsvExternalSort.Cli/TsvExternalSort.Cli.csproj \
    -c Release \
    -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final

WORKDIR /app

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "TsvExternalSort.Cli.dll"]
