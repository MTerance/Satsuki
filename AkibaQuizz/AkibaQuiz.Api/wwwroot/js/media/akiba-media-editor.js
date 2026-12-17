
// ============================================
// AKIBA QUIZ SHOW
// Media Association Editor
// Version 1.2.0
// Gestion des associations multimédias
// ============================================

import {
    openMediaPreview,
    closeMediaPreview,
    formatServerMediaDetails,
    formatSize,
    getLocalMediaUrl
} from "./akiba-media-preview.js?v=1.0.0";


// ============================================
// CONFIGURATION
// ============================================


const PHASE_LABELS = new Map([
    ["BeforeQuestion", "Avant la question"],
    ["DuringQuestion", "Pendant la question"],
    ["BeforeAnswer", "Avant la réponse"],
    ["DuringAnswer", "Pendant la réponse"],
    ["AfterAnswer", "Après la réponse"]
]);

const TYPE_LABELS = Object.freeze({
    Image: "IMAGE",
    Video: "VIDÉO",
    Audio: "AUDIO",
    Unknown: "MÉDIA"
});

const SVG_NS = "http://www.w3.org/2000/svg";

const ICONS = {

    Image: [
        "M3 3h18v18H3z",
        "M3 17l5-5 4 4 4-6 5 7",
        "M8 7h.01"
    ],

    Video: [
        "M3 3h18v18H3z",
        "M7 3v18",
        "M17 3v18",
        "M10 8l5 4-5 4z"
    ],

    Audio: [
        "M9 18V5l12-2v13",
        "M9 18a3 2 0 1 1-3-2h3",
        "M21 16a3 2 0 1 1-3-2h3"
    ],

    Unknown: [
        "M5 3h10l4 4v14H5z",
        "M14 3v5h5"
    ],

    Preview: [
        "M2 12s4-7 10-7 10 7 10 7-4 7-10 7-10-7-10-7z",
        "M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0z"
    ],

    Duplicate: [
        "M8 8h12v12H8z",
        "M16 8V4H4v12h4"
    ],

    Remove: [
        "M3 6h18",
        "M5 6l1 15h12l1-15",
        "M9 6V3h6v3",
        "M10 10v7",
        "M14 10v7"
    ]
};

function readMediaEditorConfiguration(root) {

    let phases;

    try {

        phases = JSON.parse(
            root.dataset.supportedPhases ?? ""
        );

    } catch (error) {

        throw new Error(
            "Configuration JSON des phases multimédias invalide.",
            { cause: error }
        );
    }

    if (!Array.isArray(phases) ||
        phases.length === 0) {

        throw new Error(
            "Aucune phase multimédia configurée."
        );
    }

    if (phases.some(phase =>
        typeof phase !== "string" ||
        phase.length === 0 ||
        phase !== phase.trim())) {

        throw new Error(
            "Une phase multimédia configurée est invalide."
        );
    }

    if (new Set(phases).size !== phases.length) {

        throw new Error(
            "La configuration contient des phases dupliquées."
        );
    }

    const defaultPhase =
        root.dataset.defaultPhase;

    if (!phases.includes(defaultPhase)) {

        throw new Error(
            "La phase multimédia par défaut est invalide."
        );
    }

    return Object.freeze({

        phases: Object.freeze([...phases]),

        defaultPhase

    });
}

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


function createIcon(kind, className = "") {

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
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("focusable", "false");

    if (className) {
        svg.setAttribute("class", className);
    }

    const definitions = ICONS[kind] || ICONS.Unknown;

    for (const definition of definitions) {

        const path = document.createElementNS(
            SVG_NS,
            "path"
        );

        path.setAttribute("d", definition);

        svg.appendChild(path);
    }

    return svg;
}


function createAction(kind, className, label) {

    const button = createElement(
        "button",
        `akiba-mae-button akiba-mae-action ${className}`
    );

    button.type = "button";
    button.title = label;

    button.setAttribute(
        "aria-label",
        label
    );

    button.appendChild(
        createIcon(kind)
    );

    return button;
}


// ============================================
// VALIDATION DES CHEMINS
// ============================================

