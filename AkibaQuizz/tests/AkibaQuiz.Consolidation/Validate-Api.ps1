#Requires -Version 7.0

<#
    AkibaQuiz.Consolidation
    Validate-Api.ps1
    Version : 2.0.1

    Modes :
      - Administration (lecture seule)
      - Catalogue Ciel (lecture seule)
      - Associations multimedias (ecriture)

    TP I.3.6.7.4.4.8.6
#>

param(
    [string]$BaseUrl = 'http://localhost:8092',

    [string]$AdminKey = $env:AKIBA_ADMIN_API_KEY,

    [string]$CielKey = $env:AKIBA_CIEL_READ_API_KEY,

    [switch]$CielCatalogTests,

    [switch]$MediaWriteTests,

    [switch]$ConfirmIsolatedTestInstance,

    [long]$TestCategoryId = 0,

    [long[]]$TestMediaIds = @()
)

$ErrorActionPreference = 'Stop'
$BaseUrl = $BaseUrl.TrimEnd('/')

# ==========================================
# 01 - PRECONDITIONS
# ==========================================

if ($CielCatalogTests -and $MediaWriteTests) {
    throw "Selectionner un seul mode de test."
}

if (-not $CielCatalogTests -and
    [string]::IsNullOrWhiteSpace($AdminKey)) {

    throw "Definir AKIBA_ADMIN_API_KEY."
}

if ($CielCatalogTests -and
    [string]::IsNullOrWhiteSpace($CielKey)) {

    throw "Definir AKIBA_CIEL_READ_API_KEY."
}

