
// ============================================
// AKIBA QUIZ SHOW
// Media Preview Dialog
// Version 1.0.0
// Prévisualisation multimédia
// ============================================


// ============================================
// CONFIGURATION ET ETAT
// ============================================

const TYPE_LABELS = Object.freeze({

    Image: "IMAGE",

    Video: "VIDÉO",

    Audio: "AUDIO"
});

let instance = null;

let activeSession = null;


// ============================================
// FORMATAGE DE LA DUREE
// ============================================

function formatServerMediaDuration(seconds) {

    if (!Number.isFinite(seconds) ||
        seconds < 0) {

        return null;
    }

    const total = Math.floor(seconds);

    const hours = Math.floor(total / 3600);

    const minutes = Math.floor(
        (total % 3600) / 60
    );

    const remainingSeconds = total % 60;

    const pad = value =>
        String(value).padStart(2, "0");

    if (hours > 0) {

        return `${hours}:${pad(minutes)}:${pad(remainingSeconds)}`;
    }

    return `${pad(minutes)}:${pad(remainingSeconds)}`;
}


// ============================================
// FORMATAGE DES METADONNEES
// ============================================

export function formatServerMediaDetails(media) {

    if (!media) {

        return "";
    }

    const details = [];

    if (Number.isInteger(media.width) &&
        Number.isInteger(media.height) &&
        media.width > 0 &&
        media.height > 0) {

        details.push(
            `${media.width} × ${media.height}`
        );
    }

    const duration = formatServerMediaDuration(
        media.durationSeconds
    );

    if (duration !== null) {

        details.push(duration);
    }

    return details.join(" · ");
}


// ============================================
// FORMATAGE DE LA TAILLE
// ============================================

export function formatSize(bytes) {

    if (!Number.isFinite(bytes) ||
        bytes < 0) {

        return "Taille inconnue";
    }

    const units = [
        "o",
        "Kio",
        "Mio",
        "Gio",
        "Tio"
    ];

    let value = bytes;

    let index = 0;

    while (value >= 1024 &&
        index < units.length - 1) {

        value /= 1024;

        index++;
    }

    const formatter = new Intl.NumberFormat(
        "fr-FR",
        {
            maximumFractionDigits:
                index === 0 ? 0 : 1
        }
    );

    return `${formatter.format(value)} ${units[index]}`;
}


// ============================================
// VALIDATION DES URL LOCALES
// ============================================

export function getLocalMediaUrl(value) {

    if (typeof value !== "string" ||
        !value.startsWith("/") ||
        value.startsWith("//") ||
        value.includes("\\") ||
        /[\u0000-\u001f\u007f]/.test(value)) {

        return null;
    }

    try {

        const url = new URL(
            value,
            location.origin
        );

        if (url.origin !== location.origin ||
            !["http:", "https:"].includes(url.protocol)) {

            return null;
        }

        return url.href;
    }
    catch {

        return null;
    }
}


// ============================================
// INITIALISATION DU DIALOGUE
// ============================================

function getInstance() {

    if (instance?.dialog.isConnected) {

        return instance;
    }

    const dialogs = document.querySelectorAll(
        "dialog[data-akiba-media-preview]"
    );

    if (dialogs.length !== 1) {

        console.error(
            "MediaPreviewDialog : un seul dialogue " +
            "doit être présent dans la page.",
            {
                count: dialogs.length
            }
        );

        return null;
    }

    const dialog = dialogs[0];

    const elements = {

        dialog,

        stage: dialog.querySelector(
            "[data-mpv-stage]"
        ),

        filename: dialog.querySelector(
            "[data-mpv-filename]"
        ),

        metadata: dialog.querySelector(
            "[data-mpv-metadata]"
        ),

        serverMetadata: dialog.querySelector(
            "[data-mpv-server-metadata]"
        ),

        status: dialog.querySelector(
            "[data-mpv-status]"
        )
    };

    const missing = Object.entries(elements)

        .filter(([, value]) => !value)

        .map(([key]) => key);

    if (missing.length > 0) {

        console.error(
            "MediaPreviewDialog : éléments manquants.",
            missing
        );

        return null;
    }

    instance = elements;


    // ========================================
    // BOUTONS DE FERMETURE
    // ========================================

    dialog.querySelectorAll("[data-mpv-close]")

        .forEach(button => {

            button.addEventListener(
                "click",
                () => closeMediaPreview()
            );
        });


    // ========================================
    // TOUCHE ECHAP
    // ========================================

    dialog.addEventListener(
        "cancel",
        event => {

            event.preventDefault();

            closeMediaPreview();
        }
    );


    // ========================================
    // FERMETURE EXTERNE
    // ========================================

    dialog.addEventListener(
        "close",
        () => {

            if (!dialog.open &&
                activeSession?.elements.dialog === dialog) {

                releaseSession();
            }
        }
    );

    return instance;
}


