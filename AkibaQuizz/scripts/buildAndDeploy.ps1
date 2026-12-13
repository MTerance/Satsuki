docker compose build

if ($LASTEXITCODE -ne 0) {
    throw "Docker Build en echec."
}

docker compose up -d

if ($LASTEXITCODE -ne 0) {
    throw "Docker Up en echec."
}

docker compose ps