docker compose build

if ($LASTEXITCODE -ne 0) {
    throw "Docker build en echec."
}

docker compose up -d

docker compose ps