// ============================================
// VALIDATION DU PROPRIETAIRE
// ============================================

function isOwnerAvailable(owner) {

    if (owner === null) {

        return true;
    }

    if (!(owner instanceof Element)) {

        return false;
    }

    if (!owner.isConnected) {

        return false;
    }

    if (owner instanceof HTMLDialogElement) {

        return owner.open;
    }

    return true;
}


// ============================================
// VALIDATION DE LA SESSION ACTIVE
// ============================================

function isCurrentSession(session) {

    if (!session ||
        activeSession !== session ||
        session.controller.signal.aborted ||
        !session.elements.dialog.isConnected ||
        !session.elements.dialog.open) {

        return false;
    }

    return isOwnerAvailable(
        session.owner
    );
}


// ============================================
// AFFICHAGE DU STATUT
// ============================================

function setPreviewStatus(
    elements,
    message = "",
    state = ""
) {

    elements.status.textContent = message;

    elements.status.dataset.state = state;
}


// ============================================
// AFFICHAGE DES METADONNEES SERVEUR
// ============================================

function renderServerMetadata(elements, media) {

    const details = formatServerMediaDetails(
        media
    );

    elements.serverMetadata.textContent =
        details
            ? `Métadonnées serveur : ${details}`
            : "";

    elements.serverMetadata.hidden =
        details.length === 0;
}


// ============================================
// LIBERATION DE LA SESSION
// ============================================

function releaseSession() {

    const session = activeSession;


    // Invalidation immédiate des anciens callbacks.

    activeSession = null;

    if (!session) {

        return;
    }


    // ========================================
    // ANNULATION DES REQUETES
    // ========================================

    session.controller.abort();

    const player = session.player;

    const elements = session.elements;


    // ========================================
    // LIBERATION AUDIO ET VIDEO
    // ========================================

    if (player instanceof HTMLMediaElement) {

        player.pause();

        player.removeAttribute("src");

        player.removeAttribute("poster");

        player.load();
    }


    // ========================================
    // LIBERATION IMAGE
    // ========================================

    if (player instanceof HTMLImageElement) {

        player.removeAttribute("src");
    }


    // ========================================
    // NETTOYAGE DU DIALOGUE
    // ========================================

    elements.stage.replaceChildren();

    elements.filename.textContent = "";

    elements.metadata.textContent = "";

    elements.serverMetadata.textContent = "";

    elements.serverMetadata.hidden = true;

    setPreviewStatus(elements);
}


// ============================================
// FERMETURE PUBLIQUE
// ============================================

export function closeMediaPreview(owner = null) {

    const session = activeSession;

    if (!session) {

        return;
    }


    // Vérification du propriétaire lorsqu'il
    // est fourni par le composant appelant.

    if (owner !== null &&
        session.owner !== owner) {

        return;
    }

    const dialog = session.elements.dialog;

    releaseSession();

    if (dialog.open) {

        dialog.close();
    }
}


// ============================================
// CHARGEMENT DES METADONNEES DETAILLEES
// ============================================