if ($MediaWriteTests) {

    if (-not $ConfirmIsolatedTestInstance) {
        throw "Les tests d'ecriture exigent une instance de test isolee."
    }

    if ($TestCategoryId -le 0) {
        throw "Categorie de test invalide."
    }

    if ($TestMediaIds.Count -lt 7) {
        throw "Sept medias distincts minimum sont necessaires."
    }

    if (
        @($TestMediaIds | Sort-Object -Unique).Count `
            -ne $TestMediaIds.Count
    ) {
        throw "Identifiants medias dupliques."
    }

    if (
        @($TestMediaIds | Where-Object { $_ -le 0 }).Count -gt 0
    ) {
        throw "Identifiants medias invalides."
    }
}

$adminHeaders = @{
    'X-Akiba-Admin-Key' = $AdminKey
}

$cielHeaders = @{
    'X-Akiba-Ciel-Key' = $CielKey
}

$script:Results = [System.Collections.Generic.List[object]]::new()

$script:CreatedResources = [System.Collections.Generic.List[object]]::new()

$script:RunMarker = "AQS_HTTP_TEST_$([guid]::NewGuid().ToString('N'))"

# ==========================================
# 02 - MOTEUR HTTP
# ==========================================

function Invoke-Api {

    param(
        [string]$Method = 'GET',

        [string]$Path,

        [hashtable]$Headers = @{},

        [object]$Body
    )

    $parameters = @{
        Uri = "$BaseUrl$Path"
        Method = $Method
        Headers = $Headers
        SkipHttpErrorCheck = $true
        MaximumRedirection = 0
        TimeoutSec = 60
        ErrorAction = 'Stop'
    }

    if ($PSBoundParameters.ContainsKey('Body')) {

        $parameters.ContentType = 'application/json'

        $parameters.Body = ConvertTo-Json `
            -InputObject $Body `
            -Depth 20 `
            -Compress
    }

    $response = Invoke-WebRequest @parameters

    $json = $null

    if (-not [string]::IsNullOrWhiteSpace($response.Content)) {

        try {
            $json = ConvertFrom-Json `
                -InputObject $response.Content `
                -NoEnumerate
        }
        catch {
            $json = $null
        }
    }

    return [PSCustomObject]@{
        Status = [int]$response.StatusCode
        Json = $json
        NoStore = (
            ($response.Headers['Cache-Control'] -join ',') `
                -match '\bno-store\b'
        )
        Content = if ([int]$response.StatusCode -ge 400) {
			"Erreur HTTP $([int]$response.StatusCode) - consulter les journaux serveur securises."} 
			else 
			{
				""
			}
    }
}

# ==========================================
# 03 - ASSERTIONS
# ==========================================

function Add-TestResult {

    param(
        [string]$Scope,

        [string]$TestId,

        [string]$Description,

        [int]$Expected,

        [int]$Actual,

        [bool]$BusinessValid = $true,

        [string]$Details = ''
    )

    $passed = (
        $Expected -eq $Actual -and $BusinessValid
    )

    $result = [PSCustomObject]@{
        Scope = $Scope
        Test = $TestId
        Description = $Description
        Expected = $Expected
        Actual = $Actual
        Result = if ($passed) { 'PASS' } else { 'FAIL' }
        Details = $Details
    }

    $script:Results.Add($result)

    $color = if ($passed) { 'Green' } else { 'Red' }

    Write-Host `
        "[$Scope/$TestId] $($result.Result) - $Description" `
        -ForegroundColor $color

    if (-not $passed -and $Details) {
        Write-Host "    $Details"
    }
}

function Show-TestSummary {

    $script:Results |
        Format-Table `
            Scope, Test, Expected, Actual, Result, Description `
            -AutoSize

    $passed = @(
        $script:Results | Where-Object Result -eq 'PASS'
    ).Count

    $failed = @(
        $script:Results | Where-Object Result -eq 'FAIL'
    ).Count

    Write-Host "`n=== BILAN ==="
    Write-Host "PASS : $passed"
    Write-Host "FAIL : $failed"
    Write-Host "TOTAL : $($script:Results.Count)"
}

# ==========================================
# 04 - MODE ADMIN
# ==========================================

function Test-AdminApi {

    $routes = @(
        '/api/admin/games',
        '/api/admin/questions-answers',
        '/api/admin/qcm'
    )

    $index = 0

    foreach ($route in $routes) {

        $index++

        $anonymous = Invoke-Api -Path $route

        Add-TestResult `
            -Scope 'ADMIN' `
            -TestId "A$($index)01" `
            -Description "$route sans cle" `
            -Expected 401 `
            -Actual $anonymous.Status `
            -BusinessValid $anonymous.NoStore

        $authenticated = Invoke-Api `
            -Path $route `
            -Headers $adminHeaders

        Add-TestResult `
            -Scope 'ADMIN' `
            -TestId "A$($index)02" `
            -Description "$route avec cle" `
            -Expected 200 `
            -Actual $authenticated.Status `
            -BusinessValid $authenticated.NoStore
    }

    $missing = Invoke-Api `
        -Path '/api/admin/games/9223372036854775807' `
        -Headers $adminHeaders

    Add-TestResult `
        -Scope 'ADMIN' `
        -TestId 'A401' `
        -Description 'Game inexistant' `
        -Expected 404 `
        -Actual $missing.Status
}

# ==========================================
# 05 - MODE CATALOGUE CIEL
# ==========================================

function Test-CielCatalog {

    $route = '/api/catalog/games'

    $anonymous = Invoke-Api -Path $route

    Add-TestResult `
        -Scope 'CIEL' `
        -TestId 'C01' `
        -Description 'Catalogue sans cle' `
        -Expected 401 `
        -Actual $anonymous.Status `
        -BusinessValid $anonymous.NoStore

    $catalog = Invoke-Api `
        -Path $route `
        -Headers $cielHeaders

    Add-TestResult `
        -Scope 'CIEL' `
        -TestId 'C02' `
        -Description 'Catalogue authentifie' `
        -Expected 200 `
        -Actual $catalog.Status `
        -BusinessValid (
            $catalog.NoStore -and
            $catalog.Json -is [array]
        )

    if ($catalog.Status -ne 200) {
        return
    }

    foreach ($game in $catalog.Json) {

        $validSummary = (
            [long]$game.id -gt 0 -and
            -not [string]::IsNullOrWhiteSpace($game.name) -and
            $null -ne $game.roundCount -and
            $null -ne $game.questionCount -and
            $game.roundCount -ge 0 -and
            $game.questionCount -ge 0
        )

        Add-TestResult `
            -Scope 'CIEL' `
            -TestId "C03-$($game.id)" `
            -Description 'GameSummaryDto' `
            -Expected 200 `
            -Actual 200 `
            -BusinessValid $validSummary

        $full = Invoke-Api `
            -Path "$route/$($game.id)" `
            -Headers $cielHeaders

        $validFull = $false

        if ($full.Status -eq 200 -and $null -ne $full.Json) {

            $rounds = @($full.Json.rounds)

            $questionCount = 0

            foreach ($round in $rounds) {
                $questionCount += @(
                    $round.questions |
                        Where-Object { $null -ne $_ }
                ).Count
            }

            $validFull = (
                $null -ne $full.Json.rounds -and
                [long]$full.Json.id -eq [long]$game.id -and
                $full.Json.name -ceq $game.name -and
                $rounds.Count -eq $game.roundCount -and
                $questionCount -eq $game.questionCount
            )
        }

        Add-TestResult `
            -Scope 'CIEL' `
            -TestId "C04-$($game.id)" `
            -Description 'GameFullDto coherent' `
            -Expected 200 `
            -Actual $full.Status `
            -BusinessValid ($validFull -and $full.NoStore)

        $manifest = Invoke-Api `
            -Path "$route/$($game.id)/media" `
            -Headers $cielHeaders

        Add-TestResult `
            -Scope 'CIEL' `
            -TestId "C05-$($game.id)" `
            -Description 'Manifeste multimedia' `
            -Expected 200 `
            -Actual $manifest.Status `
            -BusinessValid $manifest.NoStore
    }

    $missing = Invoke-Api `
        -Path "$route/9223372036854775807" `
        -Headers $cielHeaders

    Add-TestResult `
        -Scope 'CIEL' `
        -TestId 'C06' `
        -Description 'Game inexistant' `
        -Expected 404 `
        -Actual $missing.Status
}

# ==========================================
# 06 - FIXTURES MULTIMEDIAS
# ==========================================

function Initialize-MediaFixtures {

    $script:MediaPhases = @(
        'BeforeQuestion',
        'DuringQuestion',
        'BeforeAnswer',
        'DuringAnswer',
        'AfterAnswer'
    )

    $script:MediaFixtures = @(
        foreach ($mediaId in $TestMediaIds) {

            foreach ($phase in $script:MediaPhases) {

                @{
                    idMedia = $mediaId
                    typeDisplay = $phase
                }
            }
        }
    )

    $script:Media30 = @(
        $script:MediaFixtures | Select-Object -First 30
    )

    $script:Media31 = @(
        $script:MediaFixtures | Select-Object -First 31
    )

    $script:Media5 = @(
        $script:MediaFixtures | Select-Object -First 5
    )

    $script:Media1 = @(
        @{
            idMedia = $TestMediaIds[0]
            typeDisplay = 'DuringQuestion'
        }
    )

    $script:MediaUpdated = @(
        @{
            idMedia = $TestMediaIds[1]
            typeDisplay = 'AfterAnswer'
        },
        @{
            idMedia = $TestMediaIds[2]
            typeDisplay = 'BeforeAnswer'
        }
    )

    if ($script:Media30.Count -ne 30 -or
        $script:Media31.Count -ne 31) {

        throw "Fixtures multimedias incompletes."
    }

    Write-Host "`n=== FIXTURES ==="
    Write-Host "Phases : $($script:MediaPhases.Count)"
    Write-Host "Associations : $($script:MediaFixtures.Count)"
    Write-Host "Limite valide : $($script:Media30.Count)"
    Write-Host "Hors limite : $($script:Media31.Count)"
}

# ==========================================
# 07 - CONSTRUCTION DES REQUETES
# ==========================================

function New-MediaAssociation {

    param(
        [long]$Id,

        [AllowNull()]
        [AllowEmptyString()]
        [object]$Phase
    )

    return @{
        idMedia = $Id
        typeDisplay = $Phase
    }
}

function New-QuestionPayload {

    param(
        [string]$Kind,

        [string]$TestId,

        [AllowNull()]
        [object]$Medias
    )

    $payload = @{
        question = "$script:RunMarker $Kind $TestId"
        idCategory = $TestCategoryId
        tagIds = @()
        medias = $Medias
    }

    if ($Kind -eq 'QA') {

        $payload.answer = 'Reponse automatique de test'

    } else {

        $payload.answers = @(
            @{
                answer = 'Proposition correcte'
                isTrue = $true
            },
            @{
                answer = 'Proposition incorrecte'
                isTrue = $false
            }
        )
    }

    return $payload
}

# ==========================================
# 08 - COMPARAISON DES ASSOCIATIONS
# ==========================================

function Test-MediaEquality {

    param(
        [AllowNull()]
        [object]$Actual,

        [AllowNull()]
        [object]$Expected
    )

    if ($null -eq $Actual) {
        return $false
    }

    $actualKeys = @(
        $Actual | ForEach-Object {
            "$($_.idMedia):$($_.typeDisplay)"
        } | Sort-Object -CaseSensitive
    )

    $expectedKeys = @(
        $Expected | ForEach-Object {
            "$($_.idMedia):$($_.typeDisplay)"
        } | Sort-Object -CaseSensitive
    )

    if ($actualKeys.Count -ne $expectedKeys.Count) {
        return $false
    }

    for ($i = 0; $i -lt $expectedKeys.Count; $i++) {

        if ($actualKeys[$i] -cne $expectedKeys[$i]) {
            return $false
        }
    }

    return $true
}

# ==========================================
# 09 - EXECUTION POST
# ==========================================

function Test-CreateQuestion {

    param(
        [string]$Kind,

        [string]$Route,

        [string]$TestId,

        [string]$Description,

        [int]$Expected,

        [AllowNull()]
        [object]$Medias
    )

    $payload = New-QuestionPayload `
        -Kind $Kind `
        -TestId $TestId `
        -Medias $Medias

    $response = Invoke-Api `
        -Method 'POST' `
        -Path $Route `
        -Headers $adminHeaders `
        -Body $payload

    $valid = $true
    $createdId = 0

    # Enregistrer toute creation, meme inattendue.
    if ($response.Status -ge 200 -and $response.Status -lt 300) {

        if ($null -ne $response.Json.id) {

            $createdId = [long]$response.Json.id

            if ($createdId -gt 0) {

                $script:CreatedResources.Add(
                    [PSCustomObject]@{
                        Kind = $Kind
                        Route = $Route
                        Id = $createdId
                    }
                )
            }
        }

        if ($createdId -le 0) {
            $valid = $false
        }
    }

    # Verifier la persistance reelle des creations valides.
    if ($Expected -eq 201 -and
        $response.Status -eq 201 -and
        $createdId -gt 0) {

        $read = Invoke-Api `
            -Path "$Route/$createdId" `
            -Headers $adminHeaders

        $valid = (
            $read.Status -eq 200 -and
            $read.Json.question -ceq $payload.question -and
            (Test-MediaEquality `
                -Actual $read.Json.medias `
                -Expected $Medias)
        )
    }

    $details = ''

    if ($Expected -ne $response.Status -or -not $valid) {
        $details = $response.Content
    }

    Add-TestResult `
        -Scope $Kind `
        -TestId $TestId `
        -Description $Description `
        -Expected $Expected `
        -Actual $response.Status `
        -BusinessValid $valid `
        -Details $details

    return [PSCustomObject]@{
        Id = $createdId
        Status = $response.Status
    }
}

# ==========================================
# 10 - EXECUTION PUT
# ==========================================

function Test-UpdateQuestion {

    param(
        [string]$Kind,

        [string]$Route,

        [long]$Id,

        [string]$TestId,

        [string]$Description,

        [int]$Expected,

        [AllowNull()]
        [object]$Medias
    )

    $payload = New-QuestionPayload `
        -Kind $Kind `
        -TestId $TestId `
        -Medias $Medias

    $response = Invoke-Api `
        -Method 'PUT' `
        -Path "$Route/$Id" `
        -Headers $adminHeaders `
        -Body $payload

    $details = ''

    if ($Expected -ne $response.Status) {
        $details = $response.Content
    }

    Add-TestResult `
        -Scope $Kind `
        -TestId $TestId `
        -Description $Description `
        -Expected $Expected `
        -Actual $response.Status `
        -Details $details
}

# ==========================================
# 11 - SCENARIOS MULTIMEDIAS
# ==========================================

function Test-MediaQuestionType {

    param(
        [string]$Kind,

        [string]$Route
    )

    $mediaId = $TestMediaIds[0]

    $scenarios = @(

        @{ Id='M01'; Description='Sans media';
           Expected=201; Medias=@() },

        @{ Id='M02'; Description='Phase officielle';
           Expected=201; Medias=$script:Media1 },

        @{ Id='M03'; Description='Cinq phases';
           Expected=201; Medias=$script:Media5 },

        @{ Id='M04'; Description='Phase inconnue';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId 'UnknownPhase'
           ) },

        @{ Id='M05'; Description='Phase minuscule';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId 'duringquestion'
           ) },

        @{ Id='M06'; Description='Phase majuscule';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId 'DURINGQUESTION'
           ) },

        @{ Id='M07'; Description='Espace initial';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId ' DuringQuestion'
           ) },

        @{ Id='M08'; Description='Espace final';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId 'DuringQuestion '
           ) },

        @{ Id='M09'; Description='Phase vide';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId ''
           ) },

        @{ Id='M10'; Description='Phase null';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId $null
           ) },

        @{ Id='M11'; Description='Phase espaces';
           Expected=400; Medias=@(
               New-MediaAssociation $mediaId '   '
           ) },

        @{ Id='M12'; Description='Phase absente';
           Expected=400; Medias=@(
               @{ idMedia=$mediaId }
           ) },

        @{ Id='M13'; Description='Association null';
           Expected=400; Medias=@($null) },

        @{ Id='M14'; Description='Collection null';
           Expected=400; Medias=$null },

        @{ Id='M15'; Description='Association dupliquee';
           Expected=400; Medias=@(
               $script:Media1[0],
               $script:Media1[0]
           ) },

        @{ Id='M16'; Description='Media ID zero';
           Expected=400; Medias=@(
               New-MediaAssociation 0 'DuringQuestion'
           ) },

        @{ Id='M17'; Description='Media ID negatif';
           Expected=400; Medias=@(
               New-MediaAssociation -1 'DuringQuestion'
           ) },

        @{ Id='M18'; Description='Media inexistant';
           Expected=400; Medias=@(
               New-MediaAssociation `
                   ([long]::MaxValue) 'DuringQuestion'
           ) },

        @{ Id='M19'; Description='30 associations';
           Expected=201; Medias=$script:Media30 },

        @{ Id='M20'; Description='31 associations';
           Expected=400; Medias=$script:Media31 }
    )

    $targetId = 0

    foreach ($scenario in $scenarios) {

        $creation = Test-CreateQuestion `
            -Kind $Kind `
            -Route $Route `
            -TestId $scenario.Id `
            -Description $scenario.Description `
            -Expected $scenario.Expected `
            -Medias $scenario.Medias

        if ($scenario.Id -eq 'M19' -and
            $creation.Status -eq 201) {

            $targetId = $creation.Id
        }
    }

    if ($targetId -le 0) {
        throw "[$Kind] M19 indispensable aux tests M21-M28."
    }

    # M21 - Modification valide

    Test-UpdateQuestion `
        -Kind $Kind `
        -Route $Route `
        -Id $targetId `
        -TestId 'M21' `
        -Description 'Modification valide' `
        -Expected 204 `
        -Medias $script:MediaUpdated

    # M22 - Relecture

    $read = Invoke-Api `
        -Path "$Route/$targetId" `
        -Headers $adminHeaders

    $expectedPayload = New-QuestionPayload `
        -Kind $Kind `
        -TestId 'M21' `
        -Medias $script:MediaUpdated

    Add-TestResult `
        -Scope $Kind `
        -TestId 'M22' `
        -Description 'Persistance modification' `
        -Expected 200 `
        -Actual $read.Status `
        -BusinessValid (
            $read.Json.question -ceq $expectedPayload.question -and
            (Test-MediaEquality `
                -Actual $read.Json.medias `
                -Expected $script:MediaUpdated)
        )

    # M23 - Phase invalide

    Test-UpdateQuestion `
        -Kind $Kind `
        -Route $Route `
        -Id $targetId `
        -TestId 'M23' `
        -Description 'Modification phase invalide' `
        -Expected 400 `
        -Medias @(
            New-MediaAssociation $mediaId 'InvalidPhase'
        )

    # M24 - Doublon

    Test-UpdateQuestion `
        -Kind $Kind `
        -Route $Route `
        -Id $targetId `
        -TestId 'M24' `
        -Description 'Modification avec doublon' `
        -Expected 400 `
        -Medias @(
            $script:Media1[0],
            $script:Media1[0]
        )

    # M25 - Depassement limite

    Test-UpdateQuestion `
        -Kind $Kind `
        -Route $Route `
        -Id $targetId `
        -TestId 'M25' `
        -Description 'Modification 31 associations' `
        -Expected 400 `
        -Medias $script:Media31

    # M26 - Controle de non-mutation

    $read = Invoke-Api `
        -Path "$Route/$targetId" `
        -Headers $adminHeaders

    Add-TestResult `
        -Scope $Kind `
        -TestId 'M26' `
        -Description 'Etat conserve apres rejets' `
        -Expected 200 `
        -Actual $read.Status `
        -BusinessValid (
            $read.Json.question -ceq $expectedPayload.question -and
            (Test-MediaEquality `
                -Actual $read.Json.medias `
                -Expected $script:MediaUpdated)
        )

    # M27 - Suppression

    $deleted = Invoke-Api `
        -Method 'DELETE' `
        -Path "$Route/$targetId" `
        -Headers $adminHeaders

    Add-TestResult `
        -Scope $Kind `
        -TestId 'M27' `
        -Description 'Suppression' `
        -Expected 204 `
        -Actual $deleted.Status

    # M28 - Verification suppression

    $missing = Invoke-Api `
        -Path "$Route/$targetId" `
        -Headers $adminHeaders

    Add-TestResult `
        -Scope $Kind `
        -TestId 'M28' `
        -Description 'Question supprimee' `
        -Expected 404 `
        -Actual $missing.Status
}

