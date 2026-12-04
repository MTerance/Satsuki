/*
    AkibaQuizz - Tag Autocomplete
    Version: 1.1.0
*/

const MIN_TERM_LENGTH = 2;
const MAX_TERM_LENGTH = 80;
const SEARCH_DELAY = 300;
const RESULT_LIMIT = 20;

const DEFAULT_COLOR = "#718096";
const HEX_COLOR_PATTERN = /^#[0-9a-fA-F]{6}$/;
const ID_PATTERN = /^[1-9][0-9]*$/;


/* ========================================
   OUTILS COMMUNS
   ======================================== */

function normalizeTag(raw) {

    if (!raw || typeof raw.id !== "string") {
        return null;
    }

    if (!ID_PATTERN.test(raw.id)) {
        return null;
    }

    if (typeof raw.name !== "string") {
        return null;
    }

    const name = raw.name.trim();

    if (!name) {
        return null;
    }

    return {
        id: raw.id,
        name,
        color:
            typeof raw.color === "string" &&
                HEX_COLOR_PATTERN.test(raw.color)
                ? raw.color
                : null
    };
}


function createElement(tagName, className, text) {

    const element = document.createElement(tagName);

    if (className) {
        element.className = className;
    }

    if (text !== undefined) {
        element.textContent = text;
    }

    return element;
}


function createColorDot(color) {

    const dot = createElement(
        "span",
        "akiba-ac-dot"
    );

    dot.style.setProperty(
        "--akiba-chip-color",
        color || DEFAULT_COLOR
    );

    dot.setAttribute("aria-hidden", "true");

    return dot;
}


/* ========================================
   COMPOSANT PRINCIPAL
   ======================================== */