async function loadDetailedMetadata(session) {

    if (!isCurrentSession(session)) {

        return;
    }

    const {
        media,
        elements,
        controller
    } = session;


    // ========================================
    // VALIDATION DE L'ENDPOINT
    // ========================================

    const endpoint = getLocalMediaUrl(
        elements.dialog.dataset.previewUrl
    );

    if (!endpoint) {

        console.warn(
            "MediaPreviewDialog : endpoint Preview invalide."
        );

        return;
    }


    // ========================================
    // CONSTRUCTION DE LA REQUETE
    // ========================================

    const url = new URL(endpoint);

    url.searchParams.set(
        "path",
        media.path
    );

    url.searchParams.set(
        "includeMetadata",
        "true"
    );


    try {

        // ====================================
        // REQUETE HTTP
        // ====================================

        const response = await fetch(url, {

            method: "GET",

            credentials: "same-origin",

            cache: "no-store",

            redirect: "error",

            signal: controller.signal,

            headers: {

                Accept: "application/json"
            }
        });

        if (!isCurrentSession(session)) {

            return;
        }

        if (!response.ok) {

            console.warn(
                `MediaPreviewDialog : HTTP ${response.status}`
            );

            return;
        }

        const result = await response.json();

        if (!isCurrentSession(session)) {

            return;
        }


        // ====================================
        // VALIDATION DU RESULTAT
        // ====================================

        if (result?.available !== true ||

            result.path !== media.path ||

            result.typeMediaName !== media.typeMediaName) {

            return;
        }


        // ====================================
        // AFFICHAGE DES METADONNEES
        // ====================================

        renderServerMetadata(
            elements,
            result
        );


        // ====================================
        // NOTIFICATION DU COMPOSANT APPELANT
        // ====================================

        if (typeof session.onMetadata === "function") {

            session.onMetadata(result);
        }
    }
    catch (error) {

        if (error.name === "AbortError") {

            return;
        }

        if (!isCurrentSession(session)) {

            return;
        }

        console.warn(

            "MediaPreviewDialog : " +
            "métadonnées indisponibles.",

            error
        );
    }
}


// ============================================
// CREATION DU LECTEUR MULTIMEDIA
// ============================================

function createPlayer(media) {

    switch (media.typeMediaName) {

        // ====================================
        // IMAGE
        // ====================================

        case "Image": {

            const image = document.createElement(
                "img"
            );

            image.alt =
                media.filename || "Aperçu du média";

            image.decoding = "async";

            image.draggable = false;

            return image;
        }


        // ====================================
        // VIDEO
        // ====================================

        case "Video": {

            const video = document.createElement(
                "video"
            );

            video.controls = true;

            video.autoplay = false;

            video.preload = "metadata";

            video.playsInline = true;

            const poster = getLocalMediaUrl(
                media.thumbnailUrl
            );

            if (poster) {

                video.poster = poster;
            }

            return video;
        }


        // ====================================
        // AUDIO
        // ====================================

        case "Audio": {

            const audio = document.createElement(
                "audio"
            );

            audio.controls = true;

            audio.autoplay = false;

            audio.preload = "metadata";

            return audio;
        }


        // ====================================
        // TYPE NON PRIS EN CHARGE
        // ====================================

        default:

            return null;
    }
}


// ============================================
// EVENEMENTS DU LECTEUR
// ============================================

function bindPlayerEvents(session) {

    const {
        player,
        media,
        elements,
        controller
    } = session;

    const eventOptions = {

        signal: controller.signal
    };


    // ========================================
    // METADONNEES IMAGE
    // ========================================

    if (media.typeMediaName === "Image") {

        player.addEventListener(

            "load",

            () => {

                if (!isCurrentSession(session)) {

                    return;
                }

                setPreviewStatus(

                    elements,

                    `${player.naturalWidth} × ` +
                    `${player.naturalHeight} px`
                );
            },

            eventOptions
        );
    }


    // ========================================
    // METADONNEES AUDIO ET VIDEO
    // ========================================

    else {

        player.addEventListener(

            "loadedmetadata",

            () => {

                if (!isCurrentSession(session)) {

                    return;
                }

                const duration =
                    Number.isFinite(player.duration)

                        ? `${player.duration.toFixed(2)} s`

                        : "Durée inconnue";

                if (media.typeMediaName === "Video") {

                    setPreviewStatus(

                        elements,

                        `${player.videoWidth} × ` +
                        `${player.videoHeight} px — ` +
                        duration
                    );
                }
                else {

                    setPreviewStatus(
                        elements,
                        duration
                    );
                }
            },

            eventOptions
        );
    }


    // ========================================
    // ERREUR DE CHARGEMENT OU DE DECODAGE
    // ========================================

    player.addEventListener(

        "error",

        () => {

            if (!isCurrentSession(session)) {

                return;
            }

            setPreviewStatus(

                elements,

                "Impossible de charger ou de décoder " +
                "ce média dans le navigateur.",

                "error"
            );
        },

        eventOptions
    );
}