# ==========================================
# 12 - NETTOYAGE
# ==========================================

function Remove-TestResources {

    Write-Host "`n=== NETTOYAGE ===" `
        -ForegroundColor Cyan

    $failures = 0

    foreach ($resource in $script:CreatedResources) {

        $path = "$($resource.Route)/$($resource.Id)"

        try {

            $read = Invoke-Api `
                -Path $path `
                -Headers $adminHeaders

            if ($read.Status -eq 404) {
                Write-Host "$path : deja supprime"
                continue
            }

            if ($read.Status -ne 200 -or
                -not ([string]$read.Json.question).StartsWith(
                    $script:RunMarker,
                    [System.StringComparison]::Ordinal
                )) {

                throw "Propriete de la ressource non confirmee."
            }

            $deleted = Invoke-Api `
                -Method 'DELETE' `
                -Path $path `
                -Headers $adminHeaders

            if ($deleted.Status -ne 204) {
                throw "Suppression HTTP $($deleted.Status)"
            }

            $verify = Invoke-Api `
                -Path $path `
                -Headers $adminHeaders

            if ($verify.Status -ne 404) {
                throw "Verification HTTP $($verify.Status)"
            }

            Write-Host "$path : PASS" `
                -ForegroundColor Green
        }
        catch {

            $failures++

            Write-Warning "$path : $_"
        }
    }

    Write-Host "Nettoyage - erreurs : $failures"

    if ($failures -gt 0) {
        throw "Nettoyage incomplet."
    }
}

# ==========================================
# 13 - EXECUTION PRINCIPALE
# ==========================================

Write-Host "`nAKIBAQUIZZ - VALIDATE API 2.0.0" `
    -ForegroundColor Cyan

if ($MediaWriteTests) {

    Initialize-MediaFixtures

    Write-Host "RunMarker : $script:RunMarker"

    try {

        Test-MediaQuestionType `
            -Kind 'QA' `
            -Route '/api/admin/questions-answers'

        Test-MediaQuestionType `
            -Kind 'QCM' `
            -Route '/api/admin/qcm'
    }
    finally {

        Remove-TestResources
    }

    if ($script:Results.Count -ne 56) {
        throw "Nombre de scenarios incomplet."
    }

} elseif ($CielCatalogTests) {

    Test-CielCatalog

} else {

    Test-AdminApi
}

Show-TestSummary

$failed = @(
    $script:Results | Where-Object Result -eq 'FAIL'
).Count

if ($failed -gt 0) {

    throw "$failed controle(s) en echec."
}

Write-Host "`nVALIDATION GLOBALE : PASS" `
    -ForegroundColor Green