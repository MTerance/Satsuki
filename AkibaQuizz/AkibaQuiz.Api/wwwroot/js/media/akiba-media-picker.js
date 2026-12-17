// ============================================
// AKIBA QUIZ SHOW
// Media Picker
// Version 1.3.0
// Sélection des médias
// ============================================
import {

    openMediaPreview,

    closeMediaPreview,

    formatServerMediaDetails,

    formatSize,

    getLocalMediaUrl

} from "./akiba-media-preview.js?v=1.0.0";

const SEARCH_DELAY = 300;

const DEFAULT_PAGE_SIZE = 24;

const MAX_PAGE_SIZE = 30;

const SVG_NS = "http://www.w3.org/2000/svg";

const instances = new Map();


// ============================================
// ICONOGRAPHIE
// ============================================

const ICONS = {

    Folder: [
        "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v10H3z"
    ],

    Image: [
        "M3 3h18v18H3z",
        "M3 17l5-5 4 4 4-6 5 7",
        "M8 7h.01"
    ],

    Video: [
        "M3 3h18v18H3z",
        "M7 3v18",
        "M17 3v18",
        "M3 8h4",
        "M17 8h4",
        "M3 16h4",
        "M17 16h4",
        "M10 8l5 4-5 4z"
    ],

    Audio: [
        "M9 18V5l12-2v13",
        "M9 18a3 2 0 1 1-3-2h3",
        "M21 16a3 2 0 1 1-3-2h3"
    ]
};

const TYPE_LABELS = {

    Image: "IMAGE",

    Video: "VIDÉO",

    Audio: "AUDIO"
};


// ============================================
// DOM HELPERS
// ============================================

function createElement(tag, className, text) {

    const element = document.createElement(tag);

    if (className) {
        element.className = className;
    }

    if (text !== undefined) {
        element.textContent = text;
    }

    return element;
}


function createIcon(kind, className) {

    const svg = document.createElementNS(
        SVG_NS,
        "svg"
    );

    svg.setAttribute("viewBox", "0 0 24 24");

    svg.setAttribute("fill", "none");

    svg.setAttribute("stroke", "currentColor");

    svg.setAttribute("stroke-width", "1.5");

    svg.setAttribute("stroke-linecap", "round");

    svg.setAttribute("stroke-linejoin", "round");

    svg.setAttribute("class", className);

    svg.setAttribute("aria-hidden", "true");

    const paths = ICONS[kind] || ICONS.Image;

    for (const definition of paths) {

        const path = document.createElementNS(
            SVG_NS,
            "path"
        );

        path.setAttribute("d", definition);

        svg.appendChild(path);
    }

    return svg;
}

function normalizePageSize(value) {

    const size = Number.parseInt(value, 10);

    if (!Number.isFinite(size)) {
        return DEFAULT_PAGE_SIZE;
    }

    return Math.max(
        1,
        Math.min(MAX_PAGE_SIZE, size)
    );
}

// ============================================
// INITIALISATION DU COMPOSANT
// ============================================