// ============================================
// EVENEMENTS DU COMPOSANT PROPRIETAIRE
// ============================================

function bindOwnerEvents(session) {

    const {
        owner,
        controller
    } = session;

    if (!(owner instanceof HTMLDialogElement)) {

        return;
    }

    owner.addEventListener(

        "close",

        () => {

            if (!owner.open &&
                activeSession === session) {

                closeMediaPreview(owner);
            }
        },

        {
            signal: controller.signal
        }
    );
}


// ============================================
// OUVERTURE PUBLIQUE
// ============================================

export function openMediaPreview(

    media,

    {
        owner = null,

        onMetadata = null

    } = {}

) {

    // ========================================
    // 1. VALIDATION DU MEDIA
    // ========================================

    if (!media ||

        media.available !== true ||

        typeof media.path !== "string" ||

        !media.path ||

        !Object.hasOwn(
            TYPE_LABELS,
            media.typeMediaName
        )) {

        return false;
    }


    // ========================================
    // 2. VALIDATION DU PROPRIETAIRE
    // ========================================

    if (!isOwnerAvailable(owner)) {

        return false;
    }


    // ========================================
    // 3. VALIDATION DE L'URL
    // ========================================

    const url = getLocalMediaUrl(
        media.url
    );

    if (!url) {

        console.warn(
            "MediaPreviewDialog : URL média invalide."
        );

        return false;
    }


    // ========================================
    // 4. INITIALISATION DU DIALOGUE
    // ========================================

    const elements = getInstance();

    if (!elements) {

        return false;
    }


    // ========================================
    // 5. FERMETURE DE L'ANCIENNE SESSION
    // ========================================

    closeMediaPreview();


    // ========================================
    // 6. CREATION DU LECTEUR
    // ========================================

    const player = createPlayer(media);

    if (!player) {

        return false;
    }


    // ========================================
    // 7. CREATION DE LA SESSION
    // ========================================

    const session = {

        media: { ...media },

        elements,

        player,

        owner,

        onMetadata,

        controller: new AbortController()
    };

    activeSession = session;


    try {

        // ====================================
        // 8. INFORMATIONS INITIALES
        // ====================================

        elements.filename.textContent =
            media.filename || media.path;

        elements.metadata.textContent =

            `${TYPE_LABELS[media.typeMediaName]} — ` +

            `${media.mimeType || "MIME inconnu"} — ` +

            formatSize(media.sizeBytes);

        renderServerMetadata(
            elements,
            media
        );

        setPreviewStatus(

            elements,

            "Chargement du média..."
        );


        // ====================================
        // 9. INITIALISATION DES EVENEMENTS
        // ====================================

        bindPlayerEvents(session);

        bindOwnerEvents(session);


        // ====================================
        // 10. AFFICHAGE DU DIALOGUE
        // ====================================

        elements.stage.replaceChildren(
            player
        );

        elements.dialog.showModal();

        player.src = url;


        // ====================================
        // 11. METADONNEES ASYNCHRONES
        // ====================================

        void loadDetailedMetadata(session);

        return true;
    }
    catch (error) {

        closeMediaPreview();

        console.error(

            "MediaPreviewDialog : ouverture impossible.",

            error
        );

        return false;
    }
}


// ============================================
// FIN DU MODULE
// ============================================
