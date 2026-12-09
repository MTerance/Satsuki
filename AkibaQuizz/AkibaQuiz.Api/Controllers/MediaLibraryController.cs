using AkibaQuiz.Api.Security;
using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrchardCore.Admin;
using OrchardCore.Environment.Shell;
using OrchardCore.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AkibaQuiz.Api.Controllers;

[Authorize]
public sealed class MediaLibraryController : Controller
{
    private readonly IMediaLibraryReader
        _libraryReader;

    private readonly MediaLibraryQueryService
        _queryService;

    private readonly IAuthorizationService
        _authorizationService;

    private readonly IShellFeaturesManager
        _shellFeaturesManager;


    public MediaLibraryController(
        IMediaLibraryReader libraryReader,
        MediaLibraryQueryService queryService,
        IAuthorizationService authorizationService,
        IShellFeaturesManager shellFeaturesManager)
    {
        _libraryReader = libraryReader;

        _queryService = queryService;

        _authorizationService =
            authorizationService;

        _shellFeaturesManager =
            shellFeaturesManager;
    }


    [Admin("AkibaQuizz/Media/Browse")]
    [HttpGet]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Browse(
        [FromQuery] string? folder = null,
        [FromQuery] string? search = null,
        [FromQuery] string kind = "All",
        [FromQuery] string sort = "NameAsc",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 24,
        CancellationToken ct = default)
    {
        // ========================================
        // 1. PERMISSIONS GENERALES
        // ========================================

        if (!await _authorizationService.AuthorizeAsync(
                User,
                QuizPermissions.ManageQuizQuestions))
        {
            return Forbid();
        }

        if (!await _authorizationService.AuthorizeAsync(
                User,
                MediaPermissions.ManageMedia))
        {
            return Forbid();
        }


        // ========================================
        // 2. VALIDATION DES PARAMETRES
        // ========================================

        if (!ModelState.IsValid)
        {
            return BadRequest(new
            {
                errorCode = "InvalidRequest"
            });
        }

        folder ??= string.Empty;

        search = search?.Trim() ?? string.Empty;

        if (search.Length >
            MediaLibraryQueryService.MaxSearchLength)
        {
            return BadRequest(new
            {
                errorCode = "InvalidSearch"
            });
        }

        if (!MediaLibraryQueryService.IsValidKind(kind))
        {
            return BadRequest(new
            {
                errorCode = "InvalidKind"
            });
        }

        if (!MediaLibraryQueryService.IsValidSort(sort))
        {
            return BadRequest(new
            {
                errorCode = "InvalidSort"
            });
        }


        // ========================================
        // 3. VALIDATION DU DOSSIER
        // ========================================

        var normalizedFolder = string.Empty;

        if (folder.Length > 0 &&
            !MediaPathValidator.TryNormalize(
                folder,
                out normalizedFolder))
        {
            return BadRequest(new
            {
                errorCode = "InvalidFolder"
            });
        }

        if (!await _authorizationService.AuthorizeAsync(
                User,
                MediaPermissions.ManageMediaFolder,
                (object)normalizedFolder))
        {
            return Forbid();
        }


        // ========================================
        // 4. DETECTION DE SECURE MEDIA
        // ========================================

        var enabledFeatures = await _shellFeaturesManager
            .GetEnabledFeaturesAsync();

        var secureMediaEnabled = enabledFeatures.Any(
            feature =>
                feature.Id ==
                    "OrchardCore.Media.Security");


        // ========================================
        // 5. CONSULTATION DU STOCKAGE
        // ========================================

        var entries = await _libraryReader
            .ReadFolderAsync(normalizedFolder, ct);

        if (entries is null)
        {
            return NotFound(new
            {
                errorCode = "FolderNotFound"
            });
        }


        // ========================================
        // 6. FILTRAGE DES PERMISSIONS
        // ========================================

        var authorizedEntries =
            new List<MediaLibraryEntry>();

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();

            if (!await _authorizationService.AuthorizeAsync(
                    User,
                    MediaPermissions.ManageMediaFolder,
                    (object)entry.Path))
            {
                continue;
            }

            if (!entry.IsDirectory &&
                secureMediaEnabled &&
                !await _authorizationService.AuthorizeAsync(
                    User,
                    MediaPermissions.ViewMedia,
                    (object)entry.Path))
            {
                continue;
            }

            authorizedEntries.Add(entry);
        }


        // ========================================
        // 7. RECHERCHE, FILTRES ET PAGINATION
        // ========================================

        var result = _queryService.BuildPage(
            authorizedEntries,
            normalizedFolder,
            search,
            kind,
            sort,
            page,
            pageSize);

        return Json(result);
    }
}