function initializeMediaPicker(dialog) {

    if (dialog.dataset.mpInitialized === "true") {
        return;
    }

    const elements = {

        body: dialog.querySelector("[data-mp-body]"),

        search: dialog.querySelector("[data-mp-search]"),

        sort: dialog.querySelector("[data-mp-sort]"),

        root: dialog.querySelector("[data-mp-root]"),

        parent: dialog.querySelector("[data-mp-parent]"),

        currentFolder: dialog.querySelector(
            "[data-mp-current-folder]"
        ),

        folders: dialog.querySelector(
            "[data-mp-folders]"
        ),

        grid: dialog.querySelector("[data-mp-grid]"),

        status: dialog.querySelector("[data-mp-status]"),

        summary: dialog.querySelector("[data-mp-summary]"),

        refresh: dialog.querySelector("[data-mp-refresh]"),

        previous: dialog.querySelector(
            "[data-mp-previous]"
        ),

        next: dialog.querySelector("[data-mp-next]"),

        pageLabel: dialog.querySelector(
            "[data-mp-page-label]"
        ),

        selectionPanel: dialog.querySelector(
            "[data-mp-selection-panel]"
        ),

        selectionPanelCount: dialog.querySelector(
            "[data-mp-selection-panel-count]"
        ),

        selectionList: dialog.querySelector(
            "[data-mp-selection-list]"
        ),

        selectionCount: dialog.querySelector(
            "[data-mp-selection-count]"
        ),

        selectionMessage: dialog.querySelector(
            "[data-mp-selection-message]"
        ),

        clearSelection: dialog.querySelector(
            "[data-mp-clear-selection]"
        ),

        confirm: dialog.querySelector(
            "[data-mp-confirm]"
        )
    };

    const missing = Object.entries(elements)
        .filter(([, value]) => !value)
        .map(([key]) => key);

    if (missing.length > 0) {

        console.error(
            "MediaPicker : éléments manquants",
            missing
        );

        return;
    }

    let browseUrl;

    try {

        browseUrl = new URL(
            dialog.dataset.browseUrl,
            document.baseURI
        );

        if (browseUrl.origin !== location.origin) {

            throw new Error(
                "Origine du catalogue non autorisée."
            );
        }
    }
    catch (error) {

        console.error(
            "MediaPicker : URL du catalogue invalide.",
            error
        );

        return;
    }

    let previewBatchUrl;

    try {

        previewBatchUrl = new URL(
            dialog.dataset.previewBatchUrl,
            document.baseURI
        );

        if (previewBatchUrl.origin !== location.origin) {

            throw new Error(
                "Origine PreviewBatch non autorisée."
            );
        }

    }
    catch (error) {

        console.error(
            "MediaPicker : URL PreviewBatch invalide.",
            error
        );

        return;
    }


    const filters = [
        ...dialog.querySelectorAll("[data-mp-kind]")
    ];

    const state = {

        folder: "",

        parentFolder: null,

        search: "",

        kind: "All",

        sort: "NameAsc",

        page: 1,

        pageSize: normalizePageSize(
            dialog.dataset.pageSize
        ),

        totalPages: 0
    };


    function renderCardMetadata(card, media) {

        const content = card.querySelector(
            ".akiba-mp-card-content"
        );

        if (!content) {
            return;
        }

        let metadata = content.querySelector(
            "[data-mp-card-metadata]"
        );

        if (!metadata) {

            metadata = createElement(
                "span",
                "akiba-mp-card-metadata"
            );

            metadata.dataset.mpCardMetadata = "";

            content.appendChild(metadata);
        }

        const details = formatServerMediaDetails(
            media
        );

        metadata.textContent = details;

        metadata.hidden = details.length === 0;
    }

    // ========================================
    // MEDIA PREVIEW INTEGRATION
    // ========================================

    function openPreview(path) {

        const media = previewByPath.get(path);

        if (!dialog.open ||
            !media ||
            media.available !== true) {

            return;
        }

        openMediaPreview(media, {

            owner: dialog,

            onMetadata: result => {

                if (!dialog.open ||
                    !previewByPath.has(result.path)) {

                    return;
                }

                const cards =
                    elements.grid.querySelectorAll(
                        "[data-media-path]"
                    );

                for (const card of cards) {

                    if (card.dataset.mediaPath === result.path) {

                        renderCardMetadata(
                            card,
                            result
                        );

                        break;
                    }
                }
            }
        });
    }


    function closePreview() {

        closeMediaPreview(dialog);
    }

    // ========================================
    // SELECTION STATE
    // ========================================

    const multiple =
        dialog.dataset.multiple === "true";

    const configuredMax = Number.parseInt(
        dialog.dataset.maxSelection,
        10
    );

    const maxSelection = multiple
        ? Math.max(
            1,
            Math.min(
                30,
                Number.isFinite(configuredMax)
                    ? configuredMax
                    : 30
            )
        )
        : 1;

    const selectedMedia = new Map();

    const visibleMedia = new Map();

    const previewByPath = new Map();

    let searchTimer = null;

    let activeRequest = null;

    let composing = false;


    // ========================================
    // SELECTION MANAGEMENT
    // ========================================

    function setSelectionMessage(message = "") {

        elements.selectionMessage.textContent =
            message;
    }


    function updateVisibleSelection() {

        const cards = elements.grid.querySelectorAll(
            ".akiba-mp-card"
        );

        for (const card of cards) {

            const path = card.dataset.mediaPath;

            const isSelected =
                selectedMedia.has(path);

            card.dataset.selected =
                String(isSelected);

            const button = card.querySelector(
                "[data-mp-select]"
            );

            button?.setAttribute(
                "aria-pressed",
                String(isSelected)
            );
        }
    }


    function renderSelection() {

        const count = selectedMedia.size;

        elements.selectionCount.textContent =
            `${count} média${count > 1 ? "s" : ""} ` +
            `sélectionné${count > 1 ? "s" : ""}`;

        elements.selectionPanelCount.textContent =
            `${count} / ${maxSelection}`;

        elements.clearSelection.disabled =
            count === 0;

        elements.confirm.disabled =
            count === 0;

        elements.confirm.textContent =
            count === 0
                ? "Utiliser la sélection"
                : `Ajouter (${count})`;

        const fragment =
            document.createDocumentFragment();

        if (count === 0) {

            fragment.appendChild(
                createElement(
                    "span",
                    "akiba-mp-card-size",
                    "Aucun média sélectionné."
                )
            );
        }

        for (const media of selectedMedia.values()) {

            const row = createElement(
                "div",
                "akiba-mp-selected-item"
            );

            const icon = createIcon(
                media.typeMediaName,
                "akiba-mp-selected-icon"
            );

            const name = createElement(
                "span",
                "akiba-mp-selected-name",
                media.name
            );

            name.title = media.path;

            const remove = createElement(
                "button",
                "akiba-mp-remove-selected",
                "\u00D7"
            );

            remove.type = "button";

            remove.dataset.mpRemoveSelection =
                media.path;

            remove.setAttribute(
                "aria-label",
                `Retirer ${media.name}`
            );

            row.append(icon, name, remove);

            fragment.appendChild(row);
        }

        elements.selectionList.replaceChildren(
            fragment
        );

        updateVisibleSelection();
    }

    function toggleSelection(path) {

        setSelectionMessage();

        if (selectedMedia.has(path)) {

            selectedMedia.delete(path);

            renderSelection();

            return;
        }

        const media = visibleMedia.get(path);

        if (!media || !previewByPath.has(path)) {

            setSelectionMessage(
                "Ce média n'a pas pu être vérifié."
            );

            return;
        }

        if (!multiple) {

            selectedMedia.clear();
        }

        if (selectedMedia.size >= maxSelection) {

            setSelectionMessage(
                `La sélection est limitée à ` +
                `${maxSelection} média(s).`
            );

            return;
        }

        selectedMedia.set(path, { ...media });

        renderSelection();
    }


    function resetSelection() {

        selectedMedia.clear();

        setSelectionMessage();

        renderSelection();
    }

    function confirmSelection() {

        if (selectedMedia.size === 0) {
            return;
        }

        setSelectionMessage();

        const items = Array.from(
            selectedMedia.values(),
            media => ({ ...media })
        );

        const event = new CustomEvent(
            "akiba:media-selection-confirmed",
            {
                bubbles: true,

                cancelable: true,

                detail: {
                    pickerId: dialog.id,

                    items
                }
            }
        );

        const accepted = dialog.dispatchEvent(event);

        if (!accepted) {

            setSelectionMessage(
                "La sélection n'a pas pu être ajoutée."
            );

            return;
        }

        close();
    }

    // ========================================
    // GESTION DES REQUETES
    // ========================================

    function cancelPending() {

        if (searchTimer !== null) {

            clearTimeout(searchTimer);

            searchTimer = null;
        }

        if (activeRequest !== null) {

            activeRequest.abort();

            activeRequest = null;
        }
    }


    function isCurrentRequest(controller) {

        return dialog.open &&
            activeRequest === controller &&
            !controller.signal.aborted;
    }


    // ========================================
    // GESTION DES ETATS VISUELS
    // ========================================

    function setStatus(message = "", kind = "") {

        elements.status.textContent = message;

        elements.status.dataset.state = kind;
    }


    function setBusy(busy) {

        elements.body.setAttribute(
            "aria-busy",
            String(busy)
        );

        elements.refresh.disabled = busy;

        elements.previous.disabled =
            busy || state.page <= 1;

        elements.next.disabled =
            busy ||
            state.totalPages === 0 ||
            state.page >= state.totalPages;
    }


    function updateFilters() {

        for (const button of filters) {

            button.setAttribute(
                "aria-pressed",
                String(
                    button.dataset.mpKind === state.kind
                )
            );
        }
    }


    function updateNavigation() {

        elements.currentFolder.textContent =
            state.folder
                ? `Médiathèque / ${state.folder}`
                : "Médiathèque";

        elements.root.disabled =
            state.folder === "";

        elements.parent.disabled =
            state.parentFolder === null;
    }


    function updatePagination() {

        const pageCount = Math.max(
            1,
            state.totalPages
        );

        elements.pageLabel.textContent =
            `Page ${state.page} / ${pageCount}`;

        elements.previous.disabled =
            state.page <= 1;

        elements.next.disabled =
            state.page >= state.totalPages;
    }


    function clearResults() {

        visibleMedia.clear();

        previewByPath.clear();

        elements.folders.replaceChildren();

        elements.grid.replaceChildren();

        elements.summary.textContent =
            "Chargement des résultats...";

        elements.pageLabel.textContent =
            "Chargement...";
    }


    // ========================================
    // RENDU DES DOSSIERS
    // ========================================

    function renderFolders(folders) {

        const fragment =
            document.createDocumentFragment();

        for (const folder of folders) {

            if (typeof folder.path !== "string" ||
                !folder.path ||
                typeof folder.name !== "string") {

                continue;
            }

            const button = createElement(
                "button",
                "akiba-mp-folder"
            );

            button.type = "button";

            button.dataset.mpFolder = folder.path;

            button.append(
                createIcon(
                    "Folder",
                    "akiba-mp-folder-icon"
                ),

                createElement(
                    "span",
                    "akiba-mp-folder-name",
                    folder.name
                )
            );

            fragment.appendChild(button);
        }

        elements.folders.replaceChildren(fragment);
    }

    // ========================================
    // RENDU DES MINI-CARTES SELECTIONNABLES
    // ========================================

    function renderItems(items) {

        visibleMedia.clear();

        const fragment =
            document.createDocumentFragment();

        for (const item of items) {

            if (typeof item.path !== "string" ||
                !item.path ||
                typeof item.name !== "string") {

                continue;
            }

            const kind = item.typeMediaName;

            if (!Object.hasOwn(TYPE_LABELS, kind)) {

                continue;
            }

            if (visibleMedia.has(item.path)) {
                continue;
            }

            const media = {

                path: item.path,

                name: item.name,

                typeMediaName: kind,

                sizeBytes: item.sizeBytes ?? null,

                lastModifiedUtc:
                    item.lastModifiedUtc ?? null
            };

            visibleMedia.set(media.path, media);

            if (selectedMedia.has(media.path)) {

                selectedMedia.set(
                    media.path,
                    { ...media }
                );
            }

            const isSelected =
                selectedMedia.has(media.path);


            // ====================================
            // CARD
            // ====================================

            const card = createElement(
                "article",
                "akiba-mp-card"
            );

            card.dataset.kind = kind;

            card.dataset.mediaPath = media.path;

            card.dataset.selected =
                String(isSelected);


            // ====================================
            // SELECTION BUTTON
            // ====================================

            const select = createElement(
                "button",
                "akiba-mp-card-select"
            );

            select.type = "button";

            // La disponibilité sera vérifiée par PreviewBatch.

            select.disabled = true;

            card.dataset.availability = "pending";

            select.dataset.mpSelect = media.path;

            select.setAttribute(
                "aria-pressed",
                String(isSelected)
            );

            select.setAttribute(
                "aria-label",
                `Sélectionner ${media.name}`
            );


            // ====================================
            // VISUAL
            // ====================================

            const visual = createElement(
                "div",
                "akiba-mp-card-visual"
            );

            visual.appendChild(
                createIcon(
                    kind,
                    "akiba-mp-card-icon"
                )
            );

            const indicator = createElement(
                "span",
                "akiba-mp-selection-indicator",
                "\u2713"
            );

            indicator.setAttribute(
                "aria-hidden",
                "true"
            );

            visual.appendChild(indicator);


            // ====================================
            // FILE INFORMATION
            // ====================================

            const content = createElement(
                "div",
                "akiba-mp-card-content"
            );

            const type = createElement(
                "span",
                "akiba-mp-card-type",
                TYPE_LABELS[kind]
            );

            const name = createElement(
                "span",
                "akiba-mp-card-name",
                media.name
            );

            name.title = media.name;

            const size = createElement(
                "span",
                "akiba-mp-card-size",
                formatSize(media.sizeBytes)
            );

            content.append(type, name, size);

            select.append(visual, content);


            // ========================================
            // PREVIEW ACTION
            // ========================================

            const actions = createElement(
                "div",
                "akiba-mp-card-actions"
            );

            const previewStatus = createElement(
                "span",
                "akiba-mp-card-preview-status",
                "Vérification du média..."
            );

            previewStatus.dataset.mpCardPreviewStatus = "";

            const previewButton = createElement(
                "button",
                "akiba-mp-button akiba-mp-preview-button"
            );

            previewButton.type = "button";

            previewButton.disabled = true;

            previewButton.dataset.mpPreview = media.path;

            previewButton.append(

                createIcon(
                    kind,
                    "akiba-mp-preview-action-icon"
                ),

                createElement(
                    "span",
                    "",
                    kind === "Image"
                        ? "Prévisualiser"
                        : kind === "Video"
                            ? "Lire la vidéo"
                            : "Écouter"
                )
            );

            actions.append(
                previewStatus,
                previewButton
            );

            card.append(
                select,
                actions
            );

            fragment.appendChild(card);
        }

        elements.grid.replaceChildren(fragment);

        renderSelection();
    }

    // ========================================
    // VALIDATION DE LA REPONSE
    // ========================================

    function validateResponse(data) {

        if (!data ||
            typeof data.folder !== "string" ||
            !Array.isArray(data.folders) ||
            !Array.isArray(data.items) ||
            !Number.isInteger(data.page) ||
            data.page < 1 ||
            !Number.isInteger(data.totalPages) ||
            data.totalPages < 0 ||
            !Number.isInteger(data.totalCount) ||
            data.totalCount < 0) {

            throw new Error(
                "Réponse du catalogue invalide."
            );
        }
    }

    function renderMediaThumbnail(card, media) {

        if (!media.available ||
            !["Image", "Video"].includes(media.typeMediaName)) {

            return;
        }


        // ========================================
        // 1. VALIDATION DE L'URL
        // ========================================

        const thumbnailUrl = getLocalMediaUrl(
            media.thumbnailUrl
        );

        if (!thumbnailUrl) {
            return;
        }


        // ========================================
        // 2. RECUPERATION DU SUPPORT VISUEL
        // ========================================

        const icon = card.querySelector(
            ".akiba-mp-card-icon"
        );

        const visual = icon?.parentElement;

        if (!visual) {
            return;
        }


        // ========================================
        // 3. SUPPRESSION DE L'ANCIENNE MINIATURE
        // ========================================

        visual.querySelector(
            "[data-mp-thumbnail]"
        )?.remove();

        icon.removeAttribute("hidden");


        // ========================================
        // 4. CREATION DE LA MINIATURE
        // ========================================

        const image = createElement(
            "img",
            "akiba-mp-card-thumbnail"
        );

        image.dataset.mpThumbnail = "";

        image.alt = "";

        image.loading = "lazy";

        image.decoding = "async";

        image.draggable = false;


        // ========================================
        // 5. CHARGEMENT REUSSI
        // ========================================

        image.addEventListener("load", () => {

            if (!card.isConnected) {
                return;
            }

            image.classList.add("is-loaded");

            icon.setAttribute("hidden", "");

            card.dataset.thumbnailState = "ready";
        });


        // ========================================
        // 6. ECHEC DU CHARGEMENT
        // ========================================

        image.addEventListener("error", () => {

            image.remove();

            icon.removeAttribute("hidden");

            card.dataset.thumbnailState = "error";
        });


        // ========================================
        // 7. DEMARRAGE DU CHARGEMENT
        // ========================================

        card.dataset.thumbnailState = "loading";

        visual.prepend(image);

        image.src = thumbnailUrl;
    }


    // ========================================
    // BATCH MEDIA PREVIEWS
    // ========================================

    async function loadPreviews(controller) {

        if (!isCurrentRequest(controller)) {
            return;
        }

        const paths = [...visibleMedia.keys()];

        if (paths.length === 0) {
            return;
        }

        const cards = new Map(

            [...elements.grid.querySelectorAll(
                ".akiba-mp-card"
            )].map(card => [
                card.dataset.mediaPath,
                card
            ])
        );

        function setCardStatus(card, message) {

            const status = card.querySelector(
                "[data-mp-card-preview-status]"
            );

            if (status) {

                status.textContent = message;
            }
        }

        try {

            // ====================================
            // 1. ANTI-FORGERY
            // ====================================

            const token = document.querySelector(
                'input[name="__RequestVerificationToken"]'
            )?.value;

            if (!token) {

                throw new Error(
                    "Jeton anti-forgery introuvable."
                );
            }


            // ====================================
            // 2. CONSTRUCTION DU BATCH
            // ====================================

            const body = new URLSearchParams();

            body.append(
                "__RequestVerificationToken",
                token
            );

            for (const path of paths) {

                body.append("paths", path);
            }


            // ====================================
            // 3. REQUETE HTTP
            // ====================================

            const response = await fetch(
                previewBatchUrl,
                {
                    method: "POST",

                    credentials: "same-origin",

                    cache: "no-store",

                    signal: controller.signal,

                    headers: {
                        Accept: "application/json"
                    },

                    body
                }
            );

            if (!isCurrentRequest(controller)) {
                return;
            }

            if (response.redirected ||
                !response.ok) {

                throw new Error(
                    `PreviewBatch : HTTP ${response.status}`
                );
            }

            const data = await response.json();

            if (!isCurrentRequest(controller)) {
                return;
            }

            if (!Array.isArray(data?.items)) {

                throw new Error(
                    "Réponse PreviewBatch invalide."
                );
            }


            // ====================================
            // 4. INDEXATION DES RESULTATS
            // ====================================

            const results = new Map();

            for (const media of data.items) {

                if (typeof media?.path === "string" &&
                    visibleMedia.has(media.path)) {

                    results.set(media.path, media);
                }
            }

            previewByPath.clear();

            let removedSelections = 0;


            // ====================================
            // 5. ENRICHISSEMENT DES CARTES
            // ====================================

            for (const path of paths) {

                const media = results.get(path);

                const card = cards.get(path);

                const catalogItem = visibleMedia.get(path);

                if (!card || !catalogItem) {
                    continue;
                }

                const selectButton = card.querySelector(
                    "[data-mp-select]"
                );

                const previewButton = card.querySelector(
                    "[data-mp-preview]"
                );

                if (!media ||
                    media.typeMediaName !==
                    catalogItem.typeMediaName) {

                    card.dataset.availability = "unknown";

                    setCardStatus(
                        card,
                        "Disponibilité non vérifiée"
                    );

                    continue;
                }

                const url = getLocalMediaUrl(media.url);

                const available =
                    media.available === true && !!url;

                if (!available) {

                    card.dataset.availability =
                        "unavailable";

                    setCardStatus(
                        card,
                        media.errorCode === "FileNotFound"
                            ? "Fichier introuvable"
                            : "Média indisponible"
                    );

                    if (selectedMedia.delete(path)) {

                        removedSelections++;
                    }

                    continue;
                }

                previewByPath.set(path, media);

                card.dataset.availability = "available";

                if (selectButton) {

                    selectButton.disabled = false;
                }

                if (previewButton) {

                    previewButton.disabled = false;
                }


                // ========================================
                // AFFICHAGE DES METADONNEES
                // ========================================

                renderCardMetadata(card, media);


                switch (media.typeMediaName) {

                    case "Image":

                        renderMediaThumbnail(card, media);
                        setCardStatus(
                            card,
                            "Image disponible"
                        );

                        break;

                    case "Video":

                        renderMediaThumbnail(card, media);
                        setCardStatus(
                            card,
                            "Lecture vidéo disponible"
                        );

                        break;

                    case "Audio":

                        setCardStatus(
                            card,
                            "Lecture audio disponible"
                        );

                        break;
                }
            }

            renderSelection();

            if (removedSelections > 0) {

                setSelectionMessage(
                    `${removedSelections} média(s) ` +
                    "indisponible(s) retiré(s) de la sélection."
                );
            }
        }
        catch (error) {

            if (!isCurrentRequest(controller)) {
                return;
            }

            previewByPath.clear();

            console.warn(
                "MediaPicker : échec PreviewBatch.",
                error
            );

            for (const card of cards.values()) {

                card.dataset.availability = "unknown";

                const selectButton = card.querySelector(
                    "[data-mp-select]"
                );

                const previewButton = card.querySelector(
                    "[data-mp-preview]"
                );

                if (selectButton) {

                    selectButton.disabled = true;
                }

                if (previewButton) {

                    previewButton.disabled = true;
                }

                setCardStatus(
                    card,
                    "Vérification impossible. Actualiser."
                );
            }
        }
    }


    // ========================================
    // CHARGEMENT ASYNCHRONE DU CATALOGUE
    // ========================================

    async function loadPage() {

        cancelPending();

        if (!dialog.open) {
            return;
        }

        const controller = new AbortController();

        activeRequest = controller;

        state.totalPages = 0;

        clearResults();

        setStatus("Chargement de la médiathèque...");

        setBusy(true);

        try {

            const url = new URL(browseUrl.href);

            url.searchParams.set(
                "folder",
                state.folder
            );

            url.searchParams.set(
                "search",
                state.search
            );

            url.searchParams.set(
                "kind",
                state.kind
            );

            url.searchParams.set(
                "sort",
                state.sort
            );

            url.searchParams.set(
                "page",
                String(state.page)
            );

            url.searchParams.set(
                "pageSize",
                String(state.pageSize)
            );

            const response = await fetch(url, {

                method: "GET",

                credentials: "same-origin",

                cache: "no-store",

                signal: controller.signal,

                headers: {
                    Accept: "application/json"
                }
            });

            if (!isCurrentRequest(controller)) {
                return;
            }

            if (response.redirected ||
                response.status === 401 ||
                response.status === 403) {

                throw new Error(
                    "Accès à la médiathèque refusé " +
                    "ou session expirée."
                );
            }

            if (response.status === 404) {

                throw new Error(
                    "Dossier introuvable."
                );
            }

            if (!response.ok) {

                throw new Error(
                    `Erreur HTTP ${response.status}.`
                );
            }

            const data = await response.json();

            if (!isCurrentRequest(controller)) {
                return;
            }

            validateResponse(data);

            state.folder = data.folder;

            state.parentFolder =
                data.parentFolder ?? null;

            state.page = data.page;

            state.totalPages = data.totalPages;

            renderFolders(data.folders);

            renderItems(data.items);

            elements.summary.textContent =
                `${data.totalCount} média(s) — ` +
                `${data.folders.length} dossier(s)`;

            if (data.items.length === 0) {

                setStatus(
                    "Aucun média ne correspond " +
                    "à la recherche."
                );

            }
            else {

                setStatus();
            }

            updateNavigation();

            updatePagination();
            await loadPreviews(controller);

        }
        catch (error) {

            if (!isCurrentRequest(controller)) {
                return;
            }

            elements.summary.textContent =
                "Catalogue indisponible";

            elements.pageLabel.textContent = "—";

            setStatus(
                error.message ||
                "Impossible de charger la médiathèque.",
                "error"
            );

        }
        finally {

            if (activeRequest === controller) {

                activeRequest = null;

                setBusy(false);
            }
        }
    }


    // ========================================
    // NAVIGATION DANS LES DOSSIERS
    // ========================================

    function navigate(folder) {

        cancelPending();

        state.folder = folder;

        const separator = folder.lastIndexOf("/");

        state.parentFolder = folder === ""
            ? null
            : separator < 0
                ? ""
                : folder.slice(0, separator);

        state.search = "";

        state.page = 1;

        state.totalPages = 0;

        elements.search.value = "";

        updateNavigation();

        void loadPage();
    }


    // ========================================
    // RECHERCHE AVEC DEBOUNCE
    // ========================================

    function scheduleSearch() {

        if (!dialog.open) {
            return;
        }

        cancelPending();

        state.search = elements.search.value
            .trim();

        state.page = 1;

        state.totalPages = 0;

        clearResults();

        setStatus("Recherche en cours...");

        setBusy(true);

        searchTimer = setTimeout(() => {

            searchTimer = null;

            void loadPage();

        }, SEARCH_DELAY);
    }


    // ========================================
    // OUVERTURE ET FERMETURE
    // ========================================

    function open() {

        if (dialog.open) {
            return;
        }

        cancelPending();

        composing = false;

        state.search = "";

        state.kind = "All";

        state.sort = "NameAsc";

        state.page = 1;

        state.totalPages = 0;

        elements.search.value = "";

        elements.sort.value = "NameAsc";

        visibleMedia.clear();

        resetSelection();

        elements.selectionPanel.open = false;

        updateFilters();

        dialog.showModal();

        navigate(
            dialog.dataset.initialFolder || ""
        );

        elements.search.focus();
    }

    function close() {

        cancelPending();
        closePreview();

        if (dialog.open) {
            dialog.close();
        }
    }


    // ========================================
    // EVENEMENTS
    // ========================================

    // ========================================
    // PREVIEW EVENTS
    // ========================================

    elements.grid.addEventListener(
        "click",
        event => {

            if (!(event.target instanceof Element)) {
                return;
            }

            const button = event.target.closest(
                "[data-mp-preview]"
            );

            if (!button ||
                !elements.grid.contains(button) ||
                button.disabled) {

                return;
            }

            openPreview(
                button.dataset.mpPreview
            );
        }
    );

    // ========================================
    // MEDIA SELECTION EVENTS
    // ========================================

    elements.grid.addEventListener(
        "click",
        event => {

            if (!(event.target instanceof Element)) {
                return;
            }

            const button = event.target.closest(
                "[data-mp-select]"
            );

            if (!button ||
                !elements.grid.contains(button)) {

                return;
            }

            toggleSelection(
                button.dataset.mpSelect
            );
        }
    );


    elements.selectionList.addEventListener(
        "click",
        event => {

            if (!(event.target instanceof Element)) {
                return;
            }

            const button = event.target.closest(
                "[data-mp-remove-selection]"
            );

            if (!button ||
                !elements.selectionList.contains(button)) {

                return;
            }

            const path =
                button.dataset.mpRemoveSelection;

            const buttons = [
                ...elements.selectionList.querySelectorAll(
                    "[data-mp-remove-selection]"
                )
            ];

            const index = buttons.indexOf(button);

            selectedMedia.delete(path);

            setSelectionMessage();

            renderSelection();

            const remaining = [
                ...elements.selectionList.querySelectorAll(
                    "[data-mp-remove-selection]"
                )
            ];

            const nextButton =
                remaining[index] ??
                remaining[index - 1];

            if (nextButton) {

                nextButton.focus();

            }
            else {

                elements.selectionPanel
                    .querySelector("summary")
                    ?.focus();
            }
        }
    );


    elements.clearSelection.addEventListener(
        "click",
        () => {

            resetSelection();

            elements.selectionPanel
                .querySelector("summary")
                ?.focus();
        }
    );


    elements.confirm.addEventListener(
        "click",
        confirmSelection
    );


    dialog.querySelectorAll("[data-mp-close]")
        .forEach(button => {

            button.addEventListener(
                "click",
                close
            );
        });

    dialog.addEventListener("close", () => {

        if (dialog.open) {
            return;
        }

        cancelPending();

        closePreview();

        previewByPath.clear();

        composing = false;

        visibleMedia.clear();

        elements.grid.replaceChildren();

        elements.folders.replaceChildren();

        resetSelection();

        elements.selectionPanel.open = false;

        elements.body.setAttribute(
            "aria-busy",
            "false"
        );
    });

    elements.root.addEventListener("click", () => {

        navigate("");
    });


    elements.parent.addEventListener("click", () => {

        if (state.parentFolder !== null) {

            navigate(state.parentFolder);
        }
    });


    elements.folders.addEventListener("click", event => {

        if (!(event.target instanceof Element)) {
            return;
        }

        const button = event.target.closest(
            "[data-mp-folder]"
        );

        if (!button ||
            !elements.folders.contains(button)) {

            return;
        }

        navigate(button.dataset.mpFolder);
    });


    elements.search.addEventListener(
        "compositionstart",
        () => {

            composing = true;

            cancelPending();
        }
    );

    elements.search.addEventListener(
        "compositionend",
        () => {

            composing = false;

            scheduleSearch();
        }
    );

    elements.search.addEventListener("input", () => {

        if (!composing) {

            scheduleSearch();
        }
    });


    elements.sort.addEventListener("change", () => {

        state.sort = elements.sort.value;

        state.search = elements.search.value.trim();

        state.page = 1;

        void loadPage();
    });


    for (const button of filters) {

        button.addEventListener("click", () => {

            state.kind = button.dataset.mpKind;

            state.search = elements.search.value.trim();

            state.page = 1;

            updateFilters();

            void loadPage();
        });
    }


    elements.previous.addEventListener("click", () => {

        if (state.page <= 1) {
            return;
        }

        state.page--;

        void loadPage();
    });


    elements.next.addEventListener("click", () => {

        if (state.page >= state.totalPages) {
            return;
        }

        state.page++;

        void loadPage();
    });


    elements.refresh.addEventListener("click", () => {

        state.search = elements.search.value.trim();

        void loadPage();
    });


    // ========================================
    // ENREGISTREMENT DE L'INSTANCE
    // ========================================
    renderSelection();
    instances.set(dialog.id, { open, close });

    dialog.dataset.mpInitialized = "true";
}


// ============================================
// INITIALISATION GLOBALE
// ============================================

function initializeAll() {

    document.querySelectorAll(
        "dialog[data-akiba-media-picker]"
    ).forEach(initializeMediaPicker);

    document.addEventListener("click", event => {

        if (!(event.target instanceof Element)) {
            return;
        }

        const trigger = event.target.closest(
            "[data-akiba-media-open]"
        );

        if (!trigger) {
            return;
        }

        const instance = instances.get(
            trigger.dataset.akibaMediaOpen
        );

        if (!instance) {

            console.error(
                "Instance MediaPicker introuvable.",
                trigger.dataset.akibaMediaOpen
            );

            return;
        }

        instance.open();
    });
}


if (document.readyState === "loading") {

    document.addEventListener(
        "DOMContentLoaded",
        initializeAll,
        { once: true }
    );

}
else {

    initializeAll();
}