function initializeAutocomplete(root) {

    if (root.dataset.acInitialized === "true") {
        return;
    }

    const input = root.querySelector("[data-ac-input]");
    const selection = root.querySelector("[data-ac-selection]");
    const hiddenInputs = root.querySelector("[data-ac-hidden-inputs]");
    const resultsContainer = root.querySelector("[data-ac-results]");
    const dropdown = root.querySelector("[data-ac-dropdown]");
    const searchContainer = root.querySelector("[data-ac-search]");
    const status = root.querySelector("[data-ac-status]");
    const counter = root.querySelector("[data-ac-count]");
    const clearButton = root.querySelector("[data-ac-clear]");
    const hostDialog = root.closest("dialog");

    const fieldName = root.dataset.fieldName;
    const searchUrl = root.dataset.searchUrl;

    const multiple =
        root.dataset.mode === "multiple";

    const emptyValue =
        root.dataset.emptyValue ?? "";

    const emptyText =
        root.dataset.emptyText ??
        "Aucun tag sélectionné";

    if (
        !input ||
        !selection ||
        !hiddenInputs ||
        !resultsContainer ||
        !dropdown ||
        !searchContainer ||
        !status ||
        !fieldName ||
        !searchUrl
    ) {
        return;
    }

    const selected = new Map();

    let suggestions = [];
    let activeIndex = -1;

    let debounceTimer = null;
    let activeRequest = null;
    let generation = 0;
    let composing = false;


    /* ====================================
       RESTAURATION DE LA SELECTION SERVEUR
       ==================================== */

    selection
        .querySelectorAll("[data-ac-selected]")
        .forEach(element => {

            const tag = normalizeTag({
                id: element.dataset.tagId,
                name: element.dataset.tagName,
                color: element.dataset.tagColor
            });

            if (!tag) {
                return;
            }

            if (!multiple && selected.size > 0) {
                return;
            }

            selected.set(tag.id, tag);
        });


    /* ====================================
       ETAT DE RECHERCHE
       ==================================== */

    function setStatus(message, state = "idle") {

        status.textContent = message;
        status.dataset.state = state;
    }


    function cancelPendingSearch() {

        generation++;

        if (debounceTimer !== null) {

            clearTimeout(debounceTimer);

            debounceTimer = null;
        }

        if (activeRequest) {

            activeRequest.abort();

            activeRequest = null;
        }

        input.setAttribute("aria-busy", "false");
    }


    function closeDropdown() {

        dropdown.hidden = true;

        suggestions = [];
        activeIndex = -1;

        resultsContainer.replaceChildren();

        input.setAttribute(
            "aria-expanded",
            "false"
        );

        input.removeAttribute(
            "aria-activedescendant"
        );
    }


    function dismissSearch() {

        cancelPendingSearch();

        closeDropdown();

        setStatus(
            "Saisir au moins deux caractères."
        );
    }


    function updateClearButton() {

        if (clearButton) {

            clearButton.hidden =
                input.value.length === 0;
        }
    }


    /* ====================================
       CHAMPS CACHES / MODEL BINDING
       ==================================== */

    function appendHiddenInput(value) {

        const hidden = document.createElement(
            "input"
        );

        hidden.type = "hidden";

        hidden.name = fieldName;

        hidden.value = value;

        hiddenInputs.appendChild(hidden);
    }


    function renderHiddenInputs() {

        hiddenInputs.replaceChildren();

        selected.forEach(tag => {

            appendHiddenInput(tag.id);
        });

        if (!multiple && selected.size === 0) {

            appendHiddenInput(emptyValue);
        }
    }


    /* ====================================
       AFFICHAGE DES TAGS SELECTIONNES
       ==================================== */

    function renderSelection() {

        selection.replaceChildren();

        if (selected.size === 0) {

            selection.appendChild(
                createElement(
                    "span",
                    "akiba-ac-empty-selection",
                    emptyText
                )
            );
        }

        selected.forEach(tag => {

            const chip = createElement(
                "span",
                "akiba-ac-chip"
            );

            chip.dataset.acSelected = "";

            chip.dataset.tagId = tag.id;

            chip.style.setProperty(
                "--akiba-chip-color",
                tag.color || DEFAULT_COLOR
            );

            const name = createElement(
                "span",
                "akiba-ac-chip-name",
                tag.name
            );

            const remove = createElement(
                "button",
                "akiba-ac-remove",
                "×"
            );

            remove.type = "button";

            remove.setAttribute(
                "aria-label",
                `Retirer le tag ${tag.name}`
            );

            remove.addEventListener("click", () => {

                selected.delete(tag.id);

                dismissSearch();

                renderSelection();

                emitSelectionChanged();

                input.focus();
            });

            chip.append(
                createColorDot(tag.color),
                name,
                remove
            );

            selection.appendChild(chip);
        });

        if (counter) {

            counter.textContent =
                `${selected.size} sélectionné(s)`;
        }

        renderHiddenInputs();
    }


    /* ====================================
       EVENEMENT PARTAGE
       ==================================== */

    function emitSelectionChanged() {

        root.dispatchEvent(
            new CustomEvent(
                "akiba:tag-selection-changed",
                {
                    bubbles: true,

                    detail: {
                        fieldName,
                        multiple,

                        ids: Array.from(
                            selected.keys()
                        ),

                        tags: Array.from(
                            selected.values(),
                            tag => ({ ...tag })
                        )
                    }
                }
            )
        );
    }


    /* ====================================
       AJOUT D'UN TAG
       ==================================== */

    function selectTag(tag) {

        if (!tag || selected.has(tag.id)) {
            return;
        }

        if (!multiple) {

            selected.clear();
        }

        selected.set(tag.id, tag);

        input.value = "";

        updateClearButton();

        dismissSearch();

        renderSelection();

        emitSelectionChanged();

        input.focus();
    }


    /* ====================================
       NAVIGATION DANS LES SUGGESTIONS
       ==================================== */

    function setActiveIndex(index) {

        const options = Array.from(
            resultsContainer.querySelectorAll(
                "[role='option']"
            )
        );

        if (!options.length) {
            return;
        }

        activeIndex =
            (index + options.length) %
            options.length;

        options.forEach((option, i) => {

            const active = i === activeIndex;

            option.dataset.active =
                String(active);

            option.setAttribute(
                "aria-selected",
                String(active)
            );
        });

        const activeOption =
            options[activeIndex];

        input.setAttribute(
            "aria-activedescendant",
            activeOption.id
        );

        activeOption.scrollIntoView({
            block: "nearest"
        });
    }


    /* ====================================
       AFFICHAGE DES SUGGESTIONS
       ==================================== */

    function renderSuggestions(tags, hasMore) {

        closeDropdown();

        const unique = new Map();

        tags.forEach(raw => {

            const tag = normalizeTag(raw);

            if (
                !tag ||
                selected.has(tag.id) ||
                unique.has(tag.id)
            ) {
                return;
            }

            unique.set(tag.id, tag);
        });

        suggestions = Array.from(
            unique.values()
        ).slice(0, RESULT_LIMIT);

        if (suggestions.length === 0) {

            setStatus(
                hasMore
                    ? "Affiner la recherche pour trouver d'autres tags."
                    : "Aucun tag disponible pour cette recherche."
            );

            return;
        }

        suggestions.forEach((tag, index) => {

            const option = createElement(
                "div",
                "akiba-ac-option"
            );

            option.id =
                `${root.id}-option-${index}`;

            option.dataset.acOption =
                String(index);

            option.setAttribute(
                "role",
                "option"
            );

            option.setAttribute(
                "aria-selected",
                "false"
            );

            const name = createElement(
                "span",
                "akiba-ac-option-name",
                tag.name
            );

            const add = createElement(
                "span",
                "akiba-ac-option-add",
                "+"
            );

            add.setAttribute(
                "aria-hidden",
                "true"
            );

            option.append(
                createColorDot(tag.color),
                name,
                add
            );

            resultsContainer.appendChild(option);
        });

        dropdown.hidden = false;

        input.setAttribute(
            "aria-expanded",
            "true"
        );

        setStatus(
            `${suggestions.length} suggestion(s)` +
            (
                hasMore
                    ? " — affiner la recherche."
                    : "."
            )
        );
    }


    /* ====================================
       RECHERCHE HTTP
       ==================================== */

    async function executeSearch(term, requestGeneration) {

        if (requestGeneration !== generation) {
            return;
        }

        const controller = new AbortController();

        activeRequest = controller;

        input.setAttribute("aria-busy", "true");

        setStatus(
            "Recherche en cours...",
            "loading"
        );

        try {

            const url = new URL(
                searchUrl,
                window.location.origin
            );

            if (url.origin !== window.location.origin) {

                throw new Error(
                    "Origine de recherche non autorisée."
                );
            }

            url.searchParams.set("term", term);

            url.searchParams.set(
                "limit",
                String(RESULT_LIMIT)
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

            if (requestGeneration !== generation) {
                return;
            }

            if (
                response.status === 401 ||
                response.status === 403
            ) {

                setStatus(
                    "Accès à la recherche non autorisé.",
                    "error"
                );

                return;
            }

            if (!response.ok) {

                throw new Error(
                    `HTTP ${response.status}`
                );
            }

            const contentType =
                response.headers.get("Content-Type") ?? "";

            if (!contentType.includes("application/json")) {

                throw new Error(
                    "Réponse JSON attendue."
                );
            }

            const data = await response.json();

            if (requestGeneration !== generation) {
                return;
            }

            if (!Array.isArray(data.items)) {

                throw new Error(
                    "Contrat de recherche invalide."
                );
            }

            renderSuggestions(
                data.items,
                data.hasMore === true
            );
        }
        catch (error) {

            if (
                error.name === "AbortError" ||
                requestGeneration !== generation
            ) {
                return;
            }

            closeDropdown();

            setStatus(
                "Recherche indisponible. Réessayer.",
                "error"
            );
        }
        finally {

            if (activeRequest === controller) {

                activeRequest = null;

                input.setAttribute(
                    "aria-busy",
                    "false"
                );
            }
        }
    }


    /* ====================================
       TEMPORISATION DE LA SAISIE
       ==================================== */

    function scheduleSearch() {

        cancelPendingSearch();

        closeDropdown();

        updateClearButton();

        const term = input.value.trim();

        if (composing) {
            return;
        }

        if (term.length < MIN_TERM_LENGTH) {

            setStatus(
                "Saisir au moins deux caractères."
            );

            return;
        }

        if (term.length > MAX_TERM_LENGTH) {

            setStatus(
                "La recherche est limitée à 80 caractères.",
                "error"
            );

            return;
        }

        const requestGeneration = generation;

        setStatus("Recherche...");

        debounceTimer = setTimeout(() => {

            debounceTimer = null;

            executeSearch(
                term,
                requestGeneration
            );

        }, SEARCH_DELAY);
    }


    /* ====================================
       SAISIE ET METHODES IME
       ==================================== */

    input.addEventListener("input", event => {

        if (event.isComposing || composing) {
            return;
        }

        scheduleSearch();
    });

    input.addEventListener("compositionstart", () => {

        composing = true;

        cancelPendingSearch();

        closeDropdown();
    });

    input.addEventListener("compositionend", () => {

        composing = false;

        scheduleSearch();
    });


    /* ====================================
       NAVIGATION CLAVIER
       ==================================== */

    input.addEventListener("keydown", event => {

        if (event.isComposing || composing) {
            return;
        }

        switch (event.key) {

            case "ArrowDown":

                if (!dropdown.hidden) {

                    event.preventDefault();

                    setActiveIndex(
                        activeIndex + 1
                    );
                }

                break;

            case "ArrowUp":

                if (!dropdown.hidden) {

                    event.preventDefault();

                    setActiveIndex(
                        activeIndex < 0
                            ? suggestions.length - 1
                            : activeIndex - 1
                    );
                }

                break;

            case "Enter":

                // Ne jamais soumettre le formulaire
                // depuis le champ de recherche.

                event.preventDefault();

                if (
                    !dropdown.hidden &&
                    activeIndex >= 0
                ) {

                    selectTag(
                        suggestions[activeIndex]
                    );
                }
                else if (dropdown.hidden) {

                    scheduleSearch();
                }

                break;

            case "Escape":

                // Si le composant est dans un dialogue natif
                // et qu'aucune recherche n'est active,
                // laisser le navigateur fermer le dialogue.

                if (
                    hostDialog?.open &&
                    dropdown.hidden &&
                    debounceTimer === null &&
                    activeRequest === null
                ) {
                    break;
                }

                event.preventDefault();

                event.stopPropagation();

                dismissSearch();

                break;

            case "Tab":

                dismissSearch();

                break;
        }
    });


    /* ====================================
       SELECTION A LA SOURIS
       ==================================== */

    resultsContainer.addEventListener(
        "mousedown",
        event => {

            if (
                event.target.closest(
                    "[data-ac-option]"
                )
            ) {
                event.preventDefault();
            }
        }
    );

    resultsContainer.addEventListener(
        "click",
        event => {

            const option = event.target.closest(
                "[data-ac-option]"
            );

            if (!option) {
                return;
            }

            const index = Number(
                option.dataset.acOption
            );

            selectTag(suggestions[index]);
        }
    );


    /* ====================================
       REINITIALISATION DE LA RECHERCHE
       ==================================== */

    clearButton?.addEventListener("click", () => {

        input.value = "";

        dismissSearch();

        updateClearButton();

        input.focus();
    });


    /* ====================================
       FERMETURE HORS DU COMPOSANT
       ==================================== */

    document.addEventListener(
        "pointerdown",
        event => {

            if (!root.contains(event.target)) {

                dismissSearch();
            }
        }
    );

    root.addEventListener("focusout", event => {

        if (
            event.relatedTarget &&
            !root.contains(event.relatedTarget)
        ) {

            dismissSearch();
        }
    });

    /* ========================================
       INTEGRATION DANS UN DIALOGUE NATIF
       ======================================== */

    hostDialog?.addEventListener("close", () => {

        input.value = "";

        updateClearButton();

        dismissSearch();
    });


    /* ========================================
       INITIALISATION
       ======================================== */

    renderSelection();

    searchContainer.hidden = false;

    updateClearButton();

    root.dataset.acInitialized = "true";
}


/* ========================================
   INITIALISATION DE TOUTES LES INSTANCES
   ======================================== */

function initializeAll() {

    document
        .querySelectorAll(
            "[data-akiba-autocomplete]"
        )
        .forEach(initializeAutocomplete);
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