if (
    [string]::IsNullOrWhiteSpace($db) -or
    -not (Test-Path $db)
) {
    throw "La variable `$db doit designer la base SQLite existante."
}

Write-Host "`n=== BASE SQLITE ===" -ForegroundColor Cyan

Write-Host $db

@'
SELECT
    Id,
    Name
FROM Categories
ORDER BY Id
LIMIT 20;

SELECT
    m.Id,
    m.Filename,
    t.Name AS TypeMedia
FROM Medias m
INNER JOIN TypeMedia t
    ON t.Id = m.IdTypeMedia
ORDER BY m.Id
LIMIT 20;

SELECT
    COUNT(*) AS TotalMedias
FROM Medias;

SELECT
    TypeDisplay,
    COUNT(*) AS Total
FROM MediaQuizz
GROUP BY TypeDisplay
ORDER BY TypeDisplay;

PRAGMA integrity_check;

PRAGMA foreign_key_check;
'@ | sqlite3 -header -column "$db"