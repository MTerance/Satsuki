# Étape 1 : compilation
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY . .

RUN dotnet restore AkibaQuiz.Web/AkibaQuiz.Web.csproj

RUN dotnet publish AkibaQuiz.Web/AkibaQuiz.Web.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# Étape 2 : image d'exécution
FROM mcr.microsoft.com/dotnet/aspnet:10.0

WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
	curl \
	ffmpeg \
    && rm -rf /var/lib/apt/lists/*

RUN mkdir -p \
    /app/MediaCache \
    /tmp/akiba-media


COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080

EXPOSE 8080

ENTRYPOINT ["dotnet", "AkibaQuiz.Web.dll"]