function normalizePath(value) {

    if (typeof value !== "string") {
        return null;
    }

    const path = value.trim();

    if (!path ||
        path.length > 512 ||
        path.startsWith("/") ||
        /[\\:%?#]/.test(path) ||
        /[\u0000-\u001f\u007f-\u009f]/.test(path)) {

        return null;
    }

    const segments = path.split("/");

    if (segments.some(segment =>

        !segment ||

        segment === "." ||

        segment === ".." ||

        segment !== segment.trim()

    )) {

        return null;
    }

    return path;
}


function getMediaKind(path) {

    if (typeof path !== "string") {
        return "Unknown";
    }

    const filename = path.split("/").pop();

    const dot = filename.lastIndexOf(".");

    if (dot < 0 || dot === filename.length - 1) {
        return "Unknown";
    }

    const extension = filename
        .slice(dot + 1)
        .toLowerCase();

    if (["png", "jpg", "jpeg", "gif", "webp"]
        .includes(extension)) {

        return "Image";
    }

    if (["mp4", "webm", "mov"]
        .includes(extension)) {

        return "Video";
    }

    if (["mp3", "ogg", "wav", "m4a"]
        .includes(extension)) {

        return "Audio";
    }

    return "Unknown";
}


function getAssociationPath(item) {

    return normalizePath(item.path) ||
        normalizePath(item.filename);
}


function getPreviewPath(item) {

    const path = getAssociationPath(item);

    if (!path ||
        getMediaKind(path) === "Unknown") {

        return null;
    }

    return path;
}


function getDisplayName(item) {

    const value = item.filename ||
        item.path ||
        `Média #${item.idMedia}`;

    return value.split("/").pop();
}


// ============================================
// IDENTIFICATION ET REGLES METIER
// ============================================

function isValidMediaId(value) {

    return Number.isSafeInteger(value) &&
        value > 0;
}


function sameFile(a, b) {

    if (isValidMediaId(a.idMedia) &&
        isValidMediaId(b.idMedia) &&
        a.idMedia === b.idMedia) {

        return true;
    }

    const aPath = getAssociationPath(a);
    const bPath = getAssociationPath(b);

    return aPath !== null &&
        bPath !== null &&
        aPath === bPath;
}


function readInitialAssociations(json, phases) {

    const values = JSON.parse(json);

    if (!Array.isArray(values)) {

        throw new Error(
            "Le JSON des associations doit être un tableau."
        );
    }

    return values.map(value => {

        if (!value ||
            typeof value !== "object" ||
            Array.isArray(value)) {

            throw new Error(
                "Association média invalide."
            );
        }

        if (value.idMedia != null &&
            !isValidMediaId(value.idMedia)) {

            throw new Error(
                "Identifiant média invalide ou non représentable."
            );
        }

        if ((value.path != null &&
            typeof value.path !== "string") ||

            (value.filename != null &&
                typeof value.filename !== "string")) {

            throw new Error(
                "Chemin ou nom de média invalide."
            );
        }

        if (typeof value.typeDisplay !== "string" ||
            !value.typeDisplay.trim()) {

            throw new Error(
                "Phase d'apparition invalide."
            );
        }

        return {

            idMedia: value.idMedia ?? null,

            path: value.path ?? null,

            filename: value.filename ?? null,

            typeDisplay: value.typeDisplay,

            // Information interne uniquement.
            legacyPhase:

                isValidMediaId(value.idMedia) &&
                    !phases.includes(value.typeDisplay)

                    ? value.typeDisplay

                    : null
        };
    });
}


function serializeAssociations(items) {

    return JSON.stringify(

        items.map(item => {

            const result = {};

            if (isValidMediaId(item.idMedia)) {
                result.idMedia = item.idMedia;
            }

            if (item.path !== null) {
                result.path = item.path;
            }

            if (item.filename !== null) {
                result.filename = item.filename;
            }

            result.typeDisplay = item.typeDisplay;

            return result;
        })
    );
}


// ============================================
// INITIALISATION
// ============================================

function initializeMediaAssociationEditor(root) {

    if (root.dataset.maeInitialized === "true") {
        return;
    }

    const form = root.closest("form");

    const elements = {

        add: root.querySelector("[data-mae-add]"),

        json: root.querySelector("[data-mae-json]"),

        count: root.querySelector("[data-mae-count]"),

        status: root.querySelector("[data-mae-status]"),

        empty: root.querySelector("[data-mae-empty]"),

        grid: root.querySelector("[data-mae-grid]")
    };

    let initialized = false;

    const pickerId = root.dataset.pickerId;

    const maxAssociations = Number(
        root.dataset.maxAssociations
    );

    const endpoint = getLocalMediaUrl(
        root.dataset.previewBatchUrl
    );

    const picker = document.getElementById(
        pickerId
    );

    let items = [];

    const previewByPath = new Map();

    // Chaque association dispose de sa propre carte.
    const cards = new Map();

    let activeRequest = null;


    // ========================================
    // PROTECTION DU FORMULAIRE
    // ========================================

    if (form) {

        form.addEventListener("submit", event => {

            const error = initialized

                ? validateAssociations()

                : "L'éditeur multimédia n'est pas initialisé.";

            if (error) {

                event.preventDefault();

                setStatus(error, "error");

                elements.status?.focus();
            }
        });
    }


    function setStatus(message = "", state = "", retry = false) {

        if (!elements.status) {
            return;
        }

        elements.status.textContent = message;
        elements.status.dataset.state = state;

        if (retry) {

            const button = createElement(
                "button",
                "akiba-mae-button",
                "Actualiser les aperçus"
            );

            button.type = "button";

            button.addEventListener("click", () => {

                setStatus();

                void refreshPreviews();
            });

            elements.status.append(
                document.createTextNode(" "),
                button
            );
        }
    }


    function failInitialization(message, error = null) {

        setStatus(message, "error");

        if (elements.add) {
            elements.add.disabled = true;
        }

        console.error(
            "MediaAssociationEditor : " + message,
            error
        );
    }

    // ========================================
    // CONFIGURATION METIER
    // ========================================

    let configuration;

    try {

        configuration =
            readMediaEditorConfiguration(root);

    } catch (error) {

        failInitialization(
            "Configuration multimédia invalide.",
            error
        );

        return;
    }

    const PHASES = configuration.phases;

    const DEFAULT_PHASE =
        configuration.defaultPhase;


    // ========================================
    // VERIFICATION DE LA STRUCTURE
    // ========================================

    const missing = Object.entries(elements)
        .filter(([, value]) => !value)
        .map(([key]) => key);

    if (missing.length > 0) {

        failInitialization(
            "Éléments HTML manquants : " +
            missing.join(", ")
        );

        return;
    }

    elements.status.tabIndex = -1;

    if (!form) {

        failInitialization(
            "L'éditeur doit être placé dans un formulaire."
        );

        return;
    }

    if (form.querySelectorAll(
        '[name="MediaAssociationsJson"]'
    ).length !== 1) {

        failInitialization(
            "Le formulaire doit contenir un seul " +
            "champ MediaAssociationsJson."
        );

        return;
    }

    if (!picker ||
        !picker.matches("dialog[data-akiba-media-picker]")) {

        failInitialization(
            "MediaPicker associé introuvable."
        );

        return;
    }

    if (!endpoint ||
        !Number.isInteger(maxAssociations) ||
        maxAssociations < 1) {

        failInitialization(
            "Configuration de l'éditeur invalide."
        );

        return;
    }


    // ========================================
    // LECTURE DES ASSOCIATIONS INITIALES
    // ========================================
    try {

        items = readInitialAssociations(
            elements.json.value,
            PHASES
        );
    }
    catch (error) {

        // Ne jamais remplacer un JSON invalide par [].

        failInitialization(

            "Impossible de charger les associations. " +
            "Les données originales sont conservées.",

            error
        );

        return;
    }


    // ========================================
    // VALIDATION METIER
    // ========================================

    function isPhaseUsed(item, phase, excluded = null) {

        return items.some(existing =>

            existing !== excluded &&

            sameFile(existing, item) &&

            existing.typeDisplay === phase
        );
    }


    function getFreePhase(item) {

        return PHASES.find(
            phase => !isPhaseUsed(item, phase)
        ) ?? null;
    }


    function validateAssociations() {

        if (items.length > maxAssociations) {

            return `La limite est de ${maxAssociations} associations.`;
        }

        for (let i = 0; i < items.length; i++) {

            const item = items[i];

            if (!isValidMediaId(item.idMedia)) {

                const path = normalizePath(item.path);

                if (!path ||
                    getMediaKind(path) === "Unknown") {

                    return "Un nouveau média possède un chemin invalide.";
                }
            }

            if (!PHASES.includes(item.typeDisplay)) {

                return (
                    "Une association multimédia utilise une " +
                    "phase non autorisée : " +
                    item.typeDisplay +
                    ". Corrigez ou supprimez cette association."
                );
            }

            for (let j = 0; j < i; j++) {

                const previous = items[j];

                if (sameFile(previous, item) &&
                    previous.typeDisplay === item.typeDisplay) {

                    return "Un même média ne peut pas être " +
                        "associé deux fois à la même phase.";
                }
            }
        }

        return null;
    }


    function sync() {

        elements.json.value = serializeAssociations(
            items
        );
    }


    function commit() {

        sync();

        render();

        const error = validateAssociations();

        setStatus(
            error ?? "",
            error ? "error" : ""
        );
    }


    // ========================================
    // MODIFICATION DES ASSOCIATIONS
    // ========================================

    function changePhase(item, phase) {

        if (!items.includes(item)) {
            return;
        }

        const allowed =

            PHASES.includes(phase);

        if (!allowed ||
            isPhaseUsed(item, phase, item)) {

            setStatus(
                "Cette phase n'est pas disponible pour ce média.",
                "warning"
            );

            render();

            return;
        }

        item.typeDisplay = phase;

        commit();
    }


    function duplicateAssociation(item) {

        if (!items.includes(item)) {
            return;
        }

        if (items.length >= maxAssociations) {

            setStatus(
                "Nombre maximal d'associations atteint.",
                "warning"
            );

            return;
        }

        const phase = getFreePhase(item);

        if (!phase) {

            setStatus(
                "Toutes les phases sont déjà utilisées.",
                "warning"
            );

            return;
        }

        const duplicate = {

            ...item,

            typeDisplay: phase,

            legacyPhase: null
        };

        const index = items.indexOf(item);

        items.splice(index + 1, 0, duplicate);

        commit();

        cards.get(duplicate)?.phase.focus();
    }


    function removeAssociation(item) {

        const index = items.indexOf(item);

        if (index < 0) {
            return;
        }

        closeMediaPreview(root);

        items.splice(index, 1);

        commit();

        const next = items[index] ?? items[index - 1];

        if (next) {

            cards.get(next)?.remove.focus();
        }
        else {

            elements.add.focus();
        }

        void refreshPreviews();
    }


    // ========================================
    // CREATION DES CARTES
    // ========================================

    function createCard(item) {

        const card = createElement(
            "article",
            "akiba-mae-card"
        );

        const visual = createElement(
            "div",
            "akiba-mae-visual"
        );

        const icon = createIcon(
            getMediaKind(getAssociationPath(item)),
            "akiba-mae-card-icon"
        );

        visual.appendChild(icon);


        // ====================================
        // INFORMATIONS
        // ====================================

        const content = createElement(
            "div",
            "akiba-mae-content"
        );

        const type = createElement(
            "span",
            "akiba-mae-type"
        );

        const filename = createElement(
            "span",
            "akiba-mae-filename",
            getDisplayName(item)
        );

        filename.title =
            getAssociationPath(item) ||
            getDisplayName(item);

        const metadata = createElement(
            "span",
            "akiba-mae-metadata"
        );

        const size = createElement(
            "span",
            "akiba-mae-size"
        );

        const status = createElement(
            "span",
            "akiba-mae-card-status"
        );


        // ====================================
        // SELECTEUR DE PHASE
        // ====================================

        const phaseField = createElement(
            "label",
            "akiba-mae-phase-field"
        );

        const phaseLabel = createElement(
            "span",
            "akiba-mae-phase-label",
            "Phase d'apparition"
        );

        const phase = createElement(
            "select",
            "akiba-mae-phase"
        );

        phase.setAttribute(
            "aria-label",
            `Phase de ${getDisplayName(item)}`
        );

        for (const value of PHASES) {

            const option = createElement(
                "option",
                "",
                PHASE_LABELS.get(value) ?? values
            );

            option.value = value;

            phase.appendChild(option);
        }

        if (!PHASES.includes(item.typeDisplay)) {

            const option = createElement(
                "option",
                "",
                `${item.typeDisplay} (phase historique)`
            );

            option.value = item.typeDisplay;

            phase.appendChild(option);
        }

        phase.value = item.typeDisplay;

        phase.addEventListener("change", () => {

            changePhase(item, phase.value);
        });

        phaseField.append(
            phaseLabel,
            phase
        );

        content.append(
            type,
            filename,
            metadata,
            size,
            status,
            phaseField
        );


        // ====================================
        // BOUTONS D'ACTION
        // ====================================

        const actions = createElement(
            "div",
            "akiba-mae-actions"
        );

        const preview = createAction(
            "Preview",
            "akiba-mae-action-preview",
            "Prévisualiser le média"
        );

        const duplicate = createAction(
            "Duplicate",
            "akiba-mae-action-duplicate",
            "Associer à une autre phase"
        );

        const remove = createAction(
            "Remove",
            "akiba-mae-action-remove",
            "Retirer cette association"
        );

        preview.disabled = true;

        preview.addEventListener("click", () => {

            previewAssociation(item);
        });

        duplicate.addEventListener("click", () => {

            duplicateAssociation(item);
        });

        remove.addEventListener("click", () => {

            removeAssociation(item);
        });

        actions.append(
            preview,
            duplicate,
            remove
        );

        card.append(
            visual,
            content,
            actions
        );

        return {

            card,
            visual,
            icon,
            type,
            filename,
            metadata,
            size,
            status,
            phase,
            preview,
            duplicate,
            remove,

            thumbnailUrl: null,

            image: null
        };
    }


    // ========================================
    // MINIATURES
    // ========================================

    function updateThumbnail(view, media) {

        const kind = media?.typeMediaName;

        const url =

            media?.available === true &&

                ["Image", "Video"].includes(kind)

                ? getLocalMediaUrl(media.thumbnailUrl)

                : null;

        if (view.thumbnailUrl === url) {
            return;
        }

        view.image?.remove();

        view.image = null;
        view.thumbnailUrl = url;

        view.icon.removeAttribute("hidden");

        if (!url) {
            return;
        }

        const image = createElement(
            "img",
            "akiba-mae-thumbnail"
        );

        view.image = image;

        image.alt = "";
        image.loading = "lazy";
        image.decoding = "async";
        image.draggable = false;

        image.addEventListener("load", () => {

            if (view.image !== image ||
                !view.card.isConnected) {

                return;
            }

            image.classList.add("is-loaded");

            view.icon.setAttribute("hidden", "");
        });

        image.addEventListener("error", () => {

            if (view.image !== image) {
                return;
            }

            image.remove();

            view.image = null;

            view.icon.removeAttribute("hidden");
        });

        view.visual.prepend(image);

        image.src = url;
    }


    // ========================================
    // ACTUALISATION DES CARTES
    // ========================================

    function updateCardMedia(item, view) {

        const path = getPreviewPath(item);

        const media = path
            ? previewByPath.get(path)
            : null;

        const kind = getMediaKind(
            getAssociationPath(item)
        );

        const available =

            media?.available === true &&

            media.typeMediaName === kind &&

            getLocalMediaUrl(media.url) !== null;

        view.card.dataset.kind = kind;

        view.type.textContent =
            TYPE_LABELS[kind] || TYPE_LABELS.Unknown;

        const details = media
            ? formatServerMediaDetails(media)
            : "";

        view.metadata.textContent = details;

        view.metadata.hidden = details.length === 0;

        const hasSize =

            Number.isFinite(media?.sizeBytes) &&

            media.sizeBytes >= 0;

        view.size.textContent =
            hasSize ? formatSize(media.sizeBytes) : "";

        view.size.hidden = !hasSize;

        view.preview.disabled = !available;

        view.status.dataset.state = "";


        if (available) {

            view.card.dataset.availability = "available";

            view.status.textContent = "";
        }
        else if (!path || media) {

            view.card.dataset.availability = "unavailable";

            view.status.textContent =

                !path

                    ? "Chemin inconnu ou format non pris en charge."

                    : "Média indisponible.";

            view.status.dataset.state = "error";
        }
        else {

            view.card.dataset.availability = "pending";

            view.status.textContent = activeRequest

                ? "Vérification du média..."

                : "Disponibilité non vérifiée.";
        }

        updateThumbnail(
            view,
            available ? media : null
        );
    }


    function updateCardControls(item, view) {

        view.phase.value = item.typeDisplay;

        for (const option of view.phase.options) {

            const allowed =

                PHASES.includes(option.value);

            option.disabled = !allowed ||
                option.value !== item.typeDisplay &&
                (isPhaseUsed(
                    item,
                    option.value,
                    item
                ));
        }

        const hasInvalidPhase =
            !PHASES.includes(item.typeDisplay);

        view.phase.setAttribute(
            "aria-invalid",
            String(hasInvalidPhase)
        );

        if (hasInvalidPhase) {

            view.phase.title =
                "Cette phase historique n'est plus autorisée. " +
                "Sélectionnez une phase officielle ou " +
                "supprimez cette association.";

        } else {

            view.phase.removeAttribute("title");
        }


        view.duplicate.disabled =

            items.length >= maxAssociations ||

            getFreePhase(item) === null;
    }


    // ========================================
    // RENDU GLOBAL
    // ========================================

    function render() {

        // Supprimer uniquement les cartes retirées.

        for (const [item, view] of cards) {

            if (!items.includes(item)) {

                view.card.remove();

                cards.delete(item);
            }
        }

        // Réutiliser les cartes existantes.
        // Une modification de phase ne recharge pas le WebP.

        items.forEach((item, index) => {

            let view = cards.get(item);

            if (!view) {

                view = createCard(item);

                cards.set(item, view);
            }

            const current =
                elements.grid.children[index] ?? null;

            if (current !== view.card) {

                elements.grid.insertBefore(
                    view.card,
                    current
                );
            }

            updateCardControls(item, view);

            updateCardMedia(item, view);
        });

        const count = items.length;

        elements.count.textContent =
            `${count} / ${maxAssociations} association(s)`;

        elements.empty.hidden = count !== 0;

        elements.add.disabled =

            !initialized ||

            count >= maxAssociations;
    }


    // ========================================
    // ACTUALISATION DES METADONNEES
    // ========================================

    function updateAllCardMedia() {

        for (const [item, view] of cards) {

            updateCardMedia(item, view);
        }
    }


    // ========================================
    // PREVIEW BATCH
    // ========================================

    async function refreshPreviews() {

        if (activeRequest) {

            activeRequest.abort();

            activeRequest = null;
        }

        // Dédupliquer les chemins, indépendamment des phases.

        const paths = [

            ...new Set(

                items
                    .map(getPreviewPath)
                    .filter(Boolean)
            )
        ];

        const missingPaths = paths.filter(
            path => !previewByPath.has(path)
        );

        if (missingPaths.length === 0) {

            elements.grid.setAttribute(
                "aria-busy",
                "false"
            );

            updateAllCardMedia();

            return;
        }

        const controller = new AbortController();

        activeRequest = controller;

        const isCurrent = () =>

            activeRequest === controller &&

            !controller.signal.aborted &&

            root.isConnected;

        elements.grid.setAttribute(
            "aria-busy",
            "true"
        );

        updateAllCardMedia();

        try {

            const token = form.querySelector(
                'input[name="__RequestVerificationToken"]'
            )?.value;

            if (!token) {

                throw new Error(
                    "Jeton anti-forgery introuvable."
                );
            }

            // Traiter les anciens formulaires dépassant
            // éventuellement la limite par lots bornés.

            for (let offset = 0;
                offset < missingPaths.length;
                offset += maxAssociations) {

                const batch = missingPaths.slice(
                    offset,
                    offset + maxAssociations
                );

                const body = new URLSearchParams();

                body.append(
                    "__RequestVerificationToken",
                    token
                );

                for (const path of batch) {

                    body.append("paths", path);
                }

                const response = await fetch(endpoint, {

                    method: "POST",

                    credentials: "same-origin",

                    cache: "no-store",

                    redirect: "error",

                    signal: controller.signal,

                    headers: {
                        Accept: "application/json"
                    },

                    body
                });

                if (!isCurrent()) {
                    return;
                }

                if (!response.ok) {

                    throw new Error(
                        `PreviewBatch : HTTP ${response.status}`
                    );
                }

                const data = await response.json();

                if (!isCurrent()) {
                    return;
                }

                if (!Array.isArray(data?.items)) {

                    throw new Error(
                        "Réponse PreviewBatch invalide."
                    );
                }

                const results = new Map();

                for (const media of data.items) {

                    if (media &&
                        batch.includes(media.path) &&
                        typeof media.available === "boolean") {

                        results.set(
                            media.path,
                            media
                        );
                    }
                }

                if (batch.some(path => !results.has(path))) {

                    throw new Error(
                        "Réponse PreviewBatch incomplète."
                    );
                }

                for (const [path, media] of results) {

                    previewByPath.set(path, media);
                }

                updateAllCardMedia();
            }
        }
        catch (error) {

            if (error.name === "AbortError" ||
                !isCurrent()) {

                return;
            }

            setStatus(

                "Impossible de vérifier certains médias. " +
                "Les associations sont conservées.",

                "warning",

                true
            );

            console.warn(
                "MediaAssociationEditor : PreviewBatch",
                error
            );
        }
        finally {

            if (activeRequest === controller) {

                activeRequest = null;

                elements.grid.setAttribute(
                    "aria-busy",
                    "false"
                );

                updateAllCardMedia();
            }
        }
    }


    // ========================================
    // PREVISUALISATION MUTUALISEE
    // ========================================

    function previewAssociation(item) {

        if (!items.includes(item)) {
            return;
        }

        const path = getPreviewPath(item);

        const media = previewByPath.get(path);

        if (!media ||
            media.available !== true) {

            return;
        }

        const opened = openMediaPreview(media, {

            owner: root,

            onMetadata: result => {

                if (!root.isConnected ||
                    !items.some(existing =>
                        getPreviewPath(existing) === result.path
                    )) {

                    return;
                }

                previewByPath.set(
                    result.path,
                    result
                );

                updateAllCardMedia();
            }
        });

        if (!opened) {

            setStatus(
                "Impossible d'ouvrir la prévisualisation.",
                "warning"
            );
        }
    }


    // ========================================
    // RECEPTION DU MEDIAPICKER
    // ========================================

    function onMediaSelectionConfirmed(event) {

        if (event.defaultPrevented ||
            event.target !== picker ||
            event.detail?.pickerId !== pickerId) {

            return;
        }

        const selected = event.detail.items;

        if (!Array.isArray(selected) ||
            selected.length === 0) {

            event.preventDefault();

            return;
        }

        const pending = [];

        let ignored = 0;

        for (const media of selected) {

            const path = normalizePath(media?.path);

            if (!path ||
                getMediaKind(path) === "Unknown") {

                event.preventDefault();

                setStatus(
                    "La sélection contient un média invalide.",
                    "error"
                );

                return;
            }

            const candidate = {

                idMedia: null,

                path,

                // Le contrat historique conserve
                // le chemin Orchard dans filename.

                filename: path,

                typeDisplay: DEFAULT_PHASE,

                legacyPhase: null
            };

            const exists =

                items.some(
                    item => sameFile(item, candidate)
                ) ||

                pending.some(
                    item => sameFile(item, candidate)
                );

            if (exists) {

                ignored++;

                continue;
            }

            pending.push(candidate);
        }


        // Validation atomique de la sélection :
        // aucun ajout partiel en cas de dépassement.

        if (items.length + pending.length > maxAssociations) {

            event.preventDefault();

            const remaining = Math.max(
                0,
                maxAssociations - items.length
            );

            setStatus(

                `Il reste ${remaining} association(s) disponible(s). ` +
                "Réduisez votre sélection.",

                "warning"
            );

            return;
        }

        if (pending.length > 0) {

            items.push(...pending);

            commit();
        }

        if (ignored > 0) {

            setStatus(

                `${pending.length} média(s) ajouté(s), ` +
                `${ignored} déjà associé(s).`
            );
        }

        void refreshPreviews();
    }


    // ========================================
    // INITIALISATION FINALE
    // ========================================

    picker.addEventListener(
        "akiba:media-selection-confirmed",
        onMediaSelectionConfirmed
    );

    initialized = true;

    root.dataset.maeInitialized = "true";

    const error = validateAssociations();

    setStatus(
        error ?? "",
        error ? "error" : ""
    );

    // Pas de sync() ici :
    // conserver le JSON initial tant qu'aucune
    // modification métier n'a été effectuée.

    render();

    void refreshPreviews();
}


// ============================================
// INITIALISATION GLOBALE
// ============================================

function initializeAll() {

    document.querySelectorAll(
        "[data-akiba-media-editor]"
    ).forEach(
        initializeMediaAssociationEditor
    );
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


// ============================================
// FIN DU MODULE
// ============================================
