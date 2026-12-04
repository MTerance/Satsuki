/*
    AkibaQuizz - Tags Administration
    Version: 1.0.0
*/


/* =========================================
   VALIDATION DES COULEURS
   ========================================= */

const HEX_COLOR_PATTERN = /^#[0-9a-fA-F]{6}$/;

function isValidColor(value) {

    return HEX_COLOR_PATTERN.test(value);
}


/* =========================================
   INITIALISATION DES EDITEURS
   ========================================= */

function initializeTagEditors(root) {

    const editors = root.querySelectorAll(
        "[data-tag-editor]"
    );

    editors.forEach(initializeTagEditor);
}


function initializeTagEditor(editor) {

    const nameInput = editor.querySelector(
        "[data-tag-name-input]"
    );

    const colorInput = editor.querySelector(
        "[data-tag-color-input]"
    );

    const picker = editor.querySelector(
        "[data-tag-color-picker]"
    );

    const pickerControls = editor.querySelector(
        "[data-tag-picker-controls]"
    );

    const clearButton = editor.querySelector(
        "[data-tag-clear-color]"
    );

    const preview = editor.querySelector(
        "[data-tag-preview]"
    );

    const previewName = editor.querySelector(
        "[data-tag-preview-name]"
    );

    const swatch = editor.querySelector(
        "[data-tag-swatch]"
    );

    const colorStatus = editor.querySelector(
        "[data-tag-color-status]"
    );

    if (!nameInput || !colorInput) {
        return;
    }


    /* =====================================
       ACTUALISATION DE L'APERCU
       ===================================== */

    function refreshPreview() {

        const name = nameInput.value.trim();

        const color = colorInput.value;

        const hasColor = color.length > 0;

        const valid = isValidColor(color);

        const invalid = hasColor && !valid;

        if (previewName) {

            previewName.textContent =
                name || "Nouveau tag";
        }

        if (valid) {

            if (picker) {
                picker.value = color.toLowerCase();
            }

            if (swatch) {
                swatch.style.backgroundColor = color;
            }

            if (preview) {
                preview.style.borderColor = color;
            }
        }
        else {

            if (swatch) {
                swatch.style.backgroundColor = "";
            }

            if (preview) {
                preview.style.borderColor = "";
            }
        }

        colorInput.setAttribute(
            "aria-invalid",
            String(invalid)
        );

        if (colorStatus) {

            colorStatus.dataset.invalid =
                String(invalid);

            if (!hasColor) {

                colorStatus.textContent =
                    "Aucune couleur personnalisée.";
            }
            else if (valid) {

                colorStatus.textContent =
                    "Couleur : " + color.toUpperCase();
            }
            else {

                colorStatus.textContent =
                    "Format attendu : #RRGGBB.";
            }
        }
    }


    /* =====================================
       EVENEMENTS
       ===================================== */

    nameInput.addEventListener(
        "input",
        refreshPreview
    );

    colorInput.addEventListener(
        "input",
        refreshPreview
    );

    function synchronizePicker() {

        if (!picker) {
            return;
        }

        colorInput.value = picker.value.toUpperCase();

        refreshPreview();
    }

    picker?.addEventListener(
        "input",
        synchronizePicker
    );

    picker?.addEventListener(
        "change",
        synchronizePicker
    );

    clearButton?.addEventListener("click", () => {

        colorInput.value = "";

        refreshPreview();

        colorInput.focus();
    });


    /* =====================================
       INITIALISATION
       ===================================== */

    if (pickerControls) {
        pickerControls.hidden = false;
    }

    refreshPreview();

    window.addEventListener(
        "pageshow",
        refreshPreview
    );
}


/* =========================================
   NORMALISATION DE LA RECHERCHE
   ========================================= */

function normalizeSearch(value) {

    return String(value ?? "")
        .normalize("NFD")
        .replace(/[\u0300-\u036f]/g, "")
        .toLocaleLowerCase("fr-FR")
        .trim();
}


/* =========================================
   RECHERCHE LOCALE DES TAGS
   ========================================= */

function initializeTagSearch(root) {

    const searchControls = root.querySelector(
        "#akiba-tag-search-controls"
    );

    const searchInput = root.querySelector(
        "#akiba-tag-search"
    );

    const resetButton = root.querySelector(
        "#akiba-tag-search-reset"
    );

    const emptyResetButton = root.querySelector(
        "#akiba-tag-empty-reset"
    );

    const visibleCounter = root.querySelector(
        "#akiba-tag-visible-count"
    );

    const summary = root.querySelector(
        "#akiba-tag-result-summary"
    );

    const emptyState = root.querySelector(
        "#akiba-tag-search-empty"
    );

    const items = Array.from(
        root.querySelectorAll("[data-tag-item]")
    );

    if (!searchInput || !items.length) {
        return;
    }


    const searchIndex = items.map(item => ({

        element: item,

        text: normalizeSearch([
            item.dataset.tagId,
            item.dataset.tagName,
            item.dataset.tagColor
        ].join(" "))

    }));

    const numberFormat =
        new Intl.NumberFormat("fr-FR");


    /* =====================================
       FILTRAGE
       ===================================== */

    function applyFilter() {

        const query = normalizeSearch(
            searchInput.value
        );

        const terms = query
            .split(/\s+/)
            .filter(Boolean);

        let visibleCount = 0;

        searchIndex.forEach(entry => {

            const matches = terms.every(
                term => entry.text.includes(term)
            );

            entry.element.hidden = !matches;

            if (matches) {
                visibleCount++;
            }
        });

        if (visibleCounter) {

            visibleCounter.textContent =
                numberFormat.format(visibleCount);
        }

        if (summary) {

            summary.textContent =
                numberFormat.format(visibleCount) +
                " / " +
                numberFormat.format(items.length) +
                " tags";
        }

        if (emptyState) {

            emptyState.hidden =
                visibleCount !== 0;
        }
    }


    /* =====================================
       REINITIALISATION
       ===================================== */

    function resetSearch() {

        searchInput.value = "";

        applyFilter();

        searchInput.focus();
    }


    /* =====================================
       EVENEMENTS
       ===================================== */

    searchInput.addEventListener(
        "input",
        applyFilter
    );

    resetButton?.addEventListener(
        "click",
        resetSearch
    );

    emptyResetButton?.addEventListener(
        "click",
        resetSearch
    );

    if (searchControls) {
        searchControls.hidden = false;
    }

    window.addEventListener(
        "pageshow",
        applyFilter
    );

    applyFilter();
}

const root = document.getElementById("akiba-tags");

if (root) {
    initializeTagEditors(root);
    initializeTagSearch(root